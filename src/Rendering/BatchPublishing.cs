using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Rendering
{
    internal enum BatchFormat { Pdf, Html, Markdown }

    internal sealed class BatchReport
    {
        internal int Completed,Failed;
        internal bool Cancelled;
        internal readonly List<string> Details=new List<string>();
        internal string LastFile;
        internal string Summary
        {
            get { return (Cancelled?"已取消，":"")+"已生成 "+Completed+" 个文件，失败 "+Failed+" 项。"; }
        }
    }

    // The UI passes paths and preferences only. Rendering, pagination and all WPF
    // objects used for a given document stay on the publication worker's STA.
    internal static class BatchPublishing
    {
        internal static string Read(string path)
        {
            if (!LinkPolicy.IsOrdinaryPath(path) || !LinkPolicy.IsMarkdownPath(path))
                throw new IOException("请选择本机普通文件夹中的 Markdown 或文本文件。");
            var decoded=TextFileCodec.Decode(TextFileCodec.ReadStableDocument(path),0);
            if (decoded.Format.LossyDecode || decoded.Text.IndexOf('\0')>=0)
                throw new IOException("无法无损解码，请核对原始编码并另存为 UTF-8。");
            return decoded.Text;
        }

        internal static BatchReport Run(IList<string> paths,BatchFormat format,string destination,bool allowWeb,
            ExportProgress progress,IEnumerable<string> reserved=null)
        {
            var report=new BatchReport();
            if (paths.Count==0) throw new IOException("请先添加文稿。");
            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (reserved!=null) foreach (var path in reserved) used.Add(path);
            var inputs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths)
            {
                if (!inputs.Add(path)) throw new IOException("同一文稿只能添加一次。");
                used.Add(path);
            }
            try
            {
                progress.Check();
                if (format==BatchFormat.Markdown)
                {
                    if (!LinkPolicy.IsOrdinaryPath(destination) || used.Contains(destination) ||
                        !String.Equals(Path.GetExtension(destination),".md",StringComparison.OrdinalIgnoreCase))
                        throw new IOException("请另选一个本机目录中的新 .md 文件。");
                    progress.Target=ExportTarget.NewFile(destination);
                    var merge=new MarkdownMerge(destination,allowWeb);
                    merge.Save(paths,progress);
                    report.Completed=1;
                    report.LastFile=destination;
                    report.Details.Add(paths.Count+" 篇 → "+Path.GetFileName(destination)+"    "+merge.Summary);
                    return report;
                }
                if (!LinkPolicy.IsOrdinaryPath(destination) || !Directory.Exists(destination))
                    throw new IOException("请选择已有的本机普通文件夹。");
                string extension=format==BatchFormat.Pdf?".pdf":".html";
                var outputs=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                foreach (string input in paths)
                {
                    progress.Check();
                    string stem=Path.GetFileNameWithoutExtension(input);
                    string proposed=Path.Combine(destination,stem+extension);
                    for (int suffix=2;used.Contains(proposed) || File.Exists(proposed) || Directory.Exists(proposed);suffix++)
                        proposed=Path.Combine(destination,stem+" ("+suffix+")"+extension);
                    outputs.Add(input,proposed);used.Add(proposed);
                }
                for (int i=0;i<paths.Count;i++)
                {
                    string input=paths[i],output=outputs[input];
                    string name=Path.GetFileName(input);
                    string label=(i+1)+" / "+paths.Count+"    "+name+"    ";
                    try
                    {
                        progress.Report((double)i/paths.Count,label+"正在读取");
                        if (!LinkPolicy.IsOrdinaryPath(output) || !LinkPolicy.IsOrdinaryPath(input) || !LinkPolicy.IsMarkdownPath(input))
                            throw new IOException("只处理本机普通路径和 Markdown 或文本文件。");
                        var target=ExportTarget.NewFile(output);
                        string detail;
                        using (var inputLock=new FileStream(input,FileMode.Open,FileAccess.Read,FileShare.Read))
                        {
                            var document=MarkdownParser.Parse(Read(input));
                            string root=Path.GetDirectoryName(input);
                            var approved=AllowedPictures(document,root,progress);
                            var item=new ExportProgress { Target=target };
                            item.Changed=(pct,text)=>progress.Report((i+.99*pct/100)/paths.Count,label+text);
                            progress.Check();
                            detail=format==BatchFormat.Pdf?Pdf(document,root,output,approved,item):
                                Html(document,root,output,approved,allowWeb,outputs,item);
                        }
                        report.Completed++;report.LastFile=output;
                        report.Details.Add(name+" → "+Path.GetFileName(output)+"    "+detail);
                    }
                    catch (OperationCanceledException) {throw;}
                    catch (Exception ex)
                    {
                        report.Failed++;
                        report.Details.Add(name+"    失败，"+ex.Message);
                    }
                }
                progress.Report(1,"导出完成");
            }
            catch (OperationCanceledException)
            {
                report.Cancelled=true;
                report.Details.Add("保留已完成的文件，未完成的项目已停止。");
            }
            return report;
        }

        private static Func<string,bool> AllowedPictures(MarkdownDocument document,string root,ExportProgress progress)
        {
            var approved=new Dictionary<string,DocumentImage>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in DocumentImages.Collect(document,root))
            {
                progress.Check();
                if (entry.Inside && LinkPolicy.IsImagePath(entry.Path) && entry.SealPicture(n=>progress.Check()))
                    approved.Add(entry.Path,entry);
            }
            return delegate(string path)
            {
                DocumentImage image;
                return approved.TryGetValue(path,out image) && image.Current();
            };
        }

        private static string Pdf(MarkdownDocument doc,string root,string output,Func<string,bool> approved,ExportProgress progress)
        {
            const double unit=96/25.4, margin=18*unit;
            var paper=new Size(210*unit,297*unit);
            var options=new PreviewRenderOptions {Palette=Palette.Create(false),PrintMode=true,FontSize=14,
                ApprovePrintImage=approved,PrintWidth=paper.Width-2*margin-4,PrintHeight=paper.Height-2*margin-24,
                Images=new ImageCache {VerifyDecode=approved},BaseDirectory=root};
            progress.Report(0,"正在分页");
            var layout=new PaperLayout(new FlowDocumentRenderer(options).Render(doc),paper,margin,"","",true);
            layout.Headings.Clear();
            int raster=PortablePdf.SaveWithProgress(output,layout,progress);
            return layout.Count+" 页"+(raster==0?"":"，"+raster+" 页转位图")+
                (layout.OmittedImages==0?"":"，"+layout.OmittedImages+" 处图片未包含")+
                (layout.Unrendered==0?"":"，"+layout.Unrendered+" 个公式未排版")+
                (layout.MissingReferences==0?"":"，"+layout.MissingReferences+" 个引用键缺失");
        }

        private static string Html(MarkdownDocument doc,string root,string output,Func<string,bool> approved,
            bool allowWeb,Dictionary<string,string> outputs,ExportProgress progress)
        {
            int skipped=0;
            Visit(doc,delegate(Inline inline)
            {
                var target=LinkPolicy.Resolve(inline.Href,root);
                if (target.Kind==LinkKind.Anchor) return;
                if (target.Kind==LinkKind.Web || target.Kind==LinkKind.Mail)
                {
                    if (allowWeb) return;
                }
                else if (inline.Kind==InlineKind.Image && target.Kind==LinkKind.LocalFile) return;
                else if (inline.Kind==InlineKind.Link && target.Kind==LinkKind.MarkdownFile && outputs.ContainsKey(target.Path)) return;
                inline.Href="";inline.Title=null;
                if (inline.Kind==InlineKind.Link) skipped++;
            });
            var exporter=new HtmlExporter(root,MathImageRenderer.RenderVector)
                {ApproveImage=approved,VerifyImage=approved,Progress=progress,AllowWeb=allowWeb};
            exporter.BundleLink=delegate(LinkTarget link)
            {
                string path;
                return outputs.TryGetValue(link.Path,out path)?Uri.EscapeDataString(Path.GetFileName(path)):null;
            };
            string html=exporter.Export(doc,doc.FirstHeadingText()??"Markdown 文档",Path.GetDirectoryName(output));
            progress.Check();
            TextFileCodec.WriteAtomic(output,new UTF8Encoding(false).GetBytes(html),false,progress);
            int missing=exporter.MissingImageCount+exporter.RemoteImageCount;
            return "内嵌图片 "+exporter.EmbeddedImageCount+" 张"+(missing==0?"":"，"+missing+" 处图片未包含")+
                (skipped==0?"":"，"+skipped+" 个链接仅保留文字")+
                (exporter.MissingCitationCount==0?"":"，"+exporter.MissingCitationCount+" 个引用键缺失")+"。"+exporter.FormulaSummary;
        }

        internal static void Visit(MarkdownDocument doc,Action<Inline> visit,bool allFootnotes=false)
        {
            VisitBlocks(doc.Blocks,visit);
            IEnumerable<FootnoteDefinition> notes=doc.UsedFootnotes;
            if (allFootnotes) notes=doc.Footnotes.Values;
            foreach (var footnote in notes) VisitBlocks(footnote.Blocks,visit);
        }
        private static void VisitBlocks(List<Block> blocks,Action<Inline> visit)
        {
            foreach (var block in blocks)
            {
                VisitRuns(block.Inlines,visit);
                if (block.HeaderCells!=null) foreach (var cell in block.HeaderCells) VisitRuns(cell,visit);
                if (block.Rows!=null) foreach (var row in block.Rows) foreach (var cell in row) VisitRuns(cell,visit);
                if (block.Children!=null) VisitBlocks(block.Children,visit);
            }
        }
        private static void VisitRuns(List<Inline> runs,Action<Inline> visit)
        {
            if (runs==null) return;
            foreach (var node in runs)
            {
                if (node.Kind==InlineKind.Link || node.Kind==InlineKind.Image) visit(node);
                VisitRuns(node.Children,visit);
            }
        }
    }
}
