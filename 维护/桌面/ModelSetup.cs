using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

// The UI selects a model ID and an origin. Names, hashes and URLs never come from UI data.
internal static class ModelSetup
{
    const string Publisher = "https://huggingface.co/";
    const string Mirror = "https://hf-mirror.com/";
    const string Revision = "AtomicChat/Qwen4-35B-A3B-GGUF/resolve/8e0c58c2d6f9e7d6702cf4b4e00803530802c250/";
    const int Block = 1024 * 1024;

    sealed class Part
    {
        public readonly string Name, Hash;
        public readonly long Size;
        public Part(string name, long size, string hash) { Name = name; Size = size; Hash = hash; }
    }
    static readonly Part[] IQ2 = {
        new Part("Qwen4-35B-A3B-AD-IQ2_XS-PLE-00001-of-00002.gguf", 12578576672L, "0067808d48a47a8db6550121f6ea49660fdcbb9fdae0a856ea177a2e713eb64d"),
        new Part("Qwen4-35B-A3B-AD-IQ2_XS-PLE-00002-of-00002.gguf", 11520258240L, "864fccf96080ea16aad8d15b85bab4fdae8a193b28ff44f6907bf6b3f1f1fae2")
    };
    static readonly Part[] Q4 = {
        new Part("Qwen4-35B-A3B-AD-Q4-Quality-00001-of-00002.gguf", 24349303072L, "2ecf1c847fbb7a779c0afa53ae93c20a00fb4d5bc5089f2b97145c3060674c9a"),
        new Part("Qwen4-35B-A3B-AD-Q4-Quality-00002-of-00002.gguf", 11520258240L, "87f93c3fa7af32de696c7d4442e76a193217ffc8ea75f7839930dc4180dc4a13")
    };

    public static string Status(string root)
    {
        return "{\"IQ2\":" + (Ready(root, "IQ2", IQ2) ? "true" : "false") +
               ",\"Q4\":" + (Ready(root, "Q4", Q4) ? "true" : "false") + "}";
    }
    static bool Ready(string root, string key, Part[] list)
    {
        try
        {
            using (var dirs = new Directories())
            {
                var path = dirs.Lock(Path.Combine(Local(root), "models", key), false);
                foreach (var p in list)
                    using (var f = Open(Path.Combine(path, p.Name), false))
                        if (f.Length != p.Size) return false;
                return true;
            }
        }
        catch (Exception) { return false; }
    }

    public static Task<string> Install(string root, string key, string source, string directory,
                                       Action<string> progress, CancellationToken token)
    {
        return Task.Run(() => {
            token.ThrowIfCancellationRequested();
            if (key != "IQ2" && key != "Q4") throw new ArgumentException("请选择 IQ2 或 Q4。");
            if (source != "publisher" && source != "mirror" && source != "folder")
                throw new ArgumentException("未知的模型来源。");
            var parts = key == "IQ2" ? IQ2 : Q4;
            var output = new Reporter(progress);
            var block = new byte[Block];
            using (var dirs = new Directories())
            {
                var app = dirs.Lock(Local(root), false);
                string input = source == "folder" ? dirs.Lock(Local(directory), false) : null;
                var dest = dirs.Lock(Path.Combine(app, "models", key), true);
                for (int i = 0; i < parts.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var p = parts[i];
                    output.Label = key + " " + (i+1) + "/2 ";
                    string path = Path.Combine(dest, p.Name);
                    if (path.Length > 225) throw new IOException("应用路径过长，请移至更短的路径。");
                    try
                    {
                        using (var f = Open(path, false))
                        {
                            if (!Check(f, p, block, output, token))
                                throw new InvalidDataException("已有分片大小或 SHA-256 不符，已保留原件。请先移走 " + p.Name);
                        }
                        continue;
                    }
                    catch (FileNotFoundException) { }

                    using (var temp = Open(path + ".qwen4.part", true))
                    {
                        if (temp.Length > p.Size) Bad(temp, path);
                        long need = p.Size - temp.Length;
                        if (need > new DriveInfo(Path.GetPathRoot(dest)).AvailableFreeSpace)
                            throw new IOException("磁盘空间不足。本分片还需 " + need + " 字节。");
                        temp.Position = temp.Length;
                        if (need > 0 && input != null)
                        {
                            using (var from = Open(Path.Combine(input, p.Name), false))
                            {
                                if (from.Length != p.Size) throw new InvalidDataException("导入文件大小不符：" + p.Name);
                                from.Position = temp.Position;
                                Copy(from, temp, p, block, output, token, "导入");
                            }
                        }
                        else if (need > 0)
                            Download((source == "publisher" ? Publisher : Mirror) + Revision + p.Name,
                                     temp, p, block, output, token);
                        temp.Flush(true);
                        if (!Check(temp, p, block, output, token)) Bad(temp, path);
                        token.ThrowIfCancellationRequested();
                        Rename(temp, path);
                    }
                }
            }
            return "已安装并校验 " + key + "（两片均通过 SHA-256）";
        }, token);
    }

