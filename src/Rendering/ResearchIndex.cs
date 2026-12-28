using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;

namespace CodexMarkdownReader.Rendering
{
    // Reserve a namespace that heading slugs cannot occupy. Number on traversal
    // to avoid a second full-document scan before incremental layout can begin.
    internal sealed class ResearchNumbers
    {
        private int image,table,diagram,math;
        internal static string Id(string kind,int n)
        {
            return "modu:"+(kind=="插图"?"fig":kind=="表格"?"table":kind=="图示"?"diagram":"eq")+":"+
                n.ToString(CultureInfo.InvariantCulture);
        }
        internal string Next(Block block)
        {
            if (block.Kind==BlockKind.Table) return Id("表格",++table);
            if (block.Kind==BlockKind.MathBlock) return Id("公式",++math);
            if (block.Kind==BlockKind.CodeBlock && String.Equals((block.Info??"").Trim(),"mermaid",StringComparison.OrdinalIgnoreCase))
                return Id("图示",++diagram);
            return null;
        }
        internal string Next(Inline item)
        {
            if (item.Kind==InlineKind.Image) return Id("插图",++image);
            if (item.Kind==InlineKind.Math) return Id("公式",++math);
            return null;
        }
    }

    // Generated on demand from the current document. Nothing is inserted into the source.
    internal sealed class ResearchIndex
    {
        internal sealed class Entry
        {
            internal string Kind, Label, Section, Caption, Href;
            internal string NumberedCaption, Number, Anchor;
            internal string Reference {get {return "["+Number+"](#"+Anchor+")";}}
            internal string FullCaption, FullSection;
            private string display;
            internal int Line;
            internal Block Block;
            internal bool Matches(string filter,string query)
            {
                if (filter!="全部" && filter!=Kind) return false;
                if (String.IsNullOrWhiteSpace(query)) return true;
                string key=query.Trim();
                return ToString().IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0 ||
                    (FullCaption!=null && FullCaption.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0) ||
                    (FullSection!=null && FullSection.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0);
            }
            public override string ToString()
            {
                return display ?? (display=Label+"    "+Caption+"\n第 "+(Line+1)+" 行"+
                    (String.IsNullOrEmpty(Section) ? "" : "    ·    "+Section));
            }
        }

        internal readonly List<Entry> Entries=new List<Entry>();
        private readonly Dictionary<string,int> counts=new Dictionary<string,int>();
        private string section;
        private readonly bool macros;

        internal ResearchIndex(MarkdownDocument doc)
        {
            macros=doc.MayDefineMathMacros;
            Visit(doc.Blocks);
            foreach (var note in doc.UsedFootnotes)
            {
                section="脚注 "+note.Number;
                Visit(note.Blocks);
            }
        }

        internal List<Entry> Filter(string type,string query,CancellationToken cancel)
        {
            string key=(query??"").Trim();
            if (key.Length==0 && type=="全部") return Entries;
            var result=new List<Entry>();
            foreach (var entry in Entries)
            {
                cancel.ThrowIfCancellationRequested();
                if (entry.Matches(type,key)) result.Add(entry);
            }
            return result;
        }

        private static string SingleLine(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return "";
            return value.Trim().Replace('\n',' ').Replace('\r',' ').Replace('\t',' ');
        }
        private static string Short(string text)
        {
            if (text==null) return "";
            if (text.Length<=125) return text;
            return text.Substring(0,Char.IsHighSurrogate(text[124])?124:125)+"…";
        }

        private void Add(Block block,int line,string kind,string caption,string href=null,string title=null)
        {
            int n;
            counts.TryGetValue(kind,out n);
            counts[kind]=++n;
            string full=SingleLine(caption);
            string number=kind=="公式"?"式（"+n+"）":(kind=="插图"?"图":kind=="表格"?"表":kind)+" "+n;
            string text=SingleLine(title);
            Entries.Add(new Entry {Kind=kind,Label=kind+" "+n,Line=line,Section=Short(section),Caption=Short(full),Block=block,Href=href,
                FullCaption=full.Length>125?full:null,FullSection=section!=null && section.Length>125?section:null,Number=number,
                NumberedCaption=text.Length==0?null:number+"　"+text,Anchor=ResearchNumbers.Id(kind,n)});
        }

