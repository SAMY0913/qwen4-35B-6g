using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using Obj=System.Collections.Generic.Dictionary<string,object>;

// Only the desktop host owns a document session. There is no document HTTP API.
sealed partial class Desk {
    sealed class DocSession {
        internal string token=Guid.NewGuid().ToString("N"), space, name, chat;
        internal string id, stamp, ticket, proposed;
        internal int version;
        internal bool scopeKnown;
        internal long stateLength,stateTicks;
        internal void Invalidate(){ ticket=proposed=null; }
        internal void Select(string key,int ver,string hash){Invalidate();id=key;version=ver;stamp=hash;}
    }
    DocSession docs;
    bool docDialog;
    static JavaScriptSerializer DocumentJson(){return new JavaScriptSerializer {MaxJsonLength=64*1024*1024,RecursionLimit=32};}
    static InvalidOperationException Denied(){return new InvalidOperationException("文档或当前项目已改变，请重新打开项目文档。");}
    static string Str(Obj obj,string key){
        object value;
        if(obj==null||!obj.TryGetValue(key,out value)||!(value is string))throw Denied();
        return (string)value;
    }
    static int Revision(Obj obj){
        object version;
        if(!obj.TryGetValue("version",out version)||!(version is int))throw Denied();
        return (int)version;
    }
    static string PlainName(string value){
        if(String.IsNullOrWhiteSpace(value)||value.Length>80||value.Any(c=>Char.IsControl(c)||Char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))
            throw new ArgumentException("标题必须是 1 至 80 个可见字符。");
        return value;
    }
    // Compare the active chat against the host's persisted selection, not an arbitrary
    // caller-supplied folder or a previously valid identifier from another project.
    void CheckScope(DocSession d){
        var info=new FileInfo(state);
        if(!info.Exists)throw Denied();
        long ticks=info.LastWriteTimeUtc.Ticks, size=info.Length;
        if(d.scopeKnown&&d.stateLength==size&&d.stateTicks==ticks)return;
        var j=DocumentJson();j.MaxJsonLength=Int32.MaxValue;
        var profile=j.DeserializeObject(File.ReadAllText(state,utf8)) as Obj;
        if(Str(profile,"selected")!=d.chat)throw Denied();
        var chats=profile["chats"] as object[];
        var spaces=profile["spaces"] as object[];
        if(chats==null||spaces==null)throw Denied();
        var chat=chats.OfType<Obj>().SingleOrDefault(c=>Str(c,"id")==d.chat);
        var space=spaces.OfType<Obj>().SingleOrDefault(c=>Str(c,"id")==d.space);
        if(Str(chat,"space")!=d.space||Str(space,"name")!=d.name)throw Denied();
        d.stateTicks=ticks;d.stateLength=size;d.scopeKnown=true;
    }
    string DocCommand(string packet){
        if(docDialog||String.IsNullOrEmpty(packet)||packet.Length>1024*1024)throw Denied();
        var json=DocumentJson();
        var req=json.DeserializeObject(packet) as Obj;
        string op=Str(req,"op");
        if(op=="begin"){
            docs=null;
            var fresh=new DocSession{space=Str(req,"project"),chat=Str(req,"chat"),name=PlainName(Str(req,"name"))};
            Guid id;
            if(!Guid.TryParseExact(fresh.space,"D",out id)||id.ToString("D")!=fresh.space)throw Denied();
            CheckScope(fresh);
            docs=fresh;
            return fresh.token;
        }
        var d=docs;
        if(d==null||Str(req,"session")!=d.token)throw Denied();
        if(op=="end"){docs=null;return "";}
        if(op=="dismiss"){d.Invalidate();return "";}
        CheckScope(d);
        Func<object,string> call=x=>DocumentVault.Call(Program.Data,d.space,json.Serialize(x));
        if(op=="list")return call(new{op="list"});
        if(op=="import"){
            docDialog=true;
            try{return ImportCopy(d);}finally{docDialog=false;}
        }
        if(op=="blank"){d.Select("",0,"");return "";}
        if(op=="read"){
            d.Invalidate();
            string result=call(new{op="read",id=Str(req,"id")});
            var doc=(Obj)json.DeserializeObject(result);
            d.Select(Str(doc,"id"),Revision(doc),Str(doc,"stamp"));
            return result;
        }
        if(d.id==null||Str(req,"id")!=d.id||Str(req,"stamp")!=d.stamp||Revision(req)!=d.version)throw Denied();
        if(op=="review"){
            d.Invalidate();
            string title=PlainName(Str(req,"title")),text=Str(req,"text");
            if(String.IsNullOrWhiteSpace(text)||text.IndexOf('\0')>=0||utf8.GetByteCount(text)>131072)
                throw new ArgumentException("正文不能为空或超过 128 KiB。");
            d.proposed=json.Serialize(new{op="save",id=d.id,version=d.version,stamp=d.stamp,title,text});
            d.ticket=Guid.NewGuid().ToString("N");
            return d.ticket;
        }
        if(op=="commit"){
            var proposal=d.proposed;var ticket=d.ticket;d.Invalidate();
            if(proposal==null||ticket==null||Str(req,"ticket")!=ticket)throw Denied();
            var offer=(Obj)json.DeserializeObject(proposal);
            var title=Str(offer,"title");
            string note=String.Format("项目：{0}\n文档：{1}\n\n{2}（正文 {3} 字符）。仅保留最近 5 个旧版本。\n不会修改导入的原件。",d.name,title,d.version==0?"确认新建文档":"确认保存为版本 "+(d.version+1),Str(offer,"text").Length);
            docDialog=true;
            try{
                if(MessageBox.Show(this,note,"确认保存项目文档",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return "";
            }finally{docDialog=false;}
            if(d!=docs||closing)throw Denied();
            CheckScope(d);
            string result=DocumentVault.Call(Program.Data,d.space,proposal);
            var doc=(Obj)json.DeserializeObject(result);
            d.Select(Str(doc,"id"),Revision(doc),Str(doc,"stamp"));
            return result;
        }
        if(op=="export"&&d.id!=""){
            d.Invalidate();
            string kind=Str(req,"kind");
            if(kind!="md"&&kind!="docx")throw Denied();
            docDialog=true;
            try{
                string target;
                if(Program.Fixtures){
                    string dir=Path.Combine(Program.Data,"文档导出");
                    Directory.CreateDirectory(dir);
                    target=Path.Combine(dir,"样本."+kind);
                }else using(var chooser=new SaveFileDialog{
                    FileName="Qwen4-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"."+kind,
                    DefaultExt=kind,Filter=kind=="md"?"Markdown 文档 (*.md)|*.md":"Word 文档 (*.docx)|*.docx",
                    AddExtension=true,OverwritePrompt=false,RestoreDirectory=true,CheckPathExists=true,
                    Title="导出新文件（不覆盖已有文件）"}){
                    if(chooser.ShowDialog(this)!=DialogResult.OK)return "";
                    target=chooser.FileName;
                }
                if(d!=docs||closing)throw Denied();
                CheckScope(d);
                var doc=(Obj)json.DeserializeObject(call(new{op="read",id=d.id}));
                if(Str(doc,"stamp")!=d.stamp||Revision(doc)!=d.version)throw Denied();
                return ExportNew(target,kind,DocumentExport.Build(kind,Str(doc,"title"),Str(doc,"text")));
            }finally{docDialog=false;}
        }
        throw Denied();
    }
    string ImportCopy(DocSession d){
        string path;
        if(Program.Fixtures){
            path=Path.Combine(Program.Data,"导入样本.docx");
            if(!File.Exists(path))path=Path.Combine(Program.Data,"输入.txt");
        }else using(var picker=new OpenFileDialog{Title="导入为新草稿 · 仅提取文字，不修改原件",RestoreDirectory=true,
            CheckFileExists=true,Multiselect=false,Filter="项目文档 (*.docx;*.md;*.txt)|*.docx;*.md;*.txt|WPS 文字与 Word 文档 (*.docx)|*.docx|UTF-8 文本 (*.md;*.txt)|*.md;*.txt"}){
            if(picker.ShowDialog(this)!=DialogResult.OK)return "";
            path=picker.FileName;
        }
        if(closing||d!=docs)throw Denied();
        CheckScope(d);
        string kind=Path.GetExtension(path).ToLowerInvariant();
        if(kind!=".docx"&&kind!=".md"&&kind!=".txt")throw new IOException("仅支持 DOCX、Markdown 或纯文本。");
        string parent=CheckedDirectory(Path.GetDirectoryName(path));
        if(Path.GetFileName(path).Contains(":"))throw new IOException("请选择普通文档。");
        string text;
        using(var guard=new ContextStore.PinnedDirectories()){
            if(!guard.Enter(parent,false))throw new IOException("导入目录不可用。");
            using(var h=ContextStore.Open(path,false,false)){
                if(h==null)throw new IOException("找不到导入文件。");
                using(var source=new FileStream(h,FileAccess.Read)){
                    if(kind==".docx"){
                        if(source.Length>16*1024L*1024L)throw new IOException("DOCX 最大 16 MiB。");
                        text=DocumentImport.Read(source);
                    }else{
                        if(source.Length>131072L+3)throw new IOException("正文最大 128 KiB。");
                        using(var reader=new StreamReader(source,utf8,false))text=reader.ReadToEnd();
                        if(text.StartsWith("\uFEFF",StringComparison.Ordinal))text=text.Substring(1);
                    }
                }
            }
        }
        if(String.IsNullOrWhiteSpace(text)||text.Contains("\0")||utf8.GetByteCount(text)>131072)
            throw new IOException("未提取到可用正文，或文字大于 128 KiB。");
        string title=Path.GetFileNameWithoutExtension(path);
        if(title.Length>80||String.IsNullOrWhiteSpace(title)||title.Any(c=>Char.IsControl(c)||Char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))title="导入文档";
        return DocumentJson().Serialize(new{title,text,kind});
    }
    string ExportNew(string path,string kind,byte[] bytes){
        string dest=CheckedDirectory(Path.GetDirectoryName(path));
        if(!Path.GetExtension(path).Equals("."+kind,StringComparison.OrdinalIgnoreCase)||Path.GetFileName(path).Contains(":"))
            throw new IOException("请使用正确的文档扩展名。");
        string full=Path.GetFullPath(path);
        if(!Program.Fixtures && full.StartsWith(Program.Root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))
            throw new IOException("请导出到应用安装目录之外的个人文件夹。");
        using(var dirs=new ContextStore.PinnedDirectories()){
            if(!dirs.Enter(dest,false))throw new IOException("目录已不可用。");
            if(File.Exists(full)||Directory.Exists(full))throw new IOException("同名文件已存在，请更换文件名。");
            string tmp=Path.Combine(dest,".q4-"+Guid.NewGuid().ToString("N")+".tmp");
            bool created=false;
            try{
                using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    created=true;s.Write(bytes,0,bytes.Length);s.Flush(true);
                }
                File.Move(tmp,full);created=false;return Path.GetFileName(full);
            }finally{if(created&&File.Exists(tmp))File.Delete(tmp);}
        }
    }
}
