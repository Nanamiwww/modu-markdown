using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;

namespace CodexMarkdownReader.Rendering
{
    // Modify the destination spans of parsed links only. In particular, do not
    // search-and-replace an identical filename inside a code example or formula.
    internal sealed class MarkdownMerge
    {
        private readonly string target,folder;
        private readonly bool allowWeb;
        private readonly HashSet<string> definitions=new HashSet<string>(),notes=new HashSet<string>();
        private readonly HashSet<string> headings=new HashSet<string>();
        private readonly List<BlockKind> expected=new List<BlockKind>();
        private readonly List<string> links=new List<string>();
        private int changed,blocked,metadata,duplicates,visibleAddresses;
        private static readonly Regex Reference=new Regex(
            @"^ {0,3}\[((?:[^\]\\]|\\.){1,999})\]:[ \t]*(<[^<>\n]*>|\S+)(?:[ \t]+(""[^""]*""|'[^']*'|\([^()]*\)))?[ \t]*$",
            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(200));

        internal MarkdownMerge(string destination,bool web)
        {
            target=destination;folder=Path.GetDirectoryName(destination);allowWeb=web;
        }
        internal string Summary
        {
            get
            {
                return "重写 "+changed+" 个相对路径。"+(metadata==0?"":"已略去 "+metadata+" 段 YAML 文头。")+
                    (blocked==0?"":blocked+" 个无法安全保留的目标已替换为 #。")+
                    (visibleAddresses==0?"":visibleAddresses+" 个正文网址或邮箱仍在原文中。")+
                    (duplicates==0?"":"另有 "+duplicates+" 个同名标题，请核对文内锚点。");
            }
        }

        internal void Save(IList<string> paths,ExportProgress progress)
        {
            var text=new StringBuilder();
            var hashes=new List<string>();
            const string divider="\r\n\r\n---\r\n\r\n";
            for (int i=0;i<paths.Count;i++)
            {
                string path=paths[i];
                progress.Report(.65*i/paths.Count,"正在合并 "+Path.GetFileName(path));
                if (i!=0) {text.Append(divider);expected.Add(BlockKind.ThematicBreak);}
                try
                {
                    string source=BatchPublishing.Read(path);
                    if ((long)text.Length+source.Length>TextFileCodec.MaxDocumentBytes)
                        throw new IOException("合并后超出 32 MiB 文稿上限，请分批处理。");
                    hashes.Add(TextFileCodec.Hash(Encoding.UTF8.GetBytes(source)));
                    text.Append(Rewrite(path,source));
                }
                catch (IOException ex) {throw new IOException(Path.GetFileName(path)+"，"+ex.Message,ex);}
            }
            string content=text.ToString();
            if (Encoding.UTF8.GetByteCount(content)>TextFileCodec.MaxDocumentBytes)
                throw new IOException("合并后超出 32 MiB 文稿上限，请分批处理。");
            progress.Report(.66,"正在检查合并后的文稿结构");
            var merged=MarkdownParser.ParseForMerge(content);
            if (merged.Blocks.Count!=expected.Count)
                throw new IOException("合并后段落结构发生变化，请检查未闭合的代码围栏、公式或文头。");
            for (int i=0;i<expected.Count;i++) if (merged.Blocks[i].Kind!=expected[i])
                throw new IOException("段落边界不明确，请核对原文的代码围栏和公式。");
            var actual=new List<string>();
            BatchPublishing.Visit(merged,item=>actual.Add(item.Href),true);
            // Footnotes move to the end on concatenation, including unused definitions.
            // Compare the destination multiset independently of order.
            actual.Sort(StringComparer.Ordinal);links.Sort(StringComparer.Ordinal);
            bool consistent=actual.Count==links.Count;
            for (int i=0;consistent && i<links.Count;i++) consistent=actual[i]==links[i];
            if (!consistent)
                throw new IOException("合并后出现歧义链接，请核对引用式链接、脚注和跨行链接。");
            for (int i=0;i<paths.Count;i++)
            {
                progress.Report(.68+.12*i/paths.Count,"正在核对来源 "+Path.GetFileName(paths[i]));
                if (TextFileCodec.Hash(Encoding.UTF8.GetBytes(BatchPublishing.Read(paths[i])))!=hashes[i])
                    throw new IOException("合并期间 "+Path.GetFileName(paths[i])+" 已变更，请重新导出。");
            }
            if (!LinkPolicy.IsOrdinaryPath(target)) throw new IOException("输出目录已发生变化。");
            TextFileCodec.WriteAtomic(target,new UTF8Encoding(false).GetBytes(content),false,progress);
        }

        private sealed class Edit
        {
            internal int Start,End;
            internal string Text;
        }

