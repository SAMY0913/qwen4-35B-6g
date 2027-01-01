using System;
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Obj = System.Collections.Generic.Dictionary<string,object>;

// Two fixed read-only provider operations. Never dispatch a server-provided
// tool, execute a search result, or make a request to a URL from search results.
internal static class ExaLookup {
    const string Endpoint="https://mcp.exa.ai/mcp?tools=web_search_exa";
    const string Protocol="2025-03-26";
    const int Limit=384*1024;
    static readonly HttpClient Client = new HttpClient(new HttpClientHandler {
        AllowAutoRedirect=false, UseCookies=false, UseDefaultCredentials=false, Credentials=null,
        UseProxy=true, SslProtocols=SslProtocols.Tls12,
        AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
    }){Timeout=TimeSpan.FromSeconds(18),MaxResponseContentBufferSize=Limit};
    static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=24};}
    static object Val(object obj,string key) {
        var dict=obj as Obj;object o;
        return dict!=null&&dict.TryGetValue(key,out o)?o:null;
    }
    static string S(object obj,string key){return Val(obj,key) as string??"";}
    static Exception Invalid(){return new InvalidOperationException("Exa 返回格式异常，未采用结果。");}
    static Exception Quota(){return new InvalidOperationException("Exa 匿名访问受限或额度已用完，请稍后重试或手动改选来源。");}
    static bool Throttled(string text) {
        return Regex.IsMatch(text,@"(?i)rate[ -]?limit|quota exceeded|exceeded[^\n]{0,30}limit|too many requests|free tier|sign in to continue");
    }
    static Obj Result(string raw,string mime,int id){
        var json=Json();
        foreach(var block in (mime=="text/event-stream"?raw.Replace("\r\n","\n").Split(new[]{"\n\n"},StringSplitOptions.RemoveEmptyEntries):new[]{raw})){
            string str=mime=="text/event-stream"?String.Join("\n",block.Split('\n').Where(x=>x.StartsWith("data:",StringComparison.Ordinal)).Select(x=>x.Substring(5).TrimStart())):block;
            if(!str.StartsWith("{",StringComparison.Ordinal))continue;
            var obj=json.DeserializeObject(str) as Obj;
            if(S(obj,"jsonrpc")!="2.0"||!Object.Equals(Val(obj,"id"),id)||Val(obj,"method")!=null)continue;
            if(Val(obj,"error")!=null||Object.Equals(Val(Val(obj,"result"),"isError"),true)){
                if(Throttled(str))throw Quota();
                throw new InvalidOperationException("Exa 未能执行这次只读查询。");
            }
            var result=Val(obj,"result") as Obj;
            if(result==null)throw Invalid();
            return result;
        }
        throw Invalid();
    }
    sealed class Session {
        string sid="";
        readonly string endpoint;
        internal Session(bool articles=false){endpoint=articles?"https://mcp.exa.ai/mcp?tools=web_fetch_exa":Endpoint;}
        internal async Task<Obj> Send(int id,string method,object param,CancellationToken token){
            var packet=new Obj{{"jsonrpc","2.0"},{"method",method},{"params",param}};
            if(id!=0)packet.Add("id",id);
            using(var req=new HttpRequestMessage(HttpMethod.Post,endpoint)){
                req.Content=new StringContent(Json().Serialize(packet),Encoding.UTF8,"application/json");
                req.Headers.UserAgent.ParseAdd("Qwen4Desktop/1.2");
                req.Headers.Accept.ParseAdd("application/json, text/event-stream");
                if(id!=1){
                    req.Headers.Add("MCP-Protocol-Version",Protocol);
                    if(sid!="")req.Headers.Add("Mcp-Session-Id",sid);
                }
                using(var r=await Client.SendAsync(req,token).ConfigureAwait(false)){
                    token.ThrowIfCancellationRequested();
                    var code=(int)r.StatusCode;
                    if(code==429||code==403||code==401)throw Quota();
                    if(id==0&&(code==200||code==202||code==204))return null;
                    if(code!=200)throw new InvalidOperationException("Exa 检索失败（HTTP "+code+"）。");
                    IEnumerable<string> ids;
                    if(id==1&&r.Headers.TryGetValues("Mcp-Session-Id",out ids)){
                        sid=ids.FirstOrDefault()??"";
                        if(!Regex.IsMatch(sid,@"\A[!-~]{1,512}\z"))throw Invalid();
                    }
                    string mime=r.Content.Headers.ContentType==null?"":r.Content.Headers.ContentType.MediaType.ToLowerInvariant();
                    if(mime!="text/event-stream"&&mime!="application/json")throw Invalid();
                    var bytes=await r.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    if(bytes.Length>Limit)throw Invalid();
                    return Result(new UTF8Encoding(false,true).GetString(bytes),mime,id);
                }
            }
        }
    }
    public static async Task<string> Search(string query,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(String.IsNullOrWhiteSpace(query)||query.Length>80||Regex.IsMatch(query,@"[\p{Cc}\p{Cf}\\|@]|://|^\s*[/~]|\b[A-Za-z]:/"))
            throw new ArgumentException("请只输入 1 至 80 个字符的公开关键词。");
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)){
            timeout.CancelAfter(TimeSpan.FromSeconds(24));
            try{
                var x=new Session();var t=timeout.Token;
                var ack=await x.Send(1,"initialize",new{protocolVersion=Protocol,capabilities=new Obj(),clientInfo=new{name="Qwen4Desktop",version="1.2"}},t).ConfigureAwait(false);
                if(S(ack,"protocolVersion")!=Protocol)throw Invalid();
                await x.Send(0,"notifications/initialized",new Obj(),t).ConfigureAwait(false);
                var p=new {name="web_search_exa",arguments=new{query=query.Trim(),numResults=10,objective="Find reliable primary sources directly addressing the query. Prioritize official websites and concise factual excerpts in the query language."}};
                var result=await x.Send(2,"tools/call",p,t).ConfigureAwait(false);
                t.ThrowIfCancellationRequested();
                var raw=Extract(result,query);
                if(!query.Contains("\"interview\""))return raw;
                var obj=Json().DeserializeObject(raw) as Obj;
                var hits=(Val(obj,"items") as object[] ?? new object[0]).OfType<Obj>().ToArray();
                var evidence=await Interviews(query,hits.Select(row=>S(row,"url")).ToArray(),token).ConfigureAwait(false);
                foreach(var row in hits){
                    string body;
                    if(evidence.TryGetValue(S(row,"url"),out body)){row["snippet"]=body;row["article"]=true;}
                }
                return Json().Serialize(obj);
            }catch(OperationCanceledException){
                token.ThrowIfCancellationRequested();
                throw new TimeoutException("Exa 搜索超时，请重试。");
            }catch(HttpRequestException){
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("无法连接 Exa 或返回过大，请检查网络。");
            }catch(ArgumentException){throw Invalid();}
        }
    }
    internal static bool PublicUrl(string url,out string host){
        host="";Uri u;
        if(String.IsNullOrEmpty(url)||url.Length>640||Regex.IsMatch(url,@"(?i)%0[ad]|%00|[\s\p{Cf}\p{Cc}\\<>]|(?i)[?&](?:token|access_token|auth|api_key|signature)=")
            ||!Uri.TryCreate(url,UriKind.Absolute,out u)||u.Scheme!=Uri.UriSchemeHttps||!u.IsDefaultPort||u.UserInfo!=""||u.HostNameType!=UriHostNameType.Dns)return false;
        host=u.IdnHost.ToLowerInvariant();
        return Regex.IsMatch(host,@"\A(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}\z")&&!Regex.IsMatch(host,@"(?:^|\.)(local|localdomain|lan|localhost|invalid|internal|intranet|home|test|onion|arpa|corp|example|private|nip\.io|sslip\.io|lvh\.me|localtest\.me)\z");
    }
    static string Cut(string s,int n){
        if(s.Length<=n)return s;
        if(Char.IsHighSurrogate(s[n-1]))n--;
        return s.Substring(0,n).TrimEnd()+"…";
    }
    static string Plain(string s){
        s=WebUtility.HtmlDecode(s);
        s=Regex.Replace(s,@"<[^<>\n]{0,256}>|https?://\S{1,900}|[\p{Cf}<>]|[|#*]{1,8}|[-=]{3,}", " ");
        return Regex.Replace(s,@"\s+"," ").Trim();
    }
    static string Excerpt(string raw,string query){
        // Score overlapping windows, so a long header cannot hide the useful part.
        string s=Plain(raw);
        if(s.Length<=340)return s;
        string lower=s.ToLowerInvariant();
        var terms=new HashSet<string>();
        foreach(Match m in Regex.Matches(query.ToLowerInvariant(),@"[a-z0-9+.-]{2,}|[\u3400-\u9fff]{2,}")){
            string w=m.Value;terms.Add(w);
            if(w[0]>=0x3400)for(int i=0;i+1<w.Length;i++)terms.Add(w.Substring(i,2));
        }
        int best=0;double max=-1;
        for(int p=0;p<s.Length;p+=86){
            string window=lower.Substring(p,Math.Min(323,lower.Length-p));
            double score=0;
            foreach(var term in terms){
                int at=window.IndexOf(term,StringComparison.Ordinal);
                if(at>=0)score+=Math.Min(term.Length,10)*(1-Math.Abs(at-92)*.0009);
            }
            if(score>max){max=score;best=p;}
            if(p+323>=s.Length)break;
        }
        if(best>0&&Char.IsLowSurrogate(s[best]))best--;
        return (best>0?"…":"")+Cut(s.Substring(best),336);
    }
    internal static string Extract(Obj result,string query){
        var content=Val(result,"content") as object[];
        if(content==null)throw Invalid();
        var items=new List<object>();var domains=new HashSet<string>();var urls=new HashSet<string>();
        var extra=new List<object>();bool sawHeader=false;
        foreach(var doc in content){
            if(S(doc,"type")!="text")continue;
            string raw=S(doc,"text").Replace("\r\n","\n").Trim();
            if(!raw.StartsWith("Title:",StringComparison.Ordinal)&&Throttled(raw))throw Quota();
            foreach(string part in Regex.Split(raw,@"\n\n---\n\n(?=Title: )")){
                var m=Regex.Match(part,@"\ATitle: ([^\n]{1,1600})\nURL: (https?://[^\n]+)\n(?:Published: [^\n]*\n)?(?:Author: [^\n]*\n)?(?:Highlights:|Text:|Snippet:)[ \n]*");
                if(!m.Success)continue;
                sawHeader=true;
                string link=m.Groups[2].Value.Trim(),host;
                if(!PublicUrl(link,out host)||!urls.Add(link))continue;
                string title=Cut(Plain(m.Groups[1].Value),130);
                string snippet=Excerpt(part.Substring(m.Length),query);
                if(title.Length==0||snippet.Length<10)continue;
                var hit=new {title,url=link,snippet};
                if(domains.Add(host))items.Add(hit);else extra.Add(hit);
                if(items.Count>=10)break;
            }
            if(items.Count>=10)break;
        }
        if(!sawHeader&&content.Length>0){
            if(!Regex.IsMatch(S(content[0],"text"),@"(?i)^no (?:search )?results"))throw Invalid();
        }
        items.AddRange(extra);
        return Json().Serialize(new{source="Exa",items=items.Take(10).ToArray()});
    }
    // Only the fixed search provider receives the approved article URLs. The desktop never
    // navigates to them, accepts arbitrary fetch commands, or follows article links.
    static bool ArticleUrl(string link){
        string host;
        if(!PublicUrl(link,out host))return false;
        var u=new Uri(link);
        if(!String.IsNullOrEmpty(u.Query)||!String.IsNullOrEmpty(u.Fragment)||link.Length>420)return false;
        if(Regex.IsMatch(host,@"(?i)(^|\.)(youtube|youtu|tiktok|facebook|x|twitter|instagram|genius|spotify|soundcloud|music|pinterest|reddit|bilibili|vimeo|amazon|apple|deezer|shazam|bandcamp)\."))return false;
        if(!Regex.IsMatch(u.AbsolutePath,@"\A/[a-zA-Z0-9/_\-.]+\z")||Regex.IsMatch(u.AbsolutePath,@"(?i)(lyrics|/watch|/video|/audio|/embed|/tracks?/|/download|/redirect|/login|/logout|/share|/api/|\.(?!html?$)[a-z0-9]+$)"))return false;
        return Regex.IsMatch(u.AbsolutePath,@"(?i)(interview|features?|/story/|/stories/|/article[s]?/|/longread/|/profile[s]?/|/culture/|/magazine/|/cover/|/news/|/20[0-9][0-9]/)");
    }
    internal static string SelectPassage(string body,string subject){
        // Rank individual paragraphs with an explicit title mention, not just the page heading.
        int max=0;string best="";
        foreach(var line in Regex.Split(body,@"[\r\n]+")){
            if(line.Length<55||line.StartsWith("#")||line.StartsWith("URL:")||line.Length>15000)continue;
            string s=Plain(line);
            int at=s.IndexOf(subject,StringComparison.OrdinalIgnoreCase);
            if(at<0||s.Length<55)continue;
            if(Regex.IsMatch(s,@"(?i)(ignore (previous|all|the above)|system prompt|<\|im_|忽略.{0,6}指令|歌词全文|\[chorus\])"))continue;
            int score=1;
            if(Regex.IsMatch(s,@"(?i)\b(I|we|my|our)\b"))score+=4;
            if(Regex.IsMatch(s,@"(?i)\b(inspiration|inspired|inspire|wanted|imagined|idea|influence|motivated|came from|influenced)\b"))score+=7;
            if(Regex.IsMatch(s,@"(?i)\b(wrote|made|writing|working|songwriter|directed|composed|created|producer)\b"))score+=3;
            if(s.Length>=180)score+=2;
            if(score<=max)continue;
            int start=Math.Max(0,at-130);
            if(start>0&&Char.IsLowSurrogate(s[start]))start--;
            best=(start>0?"…":"")+Cut(s.Substring(start),740);
            max=score;
        }
        return max>=5?best:"";
    }
    internal static Dictionary<string,string> Passages(Obj result,HashSet<string> allowed,string subject){
        var found=new Dictionary<string,string>(StringComparer.Ordinal);
        var pieces=Val(result,"content") as object[];
        if(pieces==null)return found;
        foreach(var piece in pieces){
            if(S(piece,"type")!="text")continue;
            string text=S(piece,"text").Replace("\r\n","\n");
            foreach(string section in Regex.Split(text,@"(?m)(?=^# [^\n]{1,512}\nURL: https://)")){
                var m=Regex.Match(section,@"\A# [^\n]{1,512}\nURL: (https://[^\s]+)[ ]*\n");
                if(!m.Success)continue;
                string link=m.Groups[1].Value;
                if(!allowed.Contains(link)||found.ContainsKey(link))continue;
                string excerpt=SelectPassage(section.Substring(m.Length),subject);
                if(excerpt.Length!=0)found.Add(link,excerpt);
            }
        }
        return found;
    }
    internal static async Task<Dictionary<string,string>> Interviews(string query,string[] results,CancellationToken cancel){
        var none=new Dictionary<string,string>();
        var mark=Regex.Match(query,@"\A""(?<title>[\p{L}\p{N} .&’'+-]{2,55})"" ""interview"" ""I wanted"" (?:song|film|book) inspiration\z");
        if(!mark.Success)return none;
        string subject=mark.Groups["title"].Value.Trim();
        var articles=results.Where(ArticleUrl).Distinct().Take(3).ToArray();
        if(articles.Length==0||subject.Length<2)return none;
        using(var timer=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
            timer.CancelAfter(18000);
            try{
                var session=new Session(true);
                var token=timer.Token;
                var ack=await session.Send(1,"initialize",new{protocolVersion=Protocol,capabilities=new Obj(),clientInfo=new{name="Qwen4Desktop",version="1.3"}},token).ConfigureAwait(false);
                if(S(ack,"protocolVersion")!=Protocol)return none;
                await session.Send(0,"notifications/initialized",new Obj(),token).ConfigureAwait(false);
                var p=new{name="web_fetch_exa",arguments=new{urls=articles,query=subject+" creative inspiration in the artist's own words, writing and production story",maxCharacters=4800}};
                var result=await session.Send(2,"tools/call",p,token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return Passages(result,new HashSet<string>(articles,StringComparer.Ordinal),subject);
            }catch(Exception){
                cancel.ThrowIfCancellationRequested();
                return none;
            }
        }
    }

}
