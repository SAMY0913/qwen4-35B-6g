using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;

// Pure, offline export. No source packages, templates, paths or URLs are opened.
internal static class DocumentExport
{
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    private const int MaxBytes = 128 * 1024;
    private const string WordNs = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private const int Width = 9360; // US Letter, 1-inch margins, twips.
    private enum Style { Title, Heading, Body, Bullet, Ordered, Code, Table, LiteralLine }

    private sealed class Block
    {
        internal Style Type;
        internal string Text;
        internal int Level;
        internal List<string[]> Rows;
        internal Block(Style type, string text, int level = 0)
        {
            Type = type;
            Text = text;
            Level = level;
        }
    }

    public static byte[] Build(string kind, string title, string text)
    {
        if (kind != "md" && kind != "docx") throw new ArgumentException("仅支持 Markdown 和 Word 导出。");
        if (text == null) throw new ArgumentNullException("text");
        title = title ?? "";
        if (text.Length > MaxBytes || title.Length > MaxBytes ||
            Utf8.GetByteCount(text) > MaxBytes || Utf8.GetByteCount(title) > MaxBytes)
            throw new ArgumentException("文档正文或标题超过 128 KiB，无法完整导出。");
        try
        {
            XmlConvert.VerifyXmlChars(text);
            XmlConvert.VerifyXmlChars(title);
        }
        catch (XmlException)
        {
            throw new ArgumentException("文档含不支持的控制字符，请清除后重试。");
        }
        title = title.Replace('\r',' ').Replace('\n',' ').Replace('\t',' ').Trim();
        List<Block> blocks = Parse(title, text.Replace("\r\n","\n").Replace('\r','\n'));
        return kind == "md" ? Utf8.GetBytes(Markdown(blocks)) : Package(blocks);
    }

    private static int Prefix(string s, char c)
    {
        int n = 0;
        while (n < s.Length && s[n] == c) ++n;
        return n;
    }

    // Only standalone markers close a block. A suffix index prevents repeated
    // scans of the remaining document for many unmatched opening markers.
    private static int FenceLength(string line, char marker, bool opening)
    {
        int i = Prefix(line, ' ');
        if (i > 3 || i >= line.Length || line[i] != marker) return 0;
        int start = i;
        while (i < line.Length && line[i] == marker) ++i;
        int count = i-start;
        if (count < 3) return 0;
        while (i < line.Length && (line[i]==' ' || line[i]=='\t')) ++i;
        if (opening)
        {
            // Recognize a plain language name only. Anything more elaborate
            // (including an inline closing marker) must remain visible.
            while (i < line.Length)
            {
                char c = line[i];
                if (!(c>='a' && c<='z' || c>='A' && c<='Z' ||
                      c>='0' && c<='9' || "+#.-_".IndexOf(c)>=0)) break;
                ++i;
            }
            while (i < line.Length && (line[i]==' ' || line[i]=='\t')) ++i;
        }
        return i==line.Length ? count : 0;
    }

    private static int[] ClosingLengths(string[] lines, char marker)
    {
        int[] lengths = new int[lines.Length+1];
        for (int i=lines.Length-1; i>=0; --i)
            lengths[i] = Math.Max(lengths[i+1],FenceLength(lines[i],marker,false));
        return lengths;
    }