        private string Rewrite(string path,string source)
        {
            string root=Path.GetDirectoryName(path);
            var doc=MarkdownParser.ParseForMerge(source);
            var rows=source.Replace("\r\n","\n").Split('\n');
            var literal=new bool[rows.Length];
            var edits=new Dictionary<int,List<Edit>>();
            foreach (var b in doc.Blocks) expected.Add(b.Kind);
            foreach (var note in doc.Footnotes.Keys)
                if (!notes.Add(note)) throw new IOException("脚注标识重复，请先修改 [^"+note+"]。");
            foreach (var label in doc.References.Keys)
                if (!definitions.Add(label)) throw new IOException("引用式链接标识重复，请先修改 ["+label+"]。");
            foreach (var h in doc.Headings) if (!headings.Add(h.Id)) duplicates++;
            if (doc.FrontMatterLines>0) metadata++;
            VisitBlocks(doc.Blocks,root,rows,literal,edits);
            foreach (var note in doc.Footnotes.Values) VisitBlocks(note.Blocks,root,rows,literal,edits);
            var found=new HashSet<string>();
            for (int i=doc.FrontMatterLines;i<rows.Length && doc.References.Count!=0;i++)
            {
                if (literal[i] || rows[i].IndexOf("]:",StringComparison.Ordinal)<0) continue;
                var match=Reference.Match(rows[i]);
                if (!match.Success) continue;
                string label=TextUtil.NormalizeReferenceLabel(match.Groups[1].Value);
                LinkReference reference;
                if (!doc.References.TryGetValue(label,out reference)) continue;
                var dest=match.Groups[2];
                string raw=InlineParser.UnescapeString(dest.Value.Trim('<','>'));
                if (raw!=reference.Destination || !found.Add(label)) throw Ambiguous(i);
                string value=Destination(raw,root);
                if (value!=raw) Add(edits,i,dest.Index,dest.Index+dest.Length,value);
            }
            if (found.Count!=doc.References.Count) throw new IOException("请将嵌套的引用式链接定义移到段落外。");
            foreach (var pair in edits)
            {
                string original=rows[pair.Key];
                pair.Value.Sort((a,b)=>a.Start.CompareTo(b.Start));
                int pos=0;
                var rewritten=new StringBuilder();
                foreach (var edit in pair.Value)
                {
                    if (edit.Start<pos || edit.End>original.Length) throw Ambiguous(pair.Key);
                    rewritten.Append(original,pos,edit.Start-pos).Append(edit.Text);
                    pos=edit.End;
                }
                rows[pair.Key]=rewritten.Append(original,pos,original.Length-pos).ToString();
            }
            return String.Join("\r\n",rows,doc.FrontMatterLines,rows.Length-doc.FrontMatterLines);
        }

        private static IOException Ambiguous(int line)
        {
            return new IOException("第 "+(line+1)+" 行链接边界不明确，请使用单行标准链接。");
        }
        private static void Add(Dictionary<int,List<Edit>> edits,int line,int start,int end,string text)
        {
            List<Edit> row;
            if (!edits.TryGetValue(line,out row)) edits.Add(line,row=new List<Edit>());
            row.Add(new Edit {Start=start,End=end,Text=text});
        }

        private void VisitBlocks(List<Block> blocks,string root,string[] rows,bool[] literal,Dictionary<int,List<Edit>> edits)
        {
            foreach (var block in blocks)
            {
                if (block.Kind==BlockKind.CodeBlock || block.Kind==BlockKind.MathBlock)
                    for (int i=block.SourceLine;i<=block.SourceEndLine && i<rows.Length;i++) literal[i]=true;
                if (block.Inlines!=null) Runs(block.Inlines,block.RawText,block.SourceLine,root,rows,edits,-1,null);
                if (block.Kind==BlockKind.Table)
                {
                    for (int r=-1;r<block.Rows.Count;r++)
                    {
                        int line=block.SourceLine+(r<0?0:r+2);
                        var cells=r<0?block.HeaderCells:block.Rows[r];
                        var values=r<0?block.RawHeader:block.RawRows[r];
                        if (line>=rows.Length || rows[line].IndexOf('[')<0 && rows[line].IndexOf(':')<0 && rows[line].IndexOf('@')<0 &&
                            rows[line].IndexOf("www.",StringComparison.OrdinalIgnoreCase)<0) continue;
                        List<int> escapes;
                        string raw=MarkdownParser.TableSourceText(rows[line],out escapes);
                        int cursor=0;
                        for (int c=0;c<Math.Min(values.Count,cells.Count);c++)
                        {
                            if (values[c].Length==0) continue;
                            int start=raw.IndexOf(values[c],cursor,StringComparison.Ordinal);
                            if (start<0) throw Ambiguous(line);
                            Runs(cells[c],values[c],line,root,rows,edits,start,escapes);
                            cursor=start+values[c].Length;
                        }
                    }
                }
                if (block.Children!=null) VisitBlocks(block.Children,root,rows,literal,edits);
            }
        }
        private static int Column(int start,List<int> escapes)
        {
            if (escapes!=null) foreach (int offset in escapes) {if (offset>=start) break;start++;}
            return start;
        }
        private void Runs(List<Inline> runs,string raw,int line,string root,string[] rows,Dictionary<int,List<Edit>> edits,int cell,List<int> escapes)
        {
            int cursor=0,origin=0,row=line;
            foreach (var item in runs)
            {
                if (item.Kind==InlineKind.Link || item.Kind==InlineKind.Image)
                {
                    int offset=item.LinkOffset;
                    if (offset<0)
                    {
                        visibleAddresses++;links.Add(item.Href);
                    }
                    else
                    {
                        while (cursor<offset && cursor<raw.Length) if (raw[cursor++]=='\n') {row++;origin=cursor;}
                        if (row>=rows.Length || offset>=raw.Length) throw Ambiguous(row);
                        int end=raw.IndexOf('\n',offset);
                        if (end<0) end=raw.Length;
                        int start=cell>=0?cell:rows[row].IndexOf(raw.Substring(origin,end-origin),StringComparison.Ordinal);
                        if (start<0) throw Ambiguous(row);
                        int at=Column(start+offset-origin,escapes);
                        RewriteLink(item,rows[row],row,at,root,edits);
                    }
                }
                if (item.Children!=null) Runs(item.Children,raw,line,root,rows,edits,cell,escapes);
            }
        }