        private void Visit(List<Block> blocks)
        {
            if (blocks==null) return;
            foreach (var b in blocks)
            {
                if (b.Kind==BlockKind.Heading) section=SingleLine(Inline.PlainText(b.Inlines));
                if (b.Kind==BlockKind.MathBlock) Add(b,b.SourceLine,"公式",TexSource.ForSharing(b.RawText,macros)??"公式");
                else if (b.Kind==BlockKind.CodeBlock && String.Equals((b.Info??"").Trim(),"mermaid",StringComparison.OrdinalIgnoreCase))
                    Add(b,b.SourceLine,"图示",b.RawText);
                else if (b.Kind==BlockKind.Table)
                {
                    var labels=new List<string>();
                    foreach (var cell in b.HeaderCells) labels.Add(Inline.PlainText(cell));
                    string title=String.Join(" · ",labels.FindAll(x=>!String.IsNullOrWhiteSpace(x)));
                    Add(b,b.SourceLine,"表格",b.Rows.Count+" 行 × "+b.Aligns.Count+" 列    "+title,null,title);
                    foreach (var cell in b.HeaderCells) Scan(cell,b,b.SourceLine);
                    for (int i=0;i<b.Rows.Count;i++) foreach (var cell in b.Rows[i]) Scan(cell,b,b.SourceLine+i+2);
                }
                Scan(b.Inlines,b,b.SourceLine);
                Visit(b.Children);
            }
        }

        private void Scan(List<Inline> runs,Block block,int line)
        {
            int cursor=0;
            Scan(runs,block,ref line,ref cursor);
        }
        private void Scan(List<Inline> runs,Block block,ref int line,ref int cursor)
        {
            if (runs==null) return;
            string raw=block.Kind==BlockKind.Table?null:block.RawText;
            foreach (var item in runs)
            {
                int at=item.Kind==InlineKind.Image ? item.LinkOffset : item.MathSourceOffset;
                if (raw!=null)
                    while (cursor<at && cursor<raw.Length)
                        if (raw[cursor++]=='\n') line++;
                if (item.Kind==InlineKind.Image) Add(block,line,"插图",String.IsNullOrWhiteSpace(item.Text)?"无图注":item.Text,item.Href,item.Text);
                if (item.Kind==InlineKind.Math) Add(block,line,"公式",item.MathLabel??item.Text);
                if (item.Children!=null) Scan(item.Children,block,ref line,ref cursor);
            }
        }
    }

    internal sealed class TableData
    {
        internal readonly string[] Header;
        internal readonly List<string[]> Rows;
        private readonly int[] widths;
        internal readonly bool Large;
        internal TableData(Block table)
        {
            Header=Read(table.HeaderCells,table.Aligns.Count);
            Rows=new List<string[]>(table.Rows.Count);
            widths=new int[Header.Length];
            SampleWidths(Header,5);
            long chars=0;
            foreach (var row in table.Rows)
            {
                string[] values=Read(row,Header.Length);
                if (Rows.Count<64) SampleWidths(values,2);
                if (chars<1000000) foreach (var cell in values) chars+=cell.Length;
                Rows.Add(values);
            }
            Large=Rows.Count>=2000 || (long)Header.Length*Rows.Count>=16000 || chars>=1000000;
        }
        private void SampleWidths(string[] row,int extra)
        {
            for (int i=0;i<row.Length;i++)
            {
                int span=extra;
                foreach (char c in row[i])
                {
                    span+=c<256?1:2;
                    if (span>=54) break;
                }
                widths[i]=Math.Max(widths[i],Math.Min(span,54));
            }
        }
        internal int ColumnWidth(int column) { return Math.Max(12,widths[column]); }