    // Parse only a small structural subset. Unrecognized input stays visible as text.
    private static List<Block> Parse(string title, string text)
    {
        var blocks = new List<Block>();
        if (title.Length > 0) blocks.Add(new Block(Style.Title, title));
        string[] lines = text.Split('\n');
        int[] backticks=null, tildes=null;
        bool first = true;
        for (int i = 0; i < lines.Length; ++i)
        {
            string s = lines[i].Trim();
            if (s.Length == 0) continue;
            bool initial = first;
            first = false;
            if (s.StartsWith("```", StringComparison.Ordinal) || s.StartsWith("~~~", StringComparison.Ordinal))
            {
                char marker = s[0];
                int count = FenceLength(lines[i], marker, true);
                if (marker=='`' && backticks==null) backticks=ClosingLengths(lines,marker);
                if (marker=='~' && tildes==null) tildes=ClosingLengths(lines,marker);
                int[] lengths = marker=='`' ? backticks : tildes;
                if (count==0 || lengths[i+1] < count)
                {
                    blocks.Add(new Block(Style.LiteralLine,lines[i]));
                    continue;
                }
                int start = ++i;
                while (i < lines.Length && FenceLength(lines[i],marker,false)<count) ++i;
                blocks.Add(new Block(Style.Code, string.Join("\n", lines, start, i - start)));
                continue;
            }
            int level = Prefix(s, '#');
            if (level >= 1 && level <= 6 && level < s.Length && char.IsWhiteSpace(s[level]))
            {
                string heading = s.Substring(level).TrimStart();
                if (initial && level == 1 && heading == title) continue;
                blocks.Add(new Block(Style.Heading, heading, level));
                continue;
            }
            if (s.Contains("|") && i + 1 < lines.Length)
            {
                string[] cells = Cells(s);
                string[] rule = Cells(lines[i+1]);
                if (cells != null && rule != null && cells.Length == rule.Length && IsRule(rule))
                {
                    var table = new Block(Style.Table, "");
                    table.Rows = new List<string[]> { cells };
                    ++i;
                    while (i + 1 < lines.Length)
                    {
                        string[] next = Cells(lines[i+1]);
                        if (next == null || next.Length != cells.Length) break;
                        table.Rows.Add(next);
                        ++i;
                    }
                    blocks.Add(table);
                    continue;
                }
            }
            if (s.Length > 2 && "-*+".IndexOf(s[0]) >= 0 && char.IsWhiteSpace(s[1]))
            {
                blocks.Add(new Block(Style.Bullet, s.Substring(2).TrimStart()));
                continue;
            }
            int j = 0;
            while (j < s.Length && j < 9 && s[j] >= '0' && s[j] <= '9') ++j;
            if (j > 0 && j + 2 < s.Length && (s[j] == '.' || s[j] == ')') && char.IsWhiteSpace(s[j+1]))
            {
                blocks.Add(new Block(Style.Ordered, s.Substring(j+2).TrimStart(),
                    int.Parse(s.Substring(0,j), CultureInfo.InvariantCulture)));
                continue;
            }
            blocks.Add(new Block(Style.Body, lines[i]));
        }
        return blocks;
    }

    private static string[] Cells(string line)
    {
        string s = line.Trim();
        if (s.Length > 0 && s[0] == '|') s = s.Substring(1);
        if (s.Length > 0 && s[s.Length-1] == '|') s = s.Substring(0, s.Length-1);
        if (!s.Contains("|") || s.Contains("\\|")) return null;
        string[] row = s.Split('|');
        if (row.Length > 8) return null;
        for (int j=0; j<row.Length; ++j) row[j] = row[j].Trim();
        return row;
    }

    private static bool IsRule(string[] cells)
    {
        foreach (string s in cells)
        {
            string d = s.Trim(':');
            if (d.Length < 3 || Prefix(d,'-') != d.Length) return false;
        }
        return true;
    }

    // Emit fresh Markdown, never pass arbitrary HTML, link destinations, image
    // syntax, references, plugin directives or fenced-language selectors through.
    private static string Literal(string s, bool atStart = true)
    {
        var b = new StringBuilder();
        for (int i=0; i<s.Length; ++i)
        {
            char c = s[i];
            bool domain = c == '.' && i > 0 && i + 1 < s.Length &&
                (char.IsLetter(s[i-1]) || char.IsLetter(s[i+1]));
            if ("&<>[]\\`!*_~|{}$#@:".IndexOf(c) >= 0 || domain ||
                (i == 0 && atStart && ("-+=.\t ".IndexOf(c) >= 0 || char.IsDigit(c) && IsListLike(s))))
                b.Append("&#").Append((int)c).Append(';');
            else b.Append(c);
        }
        return b.ToString();
    }

    private static bool IsListLike(string s)
    {
        int i=0;
        while (i<s.Length && i<9 && s[i]>='0' && s[i]<='9') ++i;
        return i < s.Length && (s[i]=='.' || s[i]==')') &&
            (i+1==s.Length || char.IsWhiteSpace(s[i+1]));
    }

    // Only paired inline bold and single-backtick spans are interpreted.
    private static void Inline(string s, Action<string, bool, bool> emit)
    {
        int start=0;
        for (int i=0; i<s.Length; ++i)
        {
            bool code = s[i] == '`';
            if (!code && !(s[i]=='*' && i+1<s.Length && s[i+1]=='*')) continue;
            string marker = code ? "`" : "**";
            int from = i + marker.Length;
            int end = s.IndexOf(marker, from, StringComparison.Ordinal);
            if (end < 0) { i = from-1; continue; }
            if (end == from) { i = end+marker.Length-1; continue; }
            if (i > start) emit(s.Substring(start, i-start), false, false);
            emit(s.Substring(from, end-from), !code, code);
            start = end+marker.Length;
            i = start-1;
        }
        if (start<s.Length) emit(s.Substring(start), false, false);
    }

