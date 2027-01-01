using System;
using System.Text;
using System.Xml;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;

internal static class DocumentImport
{
    const string W="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    const string Types="http://schemas.openxmlformats.org/package/2006/content-types";
    const string Relationships="http://schemas.openxmlformats.org/package/2006/relationships";
    const string Main="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";
    const int MB=1024*1024;
    const string Bad="Word 文件损坏、加密或格式不受支持，请另存为普通 DOCX。";
    const string Complex="文档含修订、域、隐藏样式或复杂内容，请另存纯文本后导入。";
    const string Large="文档过大、结构过深或压缩比例过高，请拆分后导入。";
    static void Require(bool ok,string message=Bad) { if(!ok) throw new InvalidDataException(message); }

    public static string Read(Stream source)
    {
        try
        {
            Require(source!=null && source.CanRead && source.CanSeek);
            long size=source.Length;
            Require(size>=22);
            Require(size<=16*MB,"DOCX 文件不得超过 16 MiB。");
            long pos=source.Position;
            byte[] raw=new byte[(int)size];
            try {
                source.Position=0;
                int n=0;
                while(n<raw.Length) {
                    int read=source.Read(raw,n,raw.Length-n);
                    Require(read>0);
                    n+=read;
                }
            } finally { source.Position=pos; }
            using(var ms=new MemoryStream(raw,false))
            using(var zip=new ZipArchive(ms,ZipArchiveMode.Read,true))
                return Extract(zip,raw);
        }
        catch(InvalidDataException ex)
        {
            if (ex.Message==Bad || ex.Message==Complex || ex.Message==Large ||
                ex.Message.StartsWith("DOCX ",StringComparison.Ordinal)) throw;
            throw new InvalidDataException(Bad);
        }
        catch(Exception ex)
        {
            if(ex is OutOfMemoryException) throw;
            throw new InvalidDataException(Bad);
        }
    }

    // Reject split/encrypted/ZIP64 archives. The framework reader does not
    // verify every ZIP flag or CRC. Check critical parts independently.
    static int U16(byte[] b,int i) {return BitConverter.ToUInt16(b,i);}
    static uint U32(byte[] b,int i) {return BitConverter.ToUInt32(b,i);}
    static Dictionary<string,uint> Check(ZipArchive zip,byte[] raw)
    {
        int end=raw.Length-22;
        Require(U32(raw,end)==0x06054b50 && U16(raw,end+20)==0 && U32(raw,end+4)==0);
        int count=U16(raw,end+10);
        Require(count>0 && count<=512 && U16(raw,end+8)==count,Large);
        int p=(int)U32(raw,end+16);
        Require(p>=0 && p+(long)U32(raw,end+12)==end);
        // Bound the central directory before ZipArchive materializes its entries.
        int q=p;
        for(int i=0;i<count;++i) {
            Require(q+46<=end && U32(raw,q)==0x02014b50 && U16(raw,q+28)<=1024);
            q+=46+U16(raw,q+28)+U16(raw,q+30)+U16(raw,q+32);
        }
        Require(q==end && zip.Entries.Count==count);
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var checks=new Dictionary<string,uint>(StringComparer.Ordinal);
        long total=0;
        foreach(var entry in zip.Entries)
        {
            string name=entry.FullName;
            Require(name.Length>0 && name.Length<=512 && seen.Add(name) && !name.StartsWith("/") &&
                name.IndexOfAny(new[]{'\\',':','\0','%'})<0 && !name.Contains("//"));
            foreach(string part in name.Split('/')) Require(part!=".." && part!=".");
            string lower=name.ToLowerInvariant();
            Require(!lower.Contains("vbaproject") && !lower.Contains("activex") &&
                !lower.Contains("embeddings/") && !lower.Contains("oleobject") &&
                !lower.EndsWith(".bin") && !lower.EndsWith(".exe") && !lower.EndsWith(".js"),Complex);
            total+=entry.Length;
            Require(total<=48*MB && entry.Length<=16*MB &&
                entry.Length<=Math.Max(256*1024L,entry.CompressedLength*250),Large);
            int offset=(int)U32(raw,p+42),flags=U16(raw,p+8),method=U16(raw,p+10);
            Require(U32(raw,p)==0x02014b50 && (flags & ~0x80e)==0 && (method==0 || method==8));
            Require(U32(raw,offset)==0x04034b50 && U16(raw,offset+6)==flags && U16(raw,offset+8)==method);
            int len=U16(raw,p+28);
            Require(len==U16(raw,offset+26) && offset+30L+len+U16(raw,offset+28)+entry.CompressedLength<=U32(raw,end+16));
            for(int j=0;j<len;++j) Require(raw[p+46+j]==raw[offset+30+j]);
            checks.Add(name,U32(raw,p+16));
            p+=46+len+U16(raw,p+30)+U16(raw,p+32);
        }
        Require(p==end);
        return checks;
    }

