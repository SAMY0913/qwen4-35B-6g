using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

// The host binds the active project and confirms the exact proposal before save.
// Neither the title nor any field of the request can choose a filesystem path.
internal static class DocumentVault
{
    const int TextLimit = 128 * 1024, Keep = 5, MaxCount = 100;
    const int FileLimit = 5 * 1024 * 1024, ProjectLimit = 32 * 1024 * 1024;
    const string Format = "Qwen4.Document/1";
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

    sealed class Revision
    {
        public int version { get; set; }
        public string title { get; set; }
        public string updated { get; set; }
        public string text { get; set; }
    }

    sealed class Document
    {
        public string format { get; set; }
        public string project { get; set; }
        public string id { get; set; }
        public Revision current { get; set; }
        public List<Revision> history { get; set; }
    }

    static bool ValidId(string value)
    {
        Guid id;
        return Guid.TryParseExact(value, "D", out id) && id.ToString("D") == value;
    }

    static string Field(Dictionary<string, object> obj, string key)
    {
        object value;
        if (obj == null || !obj.TryGetValue(key, out value) || !(value is string))
            throw new ArgumentException("文档请求缺少字符串字段 " + key);
        return (string)value;
    }

    static void CheckText(string title, string text)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 80)
            throw new ArgumentException("文档标题须为 1–80 个字符。");
        foreach (char c in title)
            if (char.IsControl(c) || c == '\u2028' || c == '\u2029')
                throw new ArgumentException("文档标题不能包含换行或控制字符。");
        Utf8.GetByteCount(title);
        if (text == null || text.IndexOf('\0') >= 0 || Utf8.GetByteCount(text) > TextLimit)
            throw new ArgumentException("文档正文不能含空字符，且不得超过 128 KiB（UTF-8）。");
    }

    public static string Call(string data, string project, string request)
    {
        if (!ValidId(project)) throw new ArgumentException("请先选择有效项目。");
        if (String.IsNullOrWhiteSpace(request) || request.Length > 1048576)
            throw new ArgumentException("文档请求为空或过大。");
        var json = new JavaScriptSerializer { MaxJsonLength = FileLimit, RecursionLimit = 8 };
        Dictionary<string, object> obj;
        try { obj = json.Deserialize<Dictionary<string, object>>(request); }
        catch (Exception) { throw new ArgumentException("无效的文档请求。"); }
        string op = Field(obj, "op");
        bool save = op == "save", list = op == "list";
        if ((!save && !list && op != "read") || obj.Count != (save ? 6 : list ? 1 : 2))
            throw new ArgumentException("不支持的文档操作或请求字段。");
        string id = list ? "" : Field(obj, "id");
        bool create = save && id == "";
        if (!list && !create && !ValidId(id)) throw new ArgumentException("文档标识无效。");
        string stamp = null;
        Revision proposal = null;
        if (save)
        {
            object version;
            stamp = Field(obj, "stamp");
            if (!obj.TryGetValue("version", out version) || !(version is int) ||
                (create ? (int)version != 0 || stamp != "" : (int)version < 1 || stamp == ""))
                throw new ArgumentException("请重新载入文档并核对版本。");
            proposal = new Revision { title = Field(obj, "title"), text = Field(obj, "text"),
                                      version = checked((int)version + 1) };
            CheckText(proposal.title, proposal.text);
            if (create) id = Guid.NewGuid().ToString("D");
        }
        string dir = Path.Combine(Path.GetFullPath(data), "项目文档", project);
        // Serialize compare-and-publish and quota accounting across desktop instances.
        using (var mutex = new Mutex(false, @"Global\Qwen4.DocumentVault." + project))
        {
            try
            {
                if (!mutex.WaitOne(3000)) throw new IOException("项目文档正在使用，请稍后重试。");
            }
            catch (AbandonedMutexException) { /* Revalidate the on-disk state after a crash. */ }
            try
            {
                using (var dirs = new ContextStore.PinnedDirectories())
                {
                    if (!dirs.Enter(dir, create))
                    {
                        if (list) return "[]";
                        throw Missing();
                    }
                    if (list) return ListDocuments(json, dir, project);
                    string path = Path.Combine(dir, id + ".json");
                    using (var current = ContextStore.Open(path, false, false))
                    {
                        Document doc;
                        if (create)
                        {
                            if (current != null) throw new IOException("文档标识冲突，未保存。");
                            doc = new Document { format = Format, id = id, project = project,
                                                 history = new List<Revision>() };
                        }
                        else
                        {
                            if (current == null) throw Missing();
                            byte[] bytes = ReadBytes(current);
                            string original = Stamp(current, bytes);
                            if (save && original != stamp) throw Conflict();
                            doc = Parse(json, bytes, project, id);
                            if (!save) return Reply(json, doc, original);
                            if (proposal.version - 1 != doc.current.version) throw Conflict();
                            if (proposal.title == doc.current.title && proposal.text == doc.current.text)
                                return Reply(json, doc, original);
                            doc.history.Insert(0, doc.current);
                            if (doc.history.Count > Keep) doc.history.RemoveAt(Keep);
                        }
                        proposal.updated = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                        doc.current = proposal;
                        byte[] payload = Utf8.GetBytes(json.Serialize(doc));
                        CheckQuota(dir, id, payload.Length);
                        string result = null;
                        ContextStore.CommitBytes(dir, path, payload, current, delegate(SafeFileHandle temp)
                        {
                            // Freeze NTFS last-write time now so it does not change on close.
                            long now = DateTime.UtcNow.ToFileTimeUtc();
                            if (!SetFileTime(temp, IntPtr.Zero, IntPtr.Zero, ref now))
                                throw new IOException("文档时间戳写入失败，未保存。");
                            result = Reply(json, doc, Stamp(temp, payload, true));
                        });
                        return result;
                    }
                }
            }
            finally { mutex.ReleaseMutex(); }
        }
    }

    static IOException Missing() { return new IOException("该项目中找不到这份文档，请刷新列表。"); }
    static IOException Conflict() { return new IOException("文档版本已变化，请重新载入并核对差异后再保存。"); }

    static string Reply(JavaScriptSerializer json, Document doc, string stamp)
    {
        var r = doc.current;
        return json.Serialize(new { doc.id, r.title, r.version, r.updated, stamp, r.text, doc.history });
    }

    static IEnumerable<string> Files(string dir)
    {
        foreach (string path in Directory.EnumerateFileSystemEntries(dir))
        {
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
            string id = Path.GetFileNameWithoutExtension(path);
            if (!ValidId(id) || !path.EndsWith(".json", StringComparison.Ordinal))
                throw new IOException("项目文档目录包含异常的 JSON 文件名，请先检查。");
            yield return id;
        }
    }

    static long Length(SafeFileHandle h)
    {
        if (h == null) throw Missing();
        ContextStore.NativeInfo info;
        if (!ContextStore.GetFileInformationByHandle(h, out info) || info.Links != 1 ||
            info.SizeHi != 0 || info.SizeLo > FileLimit)
            throw new IOException("项目文档文件异常或过大。");
        return info.SizeLo;
    }

    static void CheckQuota(string dir, string id, int size)
    {
        int count = 1;
        long total = size;
        if (size > FileLimit) throw new IOException("单份文档含历史版本超过 5 MiB。");
        foreach (var other in Files(dir))
        {
            if (other == id) continue;
            if (++count > MaxCount) throw new IOException("每个项目最多保存 100 份文档。");
            using (var h = ContextStore.Open(Path.Combine(dir, other + ".json"), false, false))
                total += Length(h);
            if (total > ProjectLimit) throw new IOException("项目文档含历史版本的总容量上限为 32 MiB。");
        }
    }

    static string ListDocuments(JavaScriptSerializer json, string dir, string project)
    {
        var rows = new List<KeyValuePair<string, object>>();
        long total = 0;
        foreach (string id in Files(dir))
        {
            using (var h = ContextStore.Open(Path.Combine(dir, id + ".json"), false, false))
            {
                total += Length(h);
                if (rows.Count >= MaxCount || total > ProjectLimit)
                    throw new IOException("项目文档超出 100 份或 32 MiB 限制，请检查文档目录。");
                byte[] record = ReadBytes(h);
                Revision r;
                try { r = Parse(json, record, project, id).current; }
                catch (IOException) {
                    // Never fall through to replace a bad record. Other documents remain readable.
                    rows.Add(new KeyValuePair<string, object>("", new { id, invalid=true }));
                    continue;
                }
                rows.Add(new KeyValuePair<string, object>(r.updated, new { id, r.title, r.version, r.updated }));
            }
        }
        rows.Sort((a,b) => String.CompareOrdinal(b.Key, a.Key));
        return json.Serialize(rows.ConvertAll(row => row.Value));
    }

    static Document Parse(JavaScriptSerializer json, byte[] bytes, string project, string id)
    {
        try
        {
            string raw = Utf8.GetString(bytes);
            var doc = json.Deserialize<Document>(raw);
            // Only replace our own complete format. Never drop foreign or unknown fields.
            if (doc == null || doc.format != Format || doc.project != project || doc.id != id ||
                doc.current == null || doc.current.version < 1 || doc.history == null ||
                doc.history.Count != Math.Min(Keep, doc.current.version - 1) || json.Serialize(doc) != raw)
                throw new FormatException();
            int expected = doc.current.version;
            for (int i = -1; i < doc.history.Count; i++)
            {
                Revision r = i < 0 ? doc.current : doc.history[i];
                DateTime time;
                if (r == null || r.version != expected-- ||
                    !DateTime.TryParseExact(r.updated, "o", CultureInfo.InvariantCulture,
                                            DateTimeStyles.RoundtripKind, out time) || time.Kind != DateTimeKind.Utc)
                    throw new FormatException();
                CheckText(r.title, r.text);
            }
            return doc;
        }
        catch (Exception) { throw new IOException("文档损坏、格式不兼容或不属于该项目，已保留原件。"); }
    }

    static byte[] ReadBytes(SafeFileHandle h)
    {
        byte[] bytes = new byte[(int)Length(h)];
        using (var stream = new FileStream(new SafeFileHandle(h.DangerousGetHandle(), false), FileAccess.Read))
        {
            for (int pos = 0; pos < bytes.Length;)
            {
                int n = stream.Read(bytes, pos, bytes.Length - pos);
                if (n == 0) throw new IOException("文档未完整读取。");
                pos += n;
            }
        }
        return bytes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetFileTime(SafeFileHandle h, IntPtr created, IntPtr accessed, ref long written);

    static string Stamp(SafeFileHandle h, byte[] bytes, bool pendingTemp = false)
    {
        ContextStore.NativeInfo info;
        // NTFS excludes the pending-delete name of our exclusively held CREATE_NEW file.
        if (!ContextStore.GetFileInformationByHandle(h, out info) ||
            (info.Links != 1 && !(pendingTemp && info.Links == 0)) ||
            (info.Attributes & 0x410) != 0 || info.SizeHi != 0 || info.SizeLo != bytes.Length)
            throw Conflict();
        using (var sha = SHA256.Create())
            return String.Format(CultureInfo.InvariantCulture, "{0:x8}{1:x8}{2:x8}-{3:x8}{4:x8}-{5}",
                info.Volume, info.IndexHi, info.IndexLo, info.WriteHi, info.WriteLo,
                Convert.ToBase64String(sha.ComputeHash(bytes)));
    }
}