    private static string Span(string s, bool inTable)
    {
        var b = new StringBuilder();
        Inline(s, delegate(string part, bool bold, bool code)
        {
            if (code && !(inTable && part.Contains("|")) && part.IndexOfAny(new[]{'<','>','&','[',']',':','@','\\','.'}) < 0)
                b.Append('`').Append(part).Append('`');
            else if (bold) b.Append("**").Append(Literal(part,false)).Append("**");
            else b.Append(Literal(part,b.Length==0));
        });
        return b.ToString();
    }

    private static string Markdown(List<Block> blocks)
    {
        var b = new StringBuilder();
        Style last=Style.Title;
        foreach (Block p in blocks)
        {
            if (b.Length > 0 && !(p.Type == last && (last==Style.Bullet || last==Style.Ordered))) b.Append('\n');
            last = p.Type;
            if (p.Type == Style.Code)
            {
                int count=2, run=0;
                foreach (char c in p.Text)
                {
                    run = c=='`' ? run+1 : 0;
                    count = Math.Max(count,run);
                }
                string fence = new string('`', count+1);
                b.Append(fence).Append('\n').Append(p.Text).Append('\n').Append(fence).Append('\n');
            }
            else if (p.Type == Style.Table)
            {
                for (int i=0; i<p.Rows.Count; ++i)
                {
                    b.Append('|');
                    foreach (string cell in p.Rows[i]) b.Append(' ').Append(Span(cell,true)).Append(" |");
                    b.Append('\n');
                    if (i==0)
                    {
                        b.Append('|');
                        foreach (string cell in p.Rows[0]) b.Append(" --- |");
                        b.Append('\n');
                    }
                }
            }
            else
            {
                if (p.Type==Style.Title) b.Append("# ");
                if (p.Type==Style.Heading) b.Append('#',p.Level).Append(' ');
                if (p.Type==Style.Bullet) b.Append("- ");
                if (p.Type==Style.Ordered) b.Append(p.Level).Append(". ");
                b.Append(p.Type==Style.Title || p.Type==Style.LiteralLine ? Literal(p.Text) : Span(p.Text,false)).Append('\n');
            }
        }
        return b.ToString();
    }

    // OOXML markup and relationships are constants. User text is only inserted
    // in escaped w:t nodes. Numeric attributes derive from validated integers.
    private static string Styles()
    {
        var b = new StringBuilder("<w:styles xmlns:w='" + WordNs + "'>");
        b.Append("<w:style w:type='paragraph' w:default='1' w:styleId='Normal'><w:name w:val='Normal'/><w:qFormat/>")
         .Append("<w:pPr><w:widowControl/><w:spacing w:before='0' w:after='120' w:line='264' w:lineRule='auto'/></w:pPr>")
         .Append("<w:rPr><w:rFonts w:ascii='Times New Roman' w:hAnsi='Times New Roman' w:eastAsia='宋体'/>")
         .Append("<w:color w:val='000000'/><w:sz w:val='24'/><w:lang w:val='en-US' w:eastAsia='zh-CN'/></w:rPr></w:style>");
        for (int n=0; n<=6; ++n)
        {
            string id = n==0 ? "Title" : "Heading"+n;
            string name = n==0 ? "Title" : "heading "+n;
            b.Append("<w:style w:type='paragraph' w:styleId='").Append(id).Append("'><w:name w:val='").Append(name)
             .Append("'/><w:basedOn w:val='Normal'/><w:next w:val='Normal'/><w:qFormat/>")
             .Append("<w:pPr><w:keepNext/><w:keepLines/><w:spacing w:before='").Append(n==0?0:240)
             .Append("' w:after='120'/>");
            if (n>0) b.Append("<w:outlineLvl w:val='").Append(n-1).Append("'/>");
            b.Append("</w:pPr><w:rPr><w:rFonts w:eastAsia='微软雅黑'/><w:b/><w:sz w:val='")
             .Append(n==0 ? 36 : Math.Max(24,32-2*n)).Append("'/></w:rPr></w:style>");
        }
        b.Append("<w:style w:type='paragraph' w:styleId='Code'><w:name w:val='Source Code'/><w:basedOn w:val='Normal'/>")
         .Append("<w:pPr><w:shd w:val='clear' w:fill='F3F5F7'/><w:spacing w:before='60' w:after='120'/>")
         .Append("<w:ind w:left='150' w:right='150'/></w:pPr><w:rPr><w:rFonts w:ascii='Consolas' w:hAnsi='Consolas'/>")
         .Append("<w:noProof/><w:sz w:val='21'/></w:rPr></w:style>");
        return b.Append("</w:styles>").ToString();
    }