    static XmlDocument Part(ZipArchive zip,Dictionary<string,uint> checks,string path,int limit)
    {
        ZipArchiveEntry e=zip.GetEntry(path);
        Require(e!=null && e.Length>0);
        Require(e.Length<=limit,Large);
        byte[] bytes=new byte[(int)e.Length];
        using(var input=e.Open())
        {
            int n=0;
            while(n<bytes.Length)
            {
                int k=input.Read(bytes,n,bytes.Length-n);
                Require(k>0);
                n+=k;
            }
            Require(input.ReadByte()==-1);
        }
        uint crc=0xffffffff;
        foreach(byte b in bytes)
        {
            crc^=b;
            for(int i=0;i<8;++i) crc=(crc>>1)^((crc&1)==1 ? 0xedb88320u : 0u);
        }
        Require(~crc==checks[path]);
        var settings=new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,
            MaxCharactersInDocument=limit,MaxCharactersFromEntities=1024,IgnoreComments=true,IgnoreProcessingInstructions=true };
        var doc=new XmlDocument { XmlResolver=null,PreserveWhitespace=true };
        using(var ms=new MemoryStream(bytes,false))
        {
            int nodes=0;
            using(var r=XmlReader.Create(ms,settings))
                while(r.Read()) Require(r.Depth<=48 && ++nodes<180000 && r.AttributeCount<=128,Large);
            ms.Position=0;
            using(var r=XmlReader.Create(ms,settings)) doc.Load(r);
        }
        return doc;
    }
    static bool Is(XmlNode n,string local) {return n.NamespaceURI==W && n.LocalName==local;}
    static bool Hidden(XmlElement e)
    {
        if(!(Is(e,"vanish") || Is(e,"webHidden") || Is(e,"specVanish"))) return false;
        string v=e.GetAttribute("val",W);
        return v!="0" && v!="false" && v!="off";
    }

    static string Extract(ZipArchive zip,byte[] raw)
    {
        var checks=Check(zip,raw);
        var types=Part(zip,checks,"[Content_Types].xml",512*1024);
        Require(types.DocumentElement.NamespaceURI==Types && types.DocumentElement.LocalName=="Types");
        int found=0;
        foreach(XmlElement e in types.GetElementsByTagName("*"))
        {
            string mime=e.GetAttribute("ContentType").ToLowerInvariant();
            Require(!mime.Contains("macroenabled") && !mime.Contains("vbaproject") && !mime.Contains("activex") &&
                !mime.Contains("oleobject") && !mime.Contains("ms-package"),Complex);
            if(e.GetAttribute("PartName")=="/word/document.xml")
            {
                Require(e.NamespaceURI==Types && e.LocalName=="Override" && mime==Main);
                ++found;
            }
        }
        Require(found==1);
        var rels=Part(zip,checks,"_rels/.rels",256*1024);
        found=0;
        foreach(XmlElement r in rels.GetElementsByTagName("Relationship",Relationships))
            if(r.GetAttribute("Type")=="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument")
            {
                Require((r.GetAttribute("Target")=="word/document.xml" || r.GetAttribute("Target")=="/word/document.xml") &&
                    (r.GetAttribute("TargetMode")=="" || r.GetAttribute("TargetMode")=="Internal"));
                ++found;
            }
        Require(found==1);
        // Never follow any relationship. Reject alternate style locations rather
        // than interpreting a run without knowing whether its style hides it.
        if(checks.ContainsKey("word/_rels/document.xml.rels"))
        {
            var links=Part(zip,checks,"word/_rels/document.xml.rels",512*1024);
            foreach(XmlElement link in links.GetElementsByTagName("Relationship",Relationships))
            {
                string type=link.GetAttribute("Type").ToLowerInvariant();
                Require(!type.EndsWith("/vbaproject") && !type.EndsWith("/oleobject") &&
                    !type.EndsWith("/package") && !type.EndsWith("/control") && !type.EndsWith("/afchunk"),Complex);
                if(!type.EndsWith("/styles")) continue;
                string target=link.GetAttribute("Target");
                Require((target=="styles.xml" || target=="/word/styles.xml") &&
                    link.GetAttribute("TargetMode")!="External" && checks.ContainsKey("word/styles.xml"),Complex);
            }
        }
        if(checks.ContainsKey("word/styles.xml"))
            foreach(XmlElement e in Part(zip,checks,"word/styles.xml",2*MB).GetElementsByTagName("*"))
                Require(!Hidden(e),Complex);
        var doc=Part(zip,checks,"word/document.xml",4*MB);
        Require(Is(doc.DocumentElement,"document"));
        XmlNodeList bodies=doc.GetElementsByTagName("body",W);
        Require(bodies.Count==1 && bodies[0].ParentNode==doc.DocumentElement);
        foreach(XmlElement e in doc.GetElementsByTagName("*"))
        {
            Require(e.LocalName!="oMath" && e.LocalName!="oMathPara" && e.LocalName!="AlternateContent",Complex);
            if(e.NamespaceURI!=W) continue;
            string key=e.LocalName;
            Require(!key.EndsWith("Change",StringComparison.Ordinal) && !key.StartsWith("move",StringComparison.Ordinal),Complex);
            switch(key)
            {
                case "ins":case "del":case "delText":case "delInstrText":case "instrText":
                case "fldChar":case "fldSimple":case "altChunk":case "subDoc":case "object":
                case "control":case "sdt":case "vMerge":case "hMerge":case "txbxContent":
                case "cellIns":case "cellDel":case "cellMerge":case "customXml":throw new InvalidDataException(Complex);
                case "gridSpan":Require(e.GetAttribute("val",W)=="1",Complex);break;
            }
        }
        var b=new StringBuilder();
        bool first=true;
        foreach(XmlElement e in Children(bodies[0]))
        {
            if(Is(e,"sectPr")) continue;
            if(!first) b.Append('\n');
            first=false;
            if(Is(e,"p")) Paragraph(b,e);
            else if(Is(e,"tbl")) Table(b,e);
            else throw new InvalidDataException(Complex);
        }
        string text=b.ToString();
        Require(!String.IsNullOrWhiteSpace(text),"DOCX 未找到可导入的可见正文。");
        Require(Encoding.UTF8.GetByteCount(text)<=128*1024,"DOCX 正文超过 128 KiB，请拆分后导入。");
        return text;
    }

    static IEnumerable<XmlElement> Children(XmlNode node)
    {
        foreach(XmlNode child in node.ChildNodes)
            if(child is XmlElement) yield return (XmlElement)child;
    }
    static void Paragraph(StringBuilder b,XmlElement p)
    {
        foreach(XmlElement r in Children(p))
        {
            if(Is(r,"hyperlink")) { Paragraph(b,r);continue; }
            if(!Is(r,"r")) continue;
            bool hidden=false;
            foreach(XmlElement props in Children(r))
                if(Is(props,"rPr")) foreach(XmlElement item in Children(props)) if(Hidden(item)) hidden=true;
            if(hidden) continue;
            foreach(XmlElement e in Children(r))
            {
                if(Is(e,"t"))
                {
                    foreach(XmlNode child in e.ChildNodes) Require(!(child is XmlElement),Complex);
                    b.Append(e.InnerText);
                }
                else if(Is(e,"tab")) b.Append('\t');
                else if(Is(e,"br") || Is(e,"cr")) b.Append('\n');
                else if(Is(e,"noBreakHyphen")) b.Append('\u2011');
            }
        }
    }
    static void Table(StringBuilder b,XmlElement table)
    {
        int width=0;
        foreach(XmlElement row in Children(table))
        {
            if(!Is(row,"tr")) continue;
            if(width!=0) b.Append('\n');
            int cols=0;
            foreach(XmlElement cell in Children(row))
            {
                if(!Is(cell,"tc")) continue;
                if(cols++!=0) b.Append('\t');
                bool first=true;
                foreach(XmlElement p in Children(cell))
                {
                    if(Is(p,"tcPr")) continue;
                    Require(Is(p,"p"),Complex);
                    if(!first) b.Append('\n');
                    first=false;
                    Paragraph(b,p);
                }
            }
            Require(cols>0 && (width==0 || width==cols),Complex);
            width=cols;
        }
        Require(width>0,Complex);
    }
}
