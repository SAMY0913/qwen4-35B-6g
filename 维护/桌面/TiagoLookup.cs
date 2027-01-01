using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal static class TiagoLookup
{
    const string Source = "Tiago · search.tiago.zip";
    const string Root = "https://search.tiago.zip";
    const int MaxBytes = 384 * 1024;
    static readonly HttpClient Client = Create();
    static HttpClient Create()
    {
        var h = new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false,
            UseDefaultCredentials = false, Credentials = null, UseProxy = true,
            SslProtocols = SslProtocols.Tls12,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        var c = new HttpClient(h) { MaxResponseContentBufferSize = MaxBytes,
            Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Qwen4Desktop/1.1 (user-initiated public web search)");
        return c;
    }
    static object Get(object obj, string name)
    {
        var d = obj as Dictionary<string,object>;
        object value;
        return d != null && d.TryGetValue(name,out value) ? value : null;
    }
    static string Text(object obj, int limit)
    {
        string x = WebUtility.HtmlDecode(obj as string ?? "");
        x = Regex.Replace(x,@"<[^<>]{0,256}>"," ").Replace("<","").Replace(">","");
        x = Regex.Replace(x,@"[\s\p{Cc}\p{Cf}]+"," ").Trim();
        if (x.Length <= limit) return x;
        return x.Substring(0,Char.IsHighSurrogate(x[limit-2]) ? limit-2 : limit-1) + "…";
    }
    // Accept only plain DNS names. Returned URLs are metadata and must never be fetched here.
    static bool PublicName(string host)
    {
        if (String.IsNullOrEmpty(host) || host.Length > 253 ||
            !Regex.IsMatch(host,@"\A(?:[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\.)+[a-zA-Z]{2,63}\z"))
            return false;
        string name = host.ToLowerInvariant();
        return !Regex.IsMatch(name, @"(?:^|\.)(?:localhost|local|localdomain|internal|intranet|lan|corp|private|home|arpa|onion|invalid|example|test|alt|svc|localtest\.me|nip\.io|sslip\.io|lvh\.me|search\.tiago\.zip)\z");
    }
    static bool Valid(string raw, string host)
    {
        if (!PublicName(host) || String.IsNullOrEmpty(raw) || raw.Length > 2048 ||
            !raw.StartsWith("https://" + host + "/",StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(raw,@"[\s\p{Cc}\p{Cf}\\<>""']|%(?![0-9a-fA-F]{2})|%(?:0[0aAdD]|5[cC])"))
            return false;
        Uri url;
        return Uri.TryCreate(raw,UriKind.Absolute,out url) && url.Scheme == "https" &&
            url.IsDefaultPort && url.UserInfo.Length == 0 && url.HostNameType == UriHostNameType.Dns &&
            String.Equals(url.Host,host,StringComparison.OrdinalIgnoreCase);
    }
    static void Rate(HttpResponseMessage r)
    {
        if ((int)r.StatusCode == 429)
            throw new InvalidOperationException("Tiago 检索频率受限，请稍后重试。");
    }
    static async Task<string> Resolve(string raw, string host, CancellationToken token)
    {
        if (Valid(raw,host)) return raw;
        if (!PublicName(host) || String.IsNullOrEmpty(raw) ||
            !Regex.IsMatch(raw,@"\Ahttps://search\.tiago\.zip/go/v1/[A-Za-z0-9_-]{12,4096}\.[A-Za-z0-9_-]{43}\z"))
            return null;
        // Fixed host and fixed route only. Inspect the 302 and never visit its destination.
        using (var r = await Client.GetAsync(raw,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false)) {
            token.ThrowIfCancellationRequested();
            Rate(r);
            if (r.StatusCode != HttpStatusCode.Found) return null;
            IEnumerable<string> values;
            if (!r.Headers.TryGetValues("Location",out values)) return null;
            string result = null;
            foreach (string s in values) {
                if (result != null || !Valid(s,host)) return null;
                result = s;
            }
            return result;
        }
    }
    static async Task<string> ResolveOne(string link,string host,CancellationToken request,CancellationToken budget){
        try{return await Resolve(link,host,budget).ConfigureAwait(false);}
        catch(HttpRequestException){request.ThrowIfCancellationRequested();return null;}
        catch(OperationCanceledException){request.ThrowIfCancellationRequested();return null;}
    }
    public static async Task<string> Search(string query, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string q = query ?? "";
        if (q.StartsWith("tiago|",StringComparison.Ordinal)) q = q.Substring(6);
        if (String.IsNullOrWhiteSpace(q) || q.Length > 80 ||
            Regex.IsMatch(q,@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}\\|@]|://|^[ /]*[/~]|\b[A-Za-z]:/"))
            throw new ArgumentException("请输入 1 至 80 个字符的单行公开关键词，请勿提交网址、邮箱或文件路径。");
        var utf = new UTF8Encoding(false,true);
        try { utf.GetByteCount(q); }
        catch (EncoderFallbackException) { throw new ArgumentException("关键词包含无效字符。"); }
        var js = new JavaScriptSerializer { MaxJsonLength = MaxBytes, RecursionLimit = 24 };
        using (var budget = CancellationTokenSource.CreateLinkedTokenSource(token)) {
            budget.CancelAfter(15000);
            var ct = budget.Token;
            try {
                object root;
                string payload = js.Serialize(new { query = q.Trim(), type = "web", page = 0 });
                using (var content = new StringContent(payload,utf,"application/json"))
                using (var r = await Client.PostAsync(Root + "/api",content,ct).ConfigureAwait(false)) {
                    ct.ThrowIfCancellationRequested();
                    Rate(r);
                    if ((int)r.StatusCode != 200)
                        throw new InvalidOperationException("Tiago 检索失败（HTTP " + (int)r.StatusCode + "）。");
                    var type = r.Content.Headers.ContentType;
                    if (type == null || !String.Equals(type.MediaType,"application/json",StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Tiago 未返回 JSON。");
                    var bytes = await r.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    try { root = js.DeserializeObject(utf.GetString(bytes)); }
                    catch (Exception) { throw new InvalidOperationException("Tiago 返回的资料格式异常。"); }
                }
                object group = Get(root,"results");
                object web = Get(group,"web");
                var rows = Get(web,"results") as object[];
                if (group == null || (web != null && rows == null))
                    throw new InvalidOperationException("Tiago 返回的资料格式异常。");
                var items = new List<object>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var batch = new List<Task<string>>();
                var titles = new List<string>();
                var snippets = new List<string>();
                int attempts = 0;
                foreach (object row in rows ?? new object[0]) {
                    ct.ThrowIfCancellationRequested();
                    string host = Get(Get(row,"meta_url"),"hostname") as string;
                    string title = Text(Get(row,"title"),110);
                    string raw = Get(row,"url") as string;
                    if (!PublicName(host) || title.Length == 0 || String.IsNullOrEmpty(raw)) continue;
                    if (++attempts > 12) break;
                    batch.Add(ResolveOne(raw,host,token,ct));
                    titles.Add(title);
                    snippets.Add(Text(Get(row,"description") ?? Get(row,"snippet"),280));
                }
                // The fixed provider may wrap URLs. Follow no destinations and keep ranking stable.
                var urls = await Task.WhenAll(batch).ConfigureAwait(false);
                var passages=await ExaLookup.Interviews(q,urls,token).ConfigureAwait(false);
                for(int i=0;i<urls.Length && items.Count<10;i++){
                    var url=urls[i];
                    if(url==null||!seen.Add(url))continue;
                    string excerpt;
                    bool article=passages.TryGetValue(url,out excerpt);
                    items.Add(new { title=titles[i], url, snippet=article?excerpt:snippets[i],article });
                }
                token.ThrowIfCancellationRequested();
                return js.Serialize(new { source = Source, items });
            }
            catch (OperationCanceledException) {
                token.ThrowIfCancellationRequested();
                throw new TimeoutException("Tiago 检索超时，请稍后重试。");
            }
            catch (HttpRequestException) {
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("无法读取 Tiago，请检查网络或响应大小。");
            }
        }
    }
}

