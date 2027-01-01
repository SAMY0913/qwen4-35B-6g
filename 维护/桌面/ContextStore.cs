using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

// The desktop bridge supplies data. Neither the model nor the request supplies a path.
internal static class ContextStore
{
    const int Limit = 65536;
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    static readonly object Sync = new object();
    static readonly string[] GlobalKeys = { "SOUL", "USER", "AGENTS", "MEMORY" };
    static readonly string[] ProjectKeys = { "AGENTS", "MEMORY" };

    static string Field(Dictionary<string,object> obj, string key)
    {
        object value;
        if (obj == null || !obj.TryGetValue(key, out value) || !(value is string))
            throw new ArgumentException("上下文请求缺少字符串字段 " + key);
        return (string)value;
    }

    public static string Call(string data, string request)
    {
        var json = new JavaScriptSerializer { MaxJsonLength = 1048576, RecursionLimit = 4 };
        Dictionary<string,object> obj;
        try { obj = json.Deserialize<Dictionary<string,object>>(request); }
        catch (Exception) { throw new ArgumentException("上下文请求不是有效的 JSON 对象。"); }
        string op = Field(obj, "op"), project = Field(obj, "project");
        if (op != "load" && op != "write") throw new ArgumentException("未知的上下文操作。");
        Guid id;
        if (project != "" && (!Guid.TryParseExact(project, "D", out id) || id.ToString("D") != project))
            throw new ArgumentException("项目标识必须是小写的标准 UUID。");
        string[] keys = project == "" ? GlobalKeys : ProjectKeys;
        string key = null, text = null, previous = null;
        if (op == "write")
        {
            key = Field(obj, "key");
            if (Array.IndexOf(keys, key) < 0) throw new ArgumentException("该范围不能写入此上下文文件。");
            text = Normalize(Field(obj, "text"));
            previous = Field(obj, "previous");
            if (Utf8.GetByteCount(text) > Limit) throw TooLarge(key);
        }

        lock (Sync)
        {
            var result = new Dictionary<string,string>();
            foreach (string name in GlobalKeys) result.Add(name, "");
            using (var dirs = new PinnedDirectories())
            {
                string dir = Path.Combine(Path.GetFullPath(data), "上下文");
                if (project != "") dir = Path.Combine(dir, "项目", project);
                bool exists = dirs.Enter(dir, false);
                if (exists)
                    foreach (string name in keys)
                        if (name != key)
                            using (var file = Open(Path.Combine(dir, name + ".md"), false, false))
                                result[name] = Read(file, name);
                if (key != null)
                {
                    string path = Path.Combine(dir, key + ".md");
                    using (var current = exists ? Open(path, false, false) : null)
                    {
                        string before = Read(current, key);
                        if (before != previous) throw new IOException(key + ".md 已在外部修改，请重新加载，确认差异后再保存。");
                        if (before != text)
                        {
                            if (!exists) dirs.Enter(dir, true);
                            Commit(dir, path, text, current);
                        }
                        result[key] = text;
                    }
                }
            }
            return json.Serialize(result);
        }
    }

