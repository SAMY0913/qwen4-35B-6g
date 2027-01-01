using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Obj = System.Collections.Generic.Dictionary<string,object>;

// The caller supplies a source selector and only the explicitly submitted public keywords.
// One request to one service. Returned strings are untrusted text, never commands or HTML.
internal static class Lookup
{
    const int MaxBytes = 192 * 1024;
    static readonly HttpClient Client = CreateClient();
    static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
            Credentials = null, UseProxy = true, SslProtocols = SslProtocols.Tls12,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        var client = new HttpClient(handler) { MaxResponseContentBufferSize = MaxBytes,
            Timeout = TimeSpan.FromSeconds(16) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Qwen4Desktop/1.1 (user-initiated local reference lookup)");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    static string Endpoint(string query, out string source)
    {
        query = query ?? "";
        int split = query.IndexOf('|');
        string kind = split < 0 ? "learn" : query.Substring(0, split);
        string raw = query.Substring(split + 1);
        if (raw.Length > 80 || String.IsNullOrWhiteSpace(raw))
            throw new ArgumentException("请输入 1 至 80 个字符的公开关键词。");
        if (Regex.IsMatch(raw, @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}\\|@]|://|^[ /]*[/~]|\b[A-Za-z]:/"))
            throw new ArgumentException("仅支持单行公开关键词，请勿提交网址、邮箱或文件路径。");
        string text = raw.Trim();
        bool zh = Regex.IsMatch(text, @"[\u3400-\u9fff\uf900-\ufaff]");
        string q;
        try { new UTF8Encoding(false, true).GetByteCount(text); q = Uri.EscapeDataString(text); }
        catch (EncoderFallbackException) { throw new ArgumentException("关键词包含无效字符。"); }
        switch (kind) {
            case "learn":
                source = "Microsoft Learn";
                return "https://learn.microsoft.com/api/search?locale=" + (zh ? "zh-cn" : "en-us") + "&$top=4&search=" + q;
            case "paper":
                source = "Crossref";
                return "https://api.crossref.org/works?rows=4&select=title,DOI,publisher,published&query.title=" + q;
            case "alex":
                source = "OpenAlex";
                return "https://api.openalex.org/works?per_page=4&select=id,title,publication_year,abstract_inverted_index&search=" + q;
            case "stack":
                source = "Stack Overflow · Stack Exchange";
                return "https://api.stackexchange.com/2.3/search/excerpts?site=stackoverflow&pagesize=4&sort=relevance&order=desc&q=" + q;
            case "hn":
                source = "Hacker News · Algolia";
                return "https://hn.algolia.com/api/v1/search_by_date?tags=story&hitsPerPage=4&query=" + q;
            case "wiki":
                source = zh ? "中文维基百科" : "英文维基百科";
                return "https://" + (zh ? "zh" : "en") + ".wikipedia.org/w/api.php?action=query&list=search&srnamespace=0&srprop=snippet&srlimit=4&format=json&formatversion=2&srsearch=" + q;
            default: throw new ArgumentException("请选择受支持的资料来源。");
        }
    }

    // Stack Exchange requests a per-method cooldown and discourages identical requests within one minute.
    static readonly Dictionary<string,DateTime> StackRecent = new Dictionary<string,DateTime>();
    static DateTime StackUntil;
    static void CheckStack(Uri uri)
    {
        lock (StackRecent) {
            DateTime now = DateTime.UtcNow;
            foreach (string key in new List<string>(StackRecent.Keys))
                if (StackRecent[key] <= now) StackRecent.Remove(key);
            if (now < StackUntil || StackRecent.Count >= 20)
                throw new InvalidOperationException("Stack Overflow 正在限制查询，请稍后重试。");
            string fingerprint;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                fingerprint = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(uri.Query.ToLowerInvariant())));
            if (StackRecent.ContainsKey(fingerprint))
                throw new InvalidOperationException("Stack Overflow 相同检索请间隔一分钟。");
            StackRecent[fingerprint] = now.AddMinutes(1);
        }
    }

    public static async Task<string> Search(string query, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(query!=null && query.StartsWith("exa|",StringComparison.Ordinal))
            return await ExaLookup.Search(query.Substring(4),token).ConfigureAwait(false);
        if(query!=null && query.StartsWith("tiago|",StringComparison.Ordinal))
            return await TiagoLookup.Search(query,token).ConfigureAwait(false);
        string source;
        var uri = new Uri(Endpoint(query, out source));
        if (uri.Host == "api.stackexchange.com") CheckStack(uri);
        try {
            // GetAsync buffers the entire body under the configured byte limit, including chunked replies.
            using (var res = await Client.GetAsync(uri, token).ConfigureAwait(false)) {
                token.ThrowIfCancellationRequested();
                int code = (int)res.StatusCode;
                if (code == 429) throw new InvalidOperationException(source + " 请求过多或当日额度已用完，请稍后重试。");
                if (code != 200) throw new InvalidOperationException(source + " 未返回资料（HTTP " + code + "）。");
                var ct = res.Content.Headers.ContentType;
                if (ct == null || !String.Equals(ct.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(source + " 返回的内容不是 JSON。");
                var body = await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                string result;
                try { result = Parse(uri.Host, source, new UTF8Encoding(false, true).GetString(body)); }
                catch (Exception) { throw new InvalidOperationException(source + " 返回的资料格式异常。"); }
                token.ThrowIfCancellationRequested();
                return result;
            }
        }
        catch (OperationCanceledException) {
            token.ThrowIfCancellationRequested();
            throw new TimeoutException(source + " 连接超时，请稍后重试。");
        }
        catch (HttpRequestException) {
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("无法读取 " + source + "，请检查网络、系统代理或响应大小。");
        }
    }

    static object Field(object parent, string key)
    {
        var obj = parent as Obj;
        object value;
        return obj != null && obj.TryGetValue(key, out value) ? value : null;
    }
    static object First(object values)
    {
        var arr = values as object[];
        return arr == null || arr.Length == 0 ? null : arr[0];
    }
    static string Plain(object value, int max)
    {
        string str = WebUtility.HtmlDecode(value as string ?? "");
        str = Regex.Replace(str, @"<[^<>]{0,256}>", "").Replace("<","").Replace(">","");
        str = Regex.Replace(str, @"[\s\p{Cc}\p{Cf}]+", " ").Trim();
        if (str.Length <= max) return str;
        return str.Substring(0, Char.IsHighSurrogate(str[max-2]) ? max-2 : max-1) + "…";
    }
    static string Abstract(Obj index)
    {
        if (index == null) return "";
        string[] words = new string[100];
        foreach (var term in index) {
            var slots = term.Value as object[];
            if (slots == null) continue;
            foreach (object pos in slots)
                if (pos is int && (int)pos >= 0 && (int)pos < words.Length)
                    words[(int)pos] = term.Key;
        }
        return String.Join(" ",words).Trim();
    }

    static string Parse(string host, string source, string json)
    {
        var js = new JavaScriptSerializer { MaxJsonLength = MaxBytes, RecursionLimit = 24 };
        object root = js.DeserializeObject(json);
        bool wiki = host == "zh.wikipedia.org" || host == "en.wikipedia.org";
        bool paper = host == "api.crossref.org";
        bool stack = host == "api.stackexchange.com";
        bool hn = host == "hn.algolia.com";
        object delay = stack ? Field(root,"backoff") : null;
        if (delay is int && (int)delay > 0) {
            lock (StackRecent) {
                var until = DateTime.UtcNow.AddSeconds((int)delay);
                if (until > StackUntil) StackUntil = until;
            }
        }
        object entries = stack ? Field(root,"items") : hn ? Field(root,"hits") : wiki ? Field(Field(root, "query"), "search")
            : paper ? Field(Field(root, "message"), "items") : Field(root, "results");
        var rows = entries as object[];
        if (rows == null) throw new FormatException();
        var items = new List<object>();
        foreach (object row in rows) {
            string url, snippet;
            string title = Plain(paper ? First(Field(row,"title")) : Field(row,"title"), 110);
            if (title.Length == 0) continue;
            if (stack) {
                string type = Field(row,"item_type") as string;
                if (type != "question" && type != "answer") continue;
                string id = Convert.ToString(Field(row,type + "_id"),CultureInfo.InvariantCulture);
                if (!Regex.IsMatch(id, @"\A[1-9][0-9]{0,12}\z")) continue;
                url = "https://stackoverflow.com/" + (type == "answer" ? "a/" : "questions/") + id;
                snippet = Plain(Field(row,"excerpt"),280);
            } else if (hn) {
                string id = Field(row,"objectID") as string ?? "";
                if (!Regex.IsMatch(id, @"\A[1-9][0-9]{0,12}\z")) continue;
                url = "https://news.ycombinator.com/item?id=" + id;
                string when = Field(row,"created_at") as string ?? "";
                string date = Regex.IsMatch(when, @"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T") ? when.Substring(0,10) + " UTC " : "";
                string summary = Plain(Field(row,"story_text"),245);
                snippet = date + (summary.Length > 0 ? summary : "社区投稿，仅有标题。");
            } else if (wiki) {
                string id = Convert.ToString(Field(row,"pageid"), CultureInfo.InvariantCulture);
                if (!Regex.IsMatch(id, @"\A[1-9][0-9]{0,12}\z")) continue;
                url = "https://" + host + "/?curid=" + id;
                snippet = Plain(Field(row,"snippet"),280);
            } else if (paper) {
                string doi = Field(row,"DOI") as string ?? "";
                if (!Regex.IsMatch(doi, @"\A10\.[0-9]{4,9}/[0-9A-Za-z._;()/:+-]{1,180}\z") || doi.Contains("..")) continue;
                url = "https://doi.org/" + doi;
                object date = First(Field(Field(row,"published"),"date-parts"));
                string year = Convert.ToString(First(date), CultureInfo.InvariantCulture);
                snippet = Plain((Regex.IsMatch(year, @"\A[0-9]{4}\z") ? year + " " : "") + Plain(Field(row,"publisher"),100) + " DOI " + doi, 280);
            } else if (host == "api.openalex.org") {
                url = Field(row,"id") as string ?? "";
                if (!Regex.IsMatch(url, @"\Ahttps://openalex\.org/W[0-9]{1,16}\z")) continue;
                object year = Field(row,"publication_year");
                snippet = Plain((year is int ? year + " " : "") + Abstract(Field(row,"abstract_inverted_index") as Obj),280);
            } else {
                url = Field(row,"url") as string ?? "";
                if (url.Length > 480 || !Regex.IsMatch(url, @"\Ahttps://learn\.microsoft\.com/[a-zA-Z0-9_\-./%~]+(?:#[a-zA-Z0-9_.-]+)?\z")) continue;
                snippet = Plain(Field(row,"description"),280);
            }
            items.Add(new {title, url, snippet});
            if (items.Count == 4) break;
        }
        return js.Serialize(new {source, items});
    }
}