        private static string[] Read(List<List<Inline>> cells,int width)
        {
            var data=new string[width];
            for (int i=0;i<width;i++)
            {
                var cell=i<cells.Count?cells[i]:null;
                // Most data cells hold a single literal. Reuse it instead of building
                // another string (and StringBuilder) for each measured value.
                if (cell==null || cell.Count==0) data[i]="";
                else if (cell.Count==1 && (cell[0].Kind==InlineKind.Text || cell[0].Kind==InlineKind.Code))
                    data[i]=cell[0].Text??"";
                else data[i]=Inline.PlainText(cell);
            }
            return data;
        }
        internal List<string[]> Filter(string query)
        {
            return Filter(query,-1,Rows,CancellationToken.None);
        }
        internal List<string[]> Filter(string query,int column,List<string[]> candidates,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (String.IsNullOrWhiteSpace(query)) return Rows;
            string key=query.Trim();
            int start=column<0?0:column, end=column<0?Header.Length:column+1;
            var result=new List<string[]>();
            foreach (var row in candidates)
            {
                cancel.ThrowIfCancellationRequested();
                for (int i=start;i<end;i++)
                    if (row[i].Length>=key.Length && row[i].IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0)
                    { result.Add(row);break; }
            }
            return result;
        }

        // Preserve signed numbers (including scientific notation), protect text that
        // spreadsheet software could execute when opening a CSV or pasting TSV.
        private static readonly char[] csvMarks={',','\r','\n','"',';','\t'};
        private static readonly char[] tsvMarks={'"','\t','\r','\n'};
        internal static string Field(string value,char sep)
        {
            string v=(value??"").Replace("\0","");
            if (sep=='\t') v=v.Replace('\t',' ').Replace('\r',' ').Replace('\n',' ');
            int i=0;
            while (i<v.Length && (Char.IsWhiteSpace(v[i]) || Char.IsControl(v[i]) ||
                Char.GetUnicodeCategory(v[i])==UnicodeCategory.Format)) i++;
            if (i<v.Length && "=+-@＝＋－＠".IndexOf(v[i])>=0)
            {
                double d;
                if (!Double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out d) || Double.IsInfinity(d) || Double.IsNaN(d))
                    v="'"+v;
            }
            if (v.IndexOfAny(sep==','?csvMarks:tsvMarks)>=0 || (sep!=',' && sep!='\t' && v.IndexOf(sep)>=0))
                return "\""+v.Replace("\"","\"\"")+"\"";
            return v;
        }
        internal void WriteDelimited(TextWriter text,IEnumerable<string[]> rows,char separator,ExportProgress progress)
        {
            Action<string[]> add=delegate(string[] row)
            {
                for(int i=0;i<row.Length;i++)
                {
                    if (i!=0) text.Write(separator);
                    text.Write(Field(row[i],separator));
                }
                text.Write("\r\n");
            };
            add(Header);
            int n=0;
            var list=rows as ICollection<string[]>;
            foreach (var row in rows)
            {
                if (progress!=null && (n++&63)==0)
                    progress.Report(.98*n/Math.Max(1,list==null?Rows.Count:list.Count),"正在整理表格");
                add(row);
            }
            if (progress!=null) progress.Check();
        }
        internal string Delimited(IEnumerable<string[]> rows,char separator,ExportProgress progress=null)
        {
            using (var text=new StringWriter(CultureInfo.InvariantCulture))
            {
                WriteDelimited(text,rows,separator,progress);
                return text.ToString();
            }
        }
        internal byte[] Csv(IEnumerable<string[]> rows)
        {
            return Encoding.UTF8.GetBytes("\uFEFF"+Delimited(rows,','));
        }
    }
}