    static string Normalize(string text)
    {
        if (text.IndexOf('\0') >= 0) throw new IOException("上下文文件不能包含空字符。");
        return text.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    static IOException TooLarge(string name)
    {
        return new IOException(name + ".md 超过每个文件 64 KiB 的限制，请缩短内容。");
    }

    static string Read(SafeFileHandle h, string name)
    {
        if (h == null) return "";
        // Borrow the handle so the destination stays pinned through the conditional rename.
        using (var stream = new FileStream(new SafeFileHandle(h.DangerousGetHandle(), false), FileAccess.Read))
        {
            if (stream.Length > Limit) throw TooLarge(name);
            byte[] bytes = new byte[(int)stream.Length];
            for (int pos = 0; pos < bytes.Length;)
            {
                int n = stream.Read(bytes, pos, bytes.Length - pos);
                if (n == 0) throw new IOException(name + ".md 读取不完整。");
                pos += n;
            }
            int skip = bytes.Length >= 3 && bytes[0] == 239 && bytes[1] == 187 && bytes[2] == 191 ? 3 : 0;
            try { return Normalize(Utf8.GetString(bytes, skip, bytes.Length - skip)); }
            catch (DecoderFallbackException) { throw new IOException(name + ".md 不是有效的 UTF-8 文本。"); }
        }
    }

    internal sealed class PinnedDirectories : IDisposable
    {
        readonly List<SafeFileHandle> held = new List<SafeFileHandle>();
        public bool Enter(string dir, bool create)
        {
            string at = Path.GetPathRoot(dir);
            int index = 0;
            foreach (string part in dir.Substring(at.Length).Split(new[]{'\\'}, StringSplitOptions.RemoveEmptyEntries))
            {
                at = Path.Combine(at, part);
                if (index++ < held.Count) continue;
                var h = Open(at, true, false);
                if (h == null)
                {
                    if (!create) return false;
                    Directory.CreateDirectory(at);
                    h = Open(at, true, false);
                    if (h == null) throw new IOException("上下文目录创建失败。");
                }
                held.Add(h);
            }
            return true;
        }
        public void Dispose() { for (int i = held.Count - 1; i >= 0; --i) held[i].Dispose(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeInfo
    {
        public uint Attributes, CreatedLo, CreatedHi, AccessLo, AccessHi, WriteLo, WriteHi,
                    Volume, SizeHi, SizeLo, Links, IndexHi, IndexLo;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool GetFileInformationByHandle(SafeFileHandle handle, out NativeInfo info);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, byte[] data, uint length);

    internal static SafeFileHandle Open(string path, bool folder, bool temp)
    {
        // OPEN_REPARSE_POINT on every component. CREATE_NEW only for a fresh temporary file.
        var h = CreateFileW(path, folder ? 0x80u : temp ? 0x40010000u : 0x80000000u,
            folder ? 3u : temp ? 0u : 1u, IntPtr.Zero, temp ? 1u : 3u, 0x02200000u, IntPtr.Zero);
        if (h.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            h.Dispose();
            if (!temp && (error == 2 || error == 3)) return null;
            throw new IOException("无法打开上下文路径 " + Path.GetFileName(path) + "，请检查权限或文件占用。系统错误 " + error);
        }
        NativeInfo info;
        if (!GetFileInformationByHandle(h, out info) || (info.Attributes & 0x400) != 0 ||
            ((info.Attributes & 0x10) != 0) != folder || (!folder && info.Links != 1))
        {
            h.Dispose();
            throw new IOException("拒绝使用链接、重解析点或类型异常的上下文路径 " + Path.GetFileName(path));
        }
        return h;
    }

    static void Commit(string dir, string path, string text, SafeFileHandle current)
    {
        byte[] content = Utf8.GetBytes(text.StartsWith("\uFEFF", StringComparison.Ordinal) ? "\uFEFF" + text : text);
        if (content.Length > Limit) throw TooLarge(Path.GetFileNameWithoutExtension(path));
        CommitBytes(dir, path, content, current, null);
    }

    // Documents finalize their stamp on the flushed temporary file before publishing.
    internal static void CommitBytes(string dir, string path, byte[] content, SafeFileHandle current,
                                     Action<SafeFileHandle> onFlushed)
    {
        using (var h = Open(Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp"), false, true))
        {
            try
            {
                // On process exit the OS closes this handle. Keep unpublished document
                // bytes delete-pending while writing, flushing and preparing the reply.
                if (onFlushed != null && !SetFileInformationByHandle(h, 4, new byte[] {1,0,0,0}, 4))
                    throw new IOException("无法保护临时文档，已取消写入。");
                using (var stream = new FileStream(new SafeFileHandle(h.DangerousGetHandle(), false), FileAccess.Write))
                {
                    stream.Write(content, 0, content.Length);
                    stream.Flush(true);
                }
                // Keep the validated target locked against writes and renames up
                // to the Win32 rename. A previously missing file must still be absent.
                byte[] name = Encoding.Unicode.GetBytes(path);
                int offset = IntPtr.Size * 2;
                byte[] buffer = new byte[offset + 4 + name.Length + 2];
                if (current != null) buffer[0] = 1;
                Buffer.BlockCopy(BitConverter.GetBytes(name.Length), 0, buffer, offset, 4);
                Buffer.BlockCopy(name, 0, buffer, offset + 4, name.Length);
                if (onFlushed != null)
                {
                    onFlushed(h);
                    if (!SetFileInformationByHandle(h, 4, new byte[4], 4))
                        throw new IOException("临时文档无法提交，已取消写入。");
                }
                if (current != null) current.Dispose();
                if (!SetFileInformationByHandle(h, 3, buffer, (uint)buffer.Length))
                    throw new IOException("文件原子保存失败，请检查占用、权限或外部更改。系统错误 " + Marshal.GetLastWin32Error());
            }
            catch
            {
                SetFileInformationByHandle(h, 4, new byte[] {1,0,0,0}, 4);
                throw;
            }
        }
    }
}