    private static string Numbering(List<int> starts)
    {
        var b = new StringBuilder("<w:numbering xmlns:w='" + WordNs + "'>");
        for (int i=0; i<2; ++i)
        {
            b.Append("<w:abstractNum w:abstractNumId='").Append(i).Append("'><w:multiLevelType w:val='singleLevel'/>")
             .Append("<w:lvl w:ilvl='0'><w:start w:val='1'/><w:numFmt w:val='").Append(i==0?"bullet":"decimal")
             .Append("'/><w:lvlText w:val='").Append(i==0?"•":"%1.").Append("'/><w:lvlJc w:val='left'/>")
             .Append("<w:pPr><w:tabs><w:tab w:val='num' w:pos='480'/></w:tabs><w:ind w:left='480' w:hanging='420'/></w:pPr>")
             .Append("</w:lvl></w:abstractNum>");
        }
        b.Append("<w:num w:numId='1'><w:abstractNumId w:val='0'/></w:num>");
        for (int i=0;i<starts.Count;++i)
            b.Append("<w:num w:numId='").Append(i+2).Append("'><w:abstractNumId w:val='1'/><w:lvlOverride w:ilvl='0'>")
             .Append("<w:startOverride w:val='").Append(starts[i]).Append("'/></w:lvlOverride></w:num>");
        return b.Append("</w:numbering>").ToString();
    }

    private static void Run(StringBuilder b, string text, bool bold, bool code)
    {
        b.Append("<w:r>");
        if (bold || code)
        {
            b.Append("<w:rPr>");
            if (code) b.Append("<w:rFonts w:ascii='Consolas' w:hAnsi='Consolas'/>");
            if (bold) b.Append("<w:b/>");
            if (code) b.Append("<w:noProof/><w:sz w:val='21'/>");
            b.Append("</w:rPr>");
        }
        b.Append("<w:t xml:space='preserve'>")
         .Append(System.Security.SecurityElement.Escape(text)
            .Replace("\n", "</w:t><w:br/><w:t xml:space='preserve'>")
            .Replace("\t", "</w:t><w:tab/><w:t xml:space='preserve'>"))
         .Append("</w:t></w:r>");
    }

    private static void RichText(StringBuilder b, string text, bool header)
    {
        Inline(text, delegate(string part, bool bold, bool code) { Run(b,part,bold || header,code); });
    }

    private static void Table(StringBuilder b, List<string[]> rows)
    {
        int cols = rows[0].Length;
        int[] widths = new int[cols];
        bool[] numeric = new bool[cols];
        int total = 0;
        for (int j=0; j<cols; ++j)
        {
            int span = 0;
            numeric[j] = rows.Count>1;
            for (int i=0; i<rows.Count; ++i)
            {
                string s = rows[i][j];
                int n=0;
                foreach (char ch in s) n += ch>255?2:1;
                span = Math.Max(span, n);
                decimal val;
                if (i>0 && !decimal.TryParse(s.TrimEnd('%','％'), NumberStyles.Number, CultureInfo.InvariantCulture, out val))
                    numeric[j]=false;
            }
            widths[j] = Math.Max(8,Math.Min(32,span+2));
            total += widths[j];
        }
        int remain = Width;
        b.Append("<w:tbl><w:tblPr><w:tblW w:w='9360' w:type='dxa'/><w:tblBorders>");
        foreach (string edge in new[]{"top","left","bottom","right","insideH","insideV"})
            b.Append("<w:").Append(edge).Append(" w:val='single' w:sz='4' w:color='D9D9D9'/>");
        b.Append("</w:tblBorders><w:tblLayout w:type='fixed'/><w:tblCellMar>")
         .Append("<w:top w:w='65' w:type='dxa'/><w:left w:w='100' w:type='dxa'/>")
         .Append("<w:bottom w:w='65' w:type='dxa'/><w:right w:w='100' w:type='dxa'/>")
         .Append("</w:tblCellMar></w:tblPr><w:tblGrid>");
        for (int j=0; j<cols; ++j)
        {
            widths[j] = j+1==cols ? remain : 720 + widths[j]*(Width-720*cols)/total;
            remain -= widths[j];
            b.Append("<w:gridCol w:w='").Append(widths[j]).Append("'/>");
        }
        b.Append("</w:tblGrid>");
        for (int i=0; i<rows.Count; ++i)
        {
            b.Append("<w:tr>");
            if (i==0) b.Append("<w:trPr><w:tblHeader/></w:trPr>");
            for (int j=0; j<cols; ++j)
            {
                b.Append("<w:tc><w:tcPr><w:tcW w:w='").Append(widths[j]).Append("' w:type='dxa'/>");
                if (i==0) b.Append("<w:shd w:val='clear' w:fill='E4EAF1'/>");
                b.Append("<w:vAlign w:val='center'/></w:tcPr><w:p><w:pPr>");
                if (i==0) b.Append("<w:keepNext/>");
                b.Append("<w:spacing w:before='0' w:after='0'/>");
                if (numeric[j]) b.Append("<w:jc w:val='right'/>");
                b.Append("</w:pPr>");
                RichText(b,rows[i][j],i==0);
                b.Append("</w:p></w:tc>");
            }
            b.Append("</w:tr>");
        }
        b.Append("</w:tbl>");
    }

