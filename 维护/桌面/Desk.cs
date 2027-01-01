using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Collections.Generic;
using System.Linq;

static class Program {
    public static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    public static readonly string Dll = Path.Combine(Root,@"应用\桌面");
    public static readonly string Core = Path.Combine(Root,@"应用\Qwen4-Core.exe");
    public static int Port = 18087, DebugPort;
    public static bool Mock, Fixtures;
    public static string Data = Path.Combine(Root,"用户数据");
    public static string Origin { get { return "http://127.0.0.1:" + Port; } }
    static Process owned, serving;
    static string coreArguments="--no-browser";
    static int ReadPort(string name) {
        int v;
        return int.TryParse(Environment.GetEnvironmentVariable(name),out v) && v>1023 && v<65536 && v!=18087 ? v : 0;
    }
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h,int cmd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    static void ActivateOther() {
        var self=Process.GetCurrentProcess();
        for(int i=0;i<30;i++) {
            foreach(var proc in Process.GetProcessesByName(self.ProcessName)) using(proc) try {
                if(proc.Id==self.Id || proc.MainWindowHandle==IntPtr.Zero || !string.Equals(proc.MainModule.FileName,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase)) continue;
                var h=proc.MainWindowHandle;
                if(IsIconic(h))ShowWindowAsync(h,9);
                SetForegroundWindow(h);
                return;
            } catch {}
            Thread.Sleep(100);
        }
    }
    [STAThread]
    static int Main(string[] args) {
        AppDomain.CurrentDomain.AssemblyResolve += (s,e)=>{
            var name=new AssemblyName(e.Name).Name;
            if(name!="Microsoft.Web.WebView2.WinForms" && name!="Microsoft.Web.WebView2.Core") return null;
            return Assembly.LoadFrom(Path.Combine(Dll,name+".dll"));
        };
        bool headless=args.Contains("--no-browser");
        foreach(string flag in new[]{"--baseline","--wide","--no-checkpoint","--checkpoint","--serial-load"})
            if(args.Contains(flag))coreArguments+=" "+flag;
        try {
            DebugPort=headless?0:ReadPort("QWEN4_QA_CDP");
            if(DebugPort>0) {
                Data=Path.Combine(Root,@"work\desktop\qa-"+DebugPort);
                int api=ReadPort("QWEN4_QA_API");
                if(api>0){Mock=true;Port=api;}
                Fixtures=Environment.GetEnvironmentVariable("QWEN4_QA_FILES")=="1";
            }
            if(headless) {
                if(!StartCore()) return 0;
                owned.WaitForExit();return owned.ExitCode;
            }
            bool first;
            using(var single=new Mutex(true,@"Local\Qwen4_Desk_GUI_"+Port,out first)) {
                if(!first){ActivateOther();return 0;}
                SetProcessDPIAware(); Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                Directory.CreateDirectory(Data);
                Application.Run(new Desk());
            }
            return Environment.ExitCode;
        } catch(Exception err) {
            if(!headless) Error(err);
            return 1;
        } finally {
            if(owned!=null) {
                try {
                    if(!owned.HasExited && Check()==owned.Id) Request("/shutdown",true);
                }catch{}
                try{ if(!owned.WaitForExit(15000))owned.Kill(); }catch{}
                owned.Dispose();
            }
        }
    }
    public static void Error(Exception e) {
        Environment.ExitCode=1;
        if(DebugPort>0) File.WriteAllText(Path.Combine(Data,"error.txt"),e.ToString());
        else MessageBox.Show(e.Message,"Qwen4 · 2060",MessageBoxButtons.OK,MessageBoxIcon.Error);
    }
    static string Request(string path,bool post) {
        var r=(HttpWebRequest)WebRequest.Create(Origin+path);
        r.Proxy=null;r.AllowAutoRedirect=false;r.Timeout=1700;r.ReadWriteTimeout=1700;r.KeepAlive=false;
        if(post) {
            r.Method="POST";r.ContentType="application/json";r.ContentLength=2;
            using(var stream=r.GetRequestStream())stream.Write(Encoding.ASCII.GetBytes("{}"),0,2);
        }
        using(var reply=r.GetResponse())using(var reader=new StreamReader(reply.GetResponseStream(),Encoding.UTF8)) {
            if(reply.ContentLength<0||reply.ContentLength>102400)throw new InvalidDataException();
            return reader.ReadToEnd();
        }
    }
    static int Check(){
        try{
            // On Windows a closed loopback connect can outlive the HTTP timeout.
            // Inspect listeners before probing. Still require the expected service PID on a live port.
            var endpoints=System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
            if(!endpoints.Any(ep=>ep.Port==Port && (ep.Address.Equals(IPAddress.Loopback) || ep.Address.Equals(IPAddress.Any) || ep.Address.Equals(IPAddress.IPv6Any))))return 0;
            var d=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(Request("/health",false));
            if((string)d["build"]=="Desk") {
                var pid=(int)d["pid"];
                if(Mock)return pid;
                using(var p=Process.GetProcessById(pid))
                    if(string.Equals(p.MainModule.FileName,Core,StringComparison.OrdinalIgnoreCase))return pid;
            }
        }catch(WebException ex){if(ex.Status==WebExceptionStatus.ConnectFailure)return 0;}
        catch{}
        return -1;
    }
    public static bool StartCore(){
        using(var mutex=new Mutex(false,@"Local\Qwen4_Desk_Start_"+Port)) {
            try {if(!mutex.WaitOne(60000))throw new TimeoutException("等待本机服务超时。");}
            catch(AbandonedMutexException){}
            try {
                int pid=Check();
                if(pid<0)throw new InvalidOperationException("端口 "+Port+" 已被占用，请先关闭旧服务。");
                if(pid>0){serving=Process.GetProcessById(pid);return false;}
                if(Mock)throw new IOException("模拟服务未启动");
                if(!File.Exists(Core))throw new FileNotFoundException("找不到 应用\\Qwen4-Core.exe，请检查程序目录。");
                owned=Process.Start(new ProcessStartInfo(Core,coreArguments){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(Core)});
                var clock=Stopwatch.StartNew();
                while(clock.ElapsedMilliseconds<60000 && !owned.HasExited){
                    Thread.Sleep(180);
                    pid=Check();
                    if(pid==owned.Id){serving=owned;return true;}
                    if(pid!=0)break;
                }
                throw new InvalidOperationException("本机核心服务启动失败，请检查端口、应用文件和服务日志。");
            }finally{mutex.ReleaseMutex();}
        }
    }
    public static bool Active { get {return serving!=null && !serving.HasExited;} }
}