        private void RewriteLink(Inline item,string line,int row,int at,string root,Dictionary<int,List<Edit>> edits)
        {
            string href=item.Href;
            if (item.WikiTarget!=null)
            {
                int end=line.IndexOf("]]",at,StringComparison.Ordinal);
                if (end<0) throw Ambiguous(row);
                string alias=Inline.PlainText(item.Children);
                var safe=new StringBuilder();
                foreach (char ch in alias)
                {
                    if (TextUtil.IsAsciiPunctuation(ch)) safe.Append('\\');
                    safe.Append(ch);
                }
                string value=Destination(href,root);
                Add(edits,row,at,end+2,"["+safe+"]("+value+")");links.Add(value);
                return;
            }
            int p=at+(item.Kind==InlineKind.Image?1:0);
            if (p>=line.Length || line[p]!='[') throw Ambiguous(row);
            int depth=1;
            while (++p<line.Length)
            {
                if (line[p]=='\\') {p++;continue;}
                if (line[p]=='[') depth++;
                if (line[p]==']' && --depth==0) break;
            }
            if (p>=line.Length) throw Ambiguous(row);
            bool direct=p+1<line.Length && line[p+1]=='(';
            string replace=Destination(href,root,direct);
            links.Add(replace);
            if (!direct || replace==href) return;
            p+=2;
            while (p<line.Length && line[p]==' ') p++;
            int left=p;
            if (p<line.Length && line[p]=='<')
            {
                while (++p<line.Length && line[p]!='>') if (line[p]=='\\') p++;
                if (p>=line.Length) throw Ambiguous(row);
                p++;
            }
            else
            {
                int nested=0;
                for (;p<line.Length;p++)
                {
                    if (line[p]=='\\') {p++;continue;}
                    if (line[p]=='(') nested++;
                    if (line[p]==')' && nested--==0) break;
                    if (line[p]==' ' && item.Title!=null && InlineParser.UnescapeString(line.Substring(left,p-left))==href) break;
                }
            }
            if (p>line.Length || InlineParser.UnescapeString(line.Substring(left,p-left).TrimEnd().Trim('<','>'))!=href) throw Ambiguous(row);
            Add(edits,row,left,p,replace);
        }

        private string Destination(string href,string root,bool count=true)
        {
            if (!String.IsNullOrEmpty(href) && href.StartsWith("#",StringComparison.Ordinal)) return href;
            LinkTarget link=LinkPolicy.Resolve(href,root);
            if (allowWeb && (link.Kind==LinkKind.Web || link.Kind==LinkKind.Mail)) return href;
            if ((link.Kind==LinkKind.LocalFile || link.Kind==LinkKind.MarkdownFile) && link.Safety==FileSafety.Safe &&
                String.Equals(Path.GetPathRoot(folder),Path.GetPathRoot(link.Path),StringComparison.OrdinalIgnoreCase) &&
                (!Path.IsPathRooted(href) && href.IndexOf(':')<0 || link.Path.StartsWith(root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)))
            {
                var relative=LinkPolicy.CreateLocalFileUri(folder.TrimEnd('\\')+"\\").MakeRelativeUri(LinkPolicy.CreateLocalFileUri(link.Path));
                if (!relative.IsAbsoluteUri)
                {
                    string value=relative.OriginalString.Replace("(","%28").Replace(")","%29")+
                        (String.IsNullOrEmpty(link.Fragment)?"":"#"+Uri.EscapeDataString(link.Fragment));
                    if (count && value!=href) changed++;
                    return value;
                }
            }
            if (count) blocked++;
            return "#";
        }
    }
}