    private static string Document(List<Block> blocks, List<int> starts)
    {
        var b = new StringBuilder("<w:document xmlns:w='" + WordNs + "'><w:body>");
        int next = -1;
        bool afterTable=false;
        foreach (Block p in blocks)
        {
            if (p.Type != Style.Ordered) next=-1;
            if (p.Type==Style.Table)
            {
                if (afterTable) b.Append("<w:p/>");
                Table(b,p.Rows);
                afterTable=true;
                continue;
            }
            string style = p.Type==Style.Heading ? "Heading"+p.Level :
                p.Type==Style.Title ? "Title" : p.Type==Style.Code ? "Code" : "Normal";
            b.Append("<w:p><w:pPr><w:pStyle w:val='").Append(style).Append("'/>");
            bool list = p.Type==Style.Ordered || p.Type==Style.Bullet;
            if (list)
            {
                if (p.Type==Style.Ordered)
                {
                    if (p.Level != next) starts.Add(p.Level);
                    next = p.Level+1;
                }
                b.Append("<w:numPr><w:ilvl w:val='0'/><w:numId w:val='")
                 .Append(p.Type==Style.Bullet ? 1 : starts.Count+1).Append("'/></w:numPr>");
            }
            if (list || afterTable && p.Type!=Style.Heading)
                b.Append("<w:spacing w:before='").Append(afterTable?120:0).Append("' w:after='").Append(list?60:120).Append("'/>");
            afterTable=false;
            b.Append("</w:pPr>");
            if (p.Type==Style.Code || p.Type==Style.Title || p.Type==Style.LiteralLine) Run(b,p.Text,false,false);
            else RichText(b,p.Text,false);
            b.Append("</w:p>");
        }
        if (blocks.Count==0 || afterTable) b.Append("<w:p/>");
        return b.Append("<w:sectPr><w:pgSz w:w='12240' w:h='15840'/>")
            .Append("<w:pgMar w:top='1440' w:right='1440' w:bottom='1440' w:left='1440' w:header='720' w:footer='720' w:gutter='0'/>")
            .Append("</w:sectPr></w:body></w:document>").ToString();
    }

    private static void Entry(ZipArchive zip,string path,string content)
    {
        using (var writer = new StreamWriter(zip.CreateEntry(path).Open(),Utf8))
            writer.Write(content);
    }

    private static byte[] Package(List<Block> blocks)
    {
        const string rels="<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'>";
        const string mime="application/vnd.openxmlformats-officedocument.wordprocessingml.";
        using (var memory = new MemoryStream())
        {
            using (var zip = new ZipArchive(memory,ZipArchiveMode.Create,true))
            {
                Entry(zip,"[Content_Types].xml",
                    "<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'>"+
                    "<Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/>"+
                    "<Default Extension='xml' ContentType='application/xml'/>"+
                    "<Override PartName='/word/document.xml' ContentType='"+mime+"document.main+xml'/>"+
                    "<Override PartName='/word/styles.xml' ContentType='"+mime+"styles+xml'/>"+
                    "<Override PartName='/word/numbering.xml' ContentType='"+mime+"numbering+xml'/></Types>");
                Entry(zip,"_rels/.rels",rels+
                    "<Relationship Id='rId1' Type='"+RelNs+"officeDocument' Target='word/document.xml'/></Relationships>");
                Entry(zip,"word/_rels/document.xml.rels",rels+
                    "<Relationship Id='rId1' Type='"+RelNs+"styles' Target='styles.xml'/>"+
                    "<Relationship Id='rId2' Type='"+RelNs+"numbering' Target='numbering.xml'/></Relationships>");
                var starts = new List<int>();
                Entry(zip,"word/document.xml",Document(blocks,starts));
                Entry(zip,"word/styles.xml",Styles());
                Entry(zip,"word/numbering.xml",Numbering(starts));
            }
            return memory.ToArray();
        }
    }
}