    static void Bad(FileStream temp, string path)
    {
        string bad = path + ".bad-" + Guid.NewGuid().ToString("N").Substring(0, 12);
        Rename(temp, bad);
        throw new InvalidDataException("分片校验失败。请检查来源并重试。异常文件保留为 " + Path.GetFileName(bad));
    }

    sealed class Reporter
    {
        public string Label;
        readonly Action<string> send;
        readonly Stopwatch watch = Stopwatch.StartNew();
        public Reporter(Action<string> progress) { send = progress; }
        public void Report(string action, long done, long total, bool force)
        {
            if (send == null || (!force && watch.ElapsedMilliseconds < 500)) return;
            watch.Restart();
            send(Label + action + " " + (100.0 * done / total).ToString("0.0") + "%");
        }
    }

    static bool Check(FileStream f, Part part, byte[] block, Reporter output, CancellationToken token)
    {
        if (f.Length != part.Size) return false;
        f.Position = 0;
        using (var hash = SHA256.Create())
        {
            output.Report("校验 SHA-256", 0, part.Size, true);
            for (;;)
            {
                token.ThrowIfCancellationRequested();
                int n = f.Read(block, 0, block.Length);
                if (n == 0) break;
                hash.TransformBlock(block, 0, n, block, 0);
                output.Report("校验 SHA-256", f.Position, part.Size, false);
            }
            hash.TransformFinalBlock(block, 0, 0);
            return f.Position == part.Size &&
                   String.Equals(BitConverter.ToString(hash.Hash).Replace("-", ""), part.Hash, StringComparison.OrdinalIgnoreCase);
        }
    }

    static void Copy(Stream input, FileStream output, Part part, byte[] block,
                     Reporter progress, CancellationToken token, string action)
    {
        progress.Report(action, output.Position, part.Size, true);
        while (output.Position < part.Size)
        {
            token.ThrowIfCancellationRequested();
            int n = input.Read(block, 0, (int)Math.Min(block.Length, part.Size - output.Position));
            if (n == 0) throw new EndOfStreamException("传输中断，重试可继续。");
            token.ThrowIfCancellationRequested();
            output.Write(block, 0, n);
            progress.Report(action, output.Position, part.Size, false);
        }
    }