sealed partial class Desk: Form {
    readonly WebView2 web=new WebView2();
    readonly Label loading =new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Text="正在连接本机服务…",Font=new Font("Microsoft YaHei UI",12f)};
    readonly UTF8Encoding utf8=new UTF8Encoding(false,true);
    readonly string state=Path.Combine(Program.Data,"会话.json"), folder=Path.Combine(Program.Data,"输出目录.txt");
    readonly string page=Program.Origin+"/desktop";
    string output;
    bool ready,closing,allowClose,checkingExit;
    Task startup;
    CancellationTokenSource installing,searching;
    bool cuda;
    static string ReadResource(string id){
        using(var f=Assembly.GetExecutingAssembly().GetManifestResourceStream(id))
        using(var r=new StreamReader(f,Encoding.UTF8)) return r.ReadToEnd();
    }
    static string Mesh(){
        using(var f=Assembly.GetExecutingAssembly().GetManifestResourceStream("card.bin"))
        using(var dst=new MemoryStream()){
            f.CopyTo(dst);return Convert.ToBase64String(dst.ToArray());
        }
    }
    string Models(){
        return Program.Mock ? "{\"IQ2\":true,\"Q4\":true}" : ModelSetup.Status(Program.Root);
    }
    bool Has(string model){return Models().Contains("\""+model+"\":true");}
    string Inventory(){return Models().TrimEnd('}')+",\"cuda\":"+(cuda?"true":"false")+"}";}
    void Report(string text){
        if(closing||IsDisposed||!IsHandleCreated)return;
        try{BeginInvoke(new Action(()=>{if(!closing&&ready&&!web.IsDisposed)web.CoreWebView2.PostWebMessageAsString("progress\n"+text);}));}
        catch(InvalidOperationException){}
    }
    async Task<string> Install(string request){
        if(Program.Mock || installing!=null)throw new InvalidOperationException("已有安装任务。");
        string[] part=request.Split('|');
        if(part.Length!=3 || (part[0]!="IQ2" && part[0]!="Q4") || !new[]{"publisher","mirror","folder"}.Contains(part[1]))throw new ArgumentException("安装参数无效。");
        if(!cuda && part[2]!="yes")throw new InvalidOperationException("请先查阅并同意 NVIDIA CUDA 许可协议。");
        string folderPath=null;
        if(part[1]=="folder"&&!Has(part[0])){
            using(var dialog=new FolderBrowserDialog{Description="选择包含同一模型两片 GGUF 的文件夹",ShowNewFolderButton=false}){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return "已取消选择。";
                folderPath=CheckedDirectory(dialog.SelectedPath);
            }
        }
        installing=new CancellationTokenSource();
        var token=installing.Token;
        try{
            if(!cuda){
                Report("正在准备 NVIDIA 运行库…");
                string error=await CudaSetup.Install(Program.Root,Report,token);
                if(!String.IsNullOrEmpty(error))throw new IOException(error);
                cuda=true;
            }
            string result=part[0]+" 已就绪";
            if(!Has(part[0])){
                result=await ModelSetup.Install(Program.Root,part[0],part[1],folderPath,Report,token);
            }
            token.ThrowIfCancellationRequested();
            if(!closing&&!Program.Active){
                Report("正在启动本机服务…");
                startup=Task.Run(()=>Program.StartCore());await startup;
            }
            return result;
        }catch(OperationCanceledException){return "已停止安装，可稍后重试。";}
        finally{installing.Dispose();installing=null;}
    }
    public Desk() {
        Text="Qwen4 · 2060"; StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.FromArgb(255,255,255);ForeColor=Color.FromArgb(68,65,83);
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        MinimumSize=new Size(370,450); Size=new Size(Math.Min(1190,Screen.PrimaryScreen.WorkingArea.Width),Math.Min(840,Screen.PrimaryScreen.WorkingArea.Height));
        if(Program.DebugPort>0 && Environment.GetEnvironmentVariable("QWEN4_QA_BACKGROUND")=="1"){
            StartPosition=FormStartPosition.Manual;Location=new Point(-8000,-8000);
        }
        Controls.Add(loading);
        Shown+=Open;FormClosing+=ClosingDesk;
    }
    async void Open(object sender,EventArgs e) {
        try{
            startup=Task.Run(()=>{
                cuda=Program.Mock||CudaSetup.Ready(Program.Root);
                if(cuda&&(Has("IQ2")||Has("Q4")))Program.StartCore();
            });
            await startup;if(closing)return;
            output=File.Exists(folder)?File.ReadAllText(folder,utf8):"";
            CoreWebView2Environment.SetLoaderDllFolderPath(Program.Dll);
            string flags=Program.DebugPort>0?"--remote-debugging-port="+Program.DebugPort+" --disable-gpu --remote-debugging-address=127.0.0.1":"--disable-gpu";
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.Data,"WebView2"),new CoreWebView2EnvironmentOptions(flags));
            if(closing)return;
            web.Dock=DockStyle.Fill;web.DefaultBackgroundColor=BackColor;web.AllowExternalDrop=false;
            Controls.Add(web);await web.EnsureCoreWebView2Async(env);
            if(closing)return;
            var c=web.CoreWebView2;
            c.Settings.AreDevToolsEnabled=Program.DebugPort>0;
            c.Settings.AreDefaultContextMenusEnabled=false;
            c.Settings.AreBrowserAcceleratorKeysEnabled=false;
            c.Settings.AreHostObjectsAllowed=false;
            c.Settings.IsStatusBarEnabled=false;
            c.Settings.IsPasswordAutosaveEnabled=false;
            c.Settings.IsGeneralAutofillEnabled=false;
            c.Settings.IsBuiltInErrorPageEnabled=false;
            c.Settings.IsSwipeNavigationEnabled=false;
            c.NewWindowRequested+=(s,a)=>a.Handled=true;
            c.DownloadStarting+=(s,a)=>a.Cancel=true;
            c.PermissionRequested+=(s,a)=>a.State=CoreWebView2PermissionState.Deny;
            c.NavigationStarting+=(s,a)=>{if(a.Uri!=page || ready)a.Cancel=true;};
            c.FrameNavigationStarting+=(s,a)=>a.Cancel=true;
            c.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            c.WebResourceRequested+=Resource;
            c.WebMessageReceived+=Message;
            c.NavigationCompleted+=(s,a)=>{
                if(ready || closing)return;
                if(!a.IsSuccess){Program.Error(new Exception("桌面界面未能加载。"));Close();return;}
                ready=true;web.BringToFront();web.Focus();loading.Visible=false;
            };
            c.ProcessFailed+=(s,a)=>{
                if(!closing && (a.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited || a.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited)){
                    ready=false;
                    BeginInvoke(new Action(()=>{Program.Error(new Exception("界面进程已意外退出，请重新启动客户端。"));Close();}));
                }
            };
            c.Navigate(page);
        }catch(Exception ex){if(!closing){Program.Error(ex);Close();}}
    }
    async void ClosingDesk(object sender,FormClosingEventArgs e){
        if(allowClose)return;
        e.Cancel=true;
        if(closing||docDialog||checkingExit)return;checkingExit=true;
        if(ready)try{
            string pending=await web.CoreWebView2.ExecuteScriptAsync("!!window.pendingDocument?.()");
            if(pending=="true" && MessageBox.Show(this,"项目文档尚有未保存内容或正在生成。放弃并退出？","Qwen4",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){closing=false;return;}
            string dirty=await web.CoreWebView2.ExecuteScriptAsync("!!window.editingContext?.()");
            if(dirty=="true" && MessageBox.Show(this,"个性化编辑尚未保存。放弃修改并退出？","Qwen4",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){closing=false;return;}
        }catch{}finally{checkingExit=false;}
        if(docDialog)return;closing=true;
        if(searching!=null)searching.Cancel();
        if(installing!=null){
            installing.Cancel();
            for(int i=0;i<120 && installing!=null;i++)await Task.Delay(50);
        }
        await Task.Yield();
        if(startup!=null)try{await startup;}catch{}
        bool saved=true;
        if(ready) try{
            var task=web.CoreWebView2.ExecuteScriptAsync("window.finalState()");
            if(await Task.WhenAny(task,Task.Delay(4000))!=task)throw new TimeoutException();
            var raw=await task;
            if(raw=="null" || raw=="false" || !raw.StartsWith("{"))throw new InvalidDataException();
            Atomic(state,raw);
        }catch{saved=false;}
        if(!saved && MessageBox.Show(this,"本次修改未能保存。仍然退出？","Qwen4",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){closing=false;return;}
        allowClose=true;Close();
    }
    string GetPage() {
        using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("desk.html"),utf8)) {
            string data;
            try{data=File.Exists(state)?File.ReadAllText(state,utf8):"null";}catch{data="invalid";}
            string html=reader.ReadToEnd();
            if(Program.DebugPort>0 && Environment.GetEnvironmentVariable("QWEN4_QA_SHOW_TOOLS")=="1")
                html=html.Replace("hidden data-debug-tool","data-debug-tool");
            return html.Replace("__THEME__",ReadResource("studio.css")).Replace("__CARD__",ReadResource("card.js")).Replace("__MESH__",Mesh()).Replace("__SETUP__",ReadResource("setup.js")).Replace("__CONTEXT__",ReadResource("context.js")).Replace("__RECALL__",ReadResource("recall.js")).Replace("__PERSONAL__",ReadResource("context.html")).Replace("__DOCHTML__",ReadResource("docs.html")).Replace("__DOCS__",ReadResource("docs.js")).Replace("__DOCSTYLE__",ReadResource("docs.css")).Replace("__STUDIO__",ReadResource("context.css")).Replace("__LOOK__",ReadResource("appearance.css")).Replace("__PALETTE__",ReadResource("appearance.js")).Replace("__ROUTE__",ReadResource("autoroute.js")).Replace("__WEBQUERY__",ReadResource("webquery.js")).Replace("__SEARCHPOLICY__",ReadResource("searchpolicy.js")).Replace("__COLORS__",ReadResource("appearance.html")).Replace("__STATE_DATA__",Convert.ToBase64String(utf8.GetBytes(data))).Replace("__PATH_DATA__",Convert.ToBase64String(utf8.GetBytes(output)));
        }
    }
    void Resource(object sender,CoreWebView2WebResourceRequestedEventArgs e){
        var r=e.Request;
        if(r.Uri==page && r.Method=="GET" && e.ResourceContext==CoreWebView2WebResourceContext.Document && !ready) {
            string headers="Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'none'; connect-src 'self'; img-src data:; script-src 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'\r\n";
            e.Response=web.CoreWebView2.Environment.CreateWebResourceResponse(new MemoryStream(utf8.GetBytes(GetPage())),200,"OK",headers);return;
        }
        if(Program.Active && ((r.Method=="GET" && r.Uri==Program.Origin+"/health") ||
          (r.Method=="POST" && new[]{"/stop","/shutdown","/v1/chat/completions"}.Any(path=>r.Uri==Program.Origin+path))))return;
        e.Response=web.CoreWebView2.Environment.CreateWebResourceResponse(null,403,"Forbidden","Cache-Control: no-store");
    }
    void Atomic(string path,string value) {
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                var bytes=utf8.GetBytes(value);
                stream.Write(bytes,0,bytes.Length);stream.Flush(true);
            }
            if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    static string CheckedDirectory(string path){
        if(string.IsNullOrEmpty(path)||!Path.IsPathRooted(path)||path.StartsWith(@"\")||path.Length<3 || path[1]!=':' || path[2]!='\\' || path.IndexOf(':',2)>=0)
            throw new IOException("请先选择本机输出文件夹。");
        var dir=new DirectoryInfo(path);
        var drive=new DriveInfo(dir.Root.Name);
        if(drive.DriveType!=DriveType.Fixed && drive.DriveType!=DriveType.Removable)throw new IOException("请选择本机磁盘上的文件夹。");
        for(var p=dir;p!=null;p=p.Parent)if(!p.Exists || (p.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("文件夹不可用，或路径含有链接。");
        return dir.FullName;
    }
    void Probe(string path){
        var probe=Path.Combine(CheckedDirectory(path),".qwen4-"+Guid.NewGuid().ToString("N")+".tmp");
        using(var file=new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.DeleteOnClose))file.WriteByte(0);
    }
    string Choose(){
        string chosen;
        if(Program.Fixtures) chosen=Path.Combine(Program.Data,"输出");
        else using(var d=new FolderBrowserDialog{Description="选择保存回答的本机文件夹",ShowNewFolderButton=true,SelectedPath=Directory.Exists(output)?output:Program.Data}) {
            if(d.ShowDialog(this)!=DialogResult.OK)return "";
            chosen=d.SelectedPath;
        }
        Probe(chosen);Atomic(folder,chosen);output=chosen;return chosen;
    }
    string LoadFile(bool backup) {
        string path;
        if(Program.Fixtures)path=Path.Combine(Program.Data,backup?"导入.json":"输入.txt");
        else using(var d=new OpenFileDialog{Title=backup?"导入对话和设置":"导入 UTF-8 文本到输入框",RestoreDirectory=true,CheckFileExists=true,Multiselect=false,Filter=backup?"对话备份 (*.json)|*.json":"纯文本|*.txt;*.md;*.csv;*.json;*.log;*.py;*.js|全部文件|*.*"}) {
            if(d.ShowDialog(this)!=DialogResult.OK)return "";
            path=d.FileName;
        }
        CheckedDirectory(Path.GetDirectoryName(path));
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("请选择普通文件。");
        using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
            int max=backup?64:4;
            if(s.Length>max*1024L*1024L)throw new IOException("文件超过 "+max+" MiB，请分批导入。");
            using(var reader=new StreamReader(s,utf8,false)){
                var text=reader.ReadToEnd();
                if(text.StartsWith("\uFEFF",StringComparison.Ordinal))text=text.Substring(1);
                if(text.Length==0 || text.Contains("\0"))throw new IOException("请选择非空的 UTF-8 文本。");
                return text;
            }
        }
    }
    string WriteNew(string text,bool backup){
        if(string.IsNullOrWhiteSpace(text))throw new InvalidDataException("没有可保存的内容。");
        string name=(backup?"Qwen4-备份-":"Qwen4-回答-")+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+(backup?".json":".md");
        string target;
        if(backup && !Program.Fixtures)using(var dialog=new SaveFileDialog{FileName=name,Filter="会话备份 (*.json)|*.json",AddExtension=true,RestoreDirectory=true,OverwritePrompt=true}) {
            if(dialog.ShowDialog(this)!=DialogResult.OK)return "";
            target=dialog.FileName;
            if(!Path.GetExtension(target).Equals(".json",StringComparison.OrdinalIgnoreCase))throw new IOException("请另存为新的 JSON 文件。");
        }else target=Path.Combine(backup?Program.Data:CheckedDirectory(output),name);
        var dest=CheckedDirectory(Path.GetDirectoryName(target));
        if(Path.GetFileName(target).Contains(":") || File.Exists(target))throw new IOException("文件已存在或文件名无效，请使用新文件名。");
        var tmp=Path.Combine(dest,".qwen4-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                var bytes=utf8.GetBytes(text);stream.Write(bytes,0,bytes.Length);stream.Flush(true);
            }
            File.Move(tmp,target);return Path.GetFileName(target);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e) {
        if(e.Source!=page || web.CoreWebView2.Source!=page || closing)return;
        string msg;
        try{msg=e.TryGetWebMessageAsString();}catch{return;}
        var pieces=msg.Split(new[]{'\n'},3);
        int id;
        if(pieces.Length!=3 || !int.TryParse(pieces[0],out id))return;
        string op=pieces[1],value=pieces[2];
        BeginInvoke(new Action(async ()=>{
            if(allowClose || closing || web.IsDisposed)return;
            string result="",error="";
            try{
                switch(op){
                    case "document":result=DocCommand(value);break;
                    case "context":result=ContextStore.Call(Program.Data,value);break;
                    case "lookup":
                        if(!new[]{"learn|","paper|","alex|","hn|","stack|","tiago|","exa|"}.Any(prefix=>value.StartsWith(prefix,StringComparison.Ordinal)))throw new ArgumentException("检索来源无效。");
                        if(searching!=null)throw new InvalidOperationException("请等上次检索结束。");
                        searching=new CancellationTokenSource();
                        try{result=await Lookup.Search(value,searching.Token);}
                        catch(OperationCanceledException){error="检索已取消。";}
                        finally{searching.Dispose();searching=null;}
                        break;
                    case "cancelLookup":if(searching!=null)searching.Cancel();break;
                    case "inventory":result=Inventory();break;
                    case "license":result=ReadResource("cuda.txt");break;
                    case "install":result=await Install(value);break;
                    case "cancelInstall":if(installing!=null)installing.Cancel();break;
                    case "save":if(!closing){Atomic(state,value);if(docs!=null)docs.scopeKnown=false;}break;
                    case "choose":result=Choose();break;
                    case "input":result=LoadFile(false);break;
                    case "import":result=LoadFile(true);break;
                    case "export":result=WriteNew(value,true);break;
                    case "write":result=WriteNew(value,false);break;
                    default:throw new InvalidOperationException();
                }
            }catch(DecoderFallbackException){error="文件不是有效的 UTF-8 文本。";}
            catch(Exception err){error=err.Message;}
            if(!closing&&!web.IsDisposed)web.CoreWebView2.PostWebMessageAsString(id+"\n"+(error==""?"ok\n"+result:"error\n"+error));
        }));
    }
}