    static void Download(string url, FileStream temp, Part part, byte[] block, Reporter progress, CancellationToken token)
    {
        using (var handler = new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
            Credentials = null, UseProxy = false, SslProtocols = SslProtocols.Tls12
        })
        using (var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45) })
        {
            for (int attempt = 0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    progress.Report(attempt == 0 ? "连接下载站" : "重新连接", temp.Position, part.Size, true);
                    Fetch(client, new Uri(url), temp, part, block, progress, token);
                    return;
                }
                catch (Exception e)
                {
                    token.ThrowIfCancellationRequested();
                    if (!(e is IOException || e is HttpRequestException || e is TaskCanceledException || e is WebException)) throw;
                    if (attempt >= 2) throw new IOException("下载中断，已保留断点。请重试或改选其他来源。", e);
                    token.WaitHandle.WaitOne(1000 << attempt);
                }
            }
        }
    }

    static void Fetch(HttpClient client, Uri uri, FileStream temp, Part p, byte[] block,
                      Reporter progress, CancellationToken token)
    {
        long start = temp.Position;
        bool mirrorSelected = uri.Host == "hf-mirror.com";
        for (int hop = 0; hop < 6; hop++)
        {
            token.ThrowIfCancellationRequested();
            string host = uri.IdnHost;
            if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                !(host == "huggingface.co" || host.EndsWith(".hf.co", StringComparison.Ordinal) ||
                  host.EndsWith(".huggingface.co", StringComparison.Ordinal) ||
                  (mirrorSelected && (host == "hf-mirror.com" || host.EndsWith(".hf-mirror.com", StringComparison.Ordinal)))))
                throw new InvalidDataException("下载站返回了未许可的跳转地址。");
            using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
            {
                request.Headers.Range = new RangeHeaderValue(start, p.Size - 1);
                request.Headers.AcceptEncoding.ParseAdd("identity");
                using (var response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).GetAwaiter().GetResult())
                {
                    int status = (int)response.StatusCode;
                    if ((status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                         && response.Headers.Location != null)
                    {
                        uri = new Uri(uri, response.Headers.Location);
                        continue;
                    }
                    if (status == 206)
                    {
                        var range = response.Content.Headers.ContentRange;
                        if (range == null || range.Unit != "bytes" || range.From != start ||
                            range.To != p.Size - 1 || range.Length != p.Size)
                            throw new InvalidDataException("服务器返回的文件范围不符，已保留断点。");
                    }
                    else if (status != 200 || start != 0)
                    {
                        if (status >= 500 || status == 408 || status == 429) throw new HttpRequestException("HTTP " + status);
                        throw new InvalidDataException("下载失败（HTTP " + status + "），请检查来源和断点续传支持。");
                    }
                    long? length = response.Content.Headers.ContentLength;
                    if ((length.HasValue && length.Value != p.Size - start) || response.Content.Headers.ContentEncoding.Count != 0)
                        throw new InvalidDataException("下载响应长度或编码不符。");
                    using (var data = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                    using (token.Register(() => data.Dispose()))
                    {
                        if (data.CanTimeout) data.ReadTimeout = 60000;
                        Copy(data, temp, p, block, progress, token, "下载");
                    }
                    return;
                }
            }
        }
        throw new InvalidDataException("下载站跳转过多。");
    }

    static string Local(string path)
    {
        if (String.IsNullOrWhiteSpace(path)) throw new ArgumentException("请选择本地文件夹。");
        path = path.Replace('/', '\\');
        if (path.Length < 3 || !Char.IsLetter(path[0]) || path[1] != ':' || path[2] != '\\' || path.IndexOf(':', 2) >= 0)
            throw new ArgumentException("仅支持本地磁盘的绝对路径。");
        foreach (string name in path.Substring(3).Split('\\'))
            if (name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal))
                throw new ArgumentException("目录名无效。");
        string full = Path.GetFullPath(path);
        DriveType drive = new DriveInfo(Path.GetPathRoot(full)).DriveType;
        if (drive != DriveType.Fixed && drive != DriveType.Removable) throw new ArgumentException("请选择本地磁盘。");
        return full;
    }

    // Keep every ancestor open without FILE_SHARE_DELETE, including while we create a child.
    sealed class Directories : IDisposable
    {
        readonly List<SafeFileHandle> held = new List<SafeFileHandle>();
        public string Lock(string path, bool create)
        {
            string at = Path.GetPathRoot(path);
            foreach (var name in path.Substring(at.Length).Split(new[]{'\\'}, StringSplitOptions.RemoveEmptyEntries))
            {
                at = Path.Combine(at, name);
                if (create && !Directory.Exists(at)) Directory.CreateDirectory(at);
                held.Add(Handle(at, true, false));
            }
            return at;
        }
        public void Dispose() { for (int i = held.Count - 1; i >= 0; i--) held[i].Dispose(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileInfoNative
    {
        public uint Attributes, CreatedLo, CreatedHi, AccessLo, AccessHi, WriteLo, WriteHi,
                    Volume, SizeHi, SizeLo, Links, IndexHi, IndexLo;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInfoNative info);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, byte[] data, uint length);

    static SafeFileHandle Handle(string path, bool folder, bool staging)
    {
        // OPEN_REPARSE_POINT prevents following a symbolic link even when it appeared during the open.
        var h = CreateFileW(path, folder ? 0x80u : staging ? 0xC0010000u : 0x80000000u,
                            folder ? 3u : 1u, IntPtr.Zero, staging ? 4u : 3u,
                            0x00200000u | (folder ? 0x02000000u : 0x08000000u), IntPtr.Zero);
        try
        {
            if (h.IsInvalid)
            {
                int code = Marshal.GetLastWin32Error();
                if (code == 2) throw new FileNotFoundException("找不到 " + Path.GetFileName(path), path);
                throw new IOException("无法打开 " + Path.GetFileName(path) + "：" + new Win32Exception(code).Message);
            }
            FileInfoNative info;
            if (!GetFileInformationByHandle(h, out info)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if ((info.Attributes & 0x400) != 0 || ((info.Attributes & 0x10) != 0) != folder ||
                (staging && info.Links != 1))
                throw new IOException("拒绝使用重解析点、异常文件或带硬链接的临时文件：" + Path.GetFileName(path));
            return h;
        }
        catch { h.Dispose(); throw; }
    }

    static FileStream Open(string path, bool staging)
    {
        var h = Handle(path, false, staging);
        try { return new FileStream(h, staging ? FileAccess.ReadWrite : FileAccess.Read, 65536, false); }
        catch { h.Dispose(); throw; }
    }

    // FileRenameInfo, ReplaceIfExists=false. Rename the same verified handle, never reopen by name.
    static void Rename(FileStream file, string path)
    {
        byte[] name = Encoding.Unicode.GetBytes(path);
        int offset = IntPtr.Size * 2;
        var data = new byte[offset + 4 + name.Length + 2];
        Buffer.BlockCopy(BitConverter.GetBytes(name.Length), 0, data, offset, 4);
        Buffer.BlockCopy(name, 0, data, offset + 4, name.Length);
        if (!SetFileInformationByHandle(file.SafeFileHandle, 3, data, (uint)data.Length))
            throw new IOException("无法落盘，已保留临时文件：" + new Win32Exception(Marshal.GetLastWin32Error()).Message);
    }
}
