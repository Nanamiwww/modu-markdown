using System;
using System.IO;
using System.Text;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Batch320(string temp)
        {
            string root=Directory.CreateDirectory(Path.Combine(temp,"batch320")).FullName;
            string a=Directory.CreateDirectory(Path.Combine(root,"A")).FullName;
            string b=Directory.CreateDirectory(Path.Combine(root,"B")).FullName;
            string output=Directory.CreateDirectory(Path.Combine(root,"results")).FullName;
            string first=Path.Combine(a,"data.md"),second=Path.Combine(b,"data.md"),missing=Path.Combine(b,"missing.md");
            string file=Path.Combine(a,"甲 (2)#.txt"),outside=Path.Combine(root,"outside.png");
            byte[] image=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            File.WriteAllBytes(outside,image);File.WriteAllBytes(Path.Combine(a,"inside.png"),image);
            File.WriteAllText(file,"本地数据");
            File.WriteAllText(first,"---\nauthor: PrivateName\n---\n# 第一份\n\n[下一篇](../B/data.md#b) [网页](https://example.invalid/secret) "+
                "[不运行](do.cmd) [编号](<甲 (2)%23.txt> \"标题\")\n\n![内图](inside.png) ![外图](../outside.png) ![远程](https://example.invalid/remote.png)\n\n"+
                "| 编号 | 链接 |\n| --- | --- |\n| 01 | [数据](inside.png) |\n\n"+
                "正文 [参考][part] 以及 [[other|同目录]]，公式 $x^2$。\n\n[part]: inside.png\n\n"+
                "~~~text\n![例](inside.png)\n~~~\n\n行内 "+(char)96+"[例](inside.png)"+(char)96);
            File.WriteAllText(Path.Combine(a,"other.md"),"# 本地笔记");
            File.WriteAllText(second,"# B\n\n第二份\n\n> [上一份](../A/data.md)\n\n[返回](#b)");
            string firstHash=TextFileCodec.Hash(File.ReadAllBytes(first)),secondHash=TextFileCodec.Hash(File.ReadAllBytes(second));
            var sources=new[]{second,first};
            string merged=Path.Combine(output,"combined.md");
            var report=BatchPublishing.Run(sources,BatchFormat.Markdown,merged,false,new ExportProgress());
            string text=File.ReadAllText(merged);
            Check("按列表顺序合并，省略 YAML 文头，不泄露完整路径",report.Completed==1 && text.IndexOf("第二份",StringComparison.Ordinal)<
                text.IndexOf("第一份",StringComparison.Ordinal) && !text.Contains("PrivateName") && !text.Contains(root) && text.Contains("[返回](#b)"));
            bool valid=false;
            BatchPublishing.Visit(MarkdownParser.Parse(text),delegate(Inline item)
            {
                if (LinkPolicy.Resolve(item.Href,output).Path==file) valid=true;
            });
            Check("合并后本地空格、括号、井号及表格、引用、双链目标有效",valid && text.Contains("[数据](../A/inside.png)") &&
                text.Contains("[part]: ../A/inside.png") && text.Contains("[同目录](../A/other.md)") && text.Contains("[下一篇](../B/data.md#b)"));
            Check("保留代码和公式，默认停用域外链接与危险目标",text.Contains("![例](inside.png)") &&
                text.Contains("[例](inside.png)") && text.Contains("$x^2$") && !text.Contains("example.invalid") && !text.Contains("do.cmd"));
            bool stopped=false;
            try {BatchPublishing.Run(sources,BatchFormat.Markdown,first,false,new ExportProgress());} catch(IOException){stopped=true;}
            Check("合并不能覆盖任一来源",stopped && TextFileCodec.Hash(File.ReadAllBytes(first))==firstHash);
            stopped=false;
            try {BatchPublishing.Run(sources,BatchFormat.Markdown,merged,false,new ExportProgress());} catch(IOException){stopped=true;}
            Check("合并拒绝覆盖已有目标",stopped && File.ReadAllText(merged)==text);
            File.WriteAllText(Path.Combine(output,"data.html"),"old");
            report=BatchPublishing.Run(new[]{second,first,missing},BatchFormat.Html,output,false,new ExportProgress());
            string html=File.ReadAllText(Path.Combine(output,"data (3).html"));
            Check("批量网页按顺序处理同名与坏文件，既有输出不变",report.Completed==2 && report.Failed==1 &&
                File.ReadAllText(Path.Combine(output,"data.html"))=="old" && File.ReadAllText(Path.Combine(output,"data (2).html")).Contains("第二份"));
            Check("批量网页仅内嵌目录内图片，无原路径、文头、外链和可运行目标",html.Contains("data:image/png") &&
                !html.Contains("example.invalid") && !html.Contains("do.cmd") && !html.Contains("PrivateName") &&
                !html.Contains("outside.png") && !html.Contains(root) && html.Contains("data%20") && html.Contains(".html#b"));
            report=BatchPublishing.Run(new[]{first},BatchFormat.Html,output,true,new ExportProgress());
            html=File.ReadAllText(report.LastFile);
            Check("明确选择后网页保留站外链接，远程图片不自动加载",html.Contains("https://example.invalid/secret") &&
                html.Contains("https://example.invalid/remote.png") && !html.Contains("src=\"https:"));
            report=BatchPublishing.Run(sources,BatchFormat.Pdf,output,false,new ExportProgress());
            string pdf=Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(output,"data (2).pdf")));
            Check("批量 PDF 采用隐私导出，包含正文，无书签与私人元数据",report.Completed==2 && report.Failed==0 &&
                pdf.StartsWith("%PDF-") && !pdf.Contains("/Outlines") && !pdf.Contains("/Author") && !pdf.Contains("PrivateName"));
            var cancel=new ExportProgress();
            cancel.Changed=delegate(double pct,string label) {if (label.StartsWith("2 / ",StringComparison.Ordinal)) cancel.Cancel();};
            report=BatchPublishing.Run(sources,BatchFormat.Html,output,false,cancel);
            Check("批量取消保留已完成项，无残余临时文件",report.Cancelled && report.Completed==1 &&
                File.Exists(report.LastFile) && Directory.GetFiles(output,"*.tmp").Length==0);
            string unclosed=Path.Combine(root,"incomplete.md"),bad=Path.Combine(output,"invalid.md");
            File.WriteAllText(unclosed,"~~~\n未闭合");
            stopped=false;
            try {BatchPublishing.Run(new[]{unclosed,second},BatchFormat.Markdown,bad,false,new ExportProgress());} catch(IOException){stopped=true;}
            Check("代码围栏吞掉后续文稿时停止合并并保留原文",stopped && !File.Exists(bad) &&
                firstHash==TextFileCodec.Hash(File.ReadAllBytes(first)) && secondHash==TextFileCodec.Hash(File.ReadAllBytes(second)));

            string privacy=Path.Combine(a,"privacy.md"),privateMerge=Path.Combine(output,"private.md");
            string hidden="10.2345/testid [link](https://example.invalid/secret) [^seen]\n\n"+
                "[^unused]: [link](https://example.invalid/hidden) ![remote](https://example.invalid/image.png) [本地](inside.png)\n\n"+
                "    [mail](mailto:private@example.invalid) [定义][hidden] [^leaf]\n\n"+
                "[^leaf]: | 表头 | 题名 |\n    | --- | --- |\n    | 01 | [标题](https://example.invalid/nested) | [多余单元](https://example.invalid/extra) |\n\n"+
                "[^seen]: 10.2345/seen [used](https://example.invalid/used)\n\n"+
                "[hidden]: https://example.invalid/reference";
            File.WriteAllText(privacy,hidden);
            var normalized=MarkdownParser.Parse(hidden);
            Check("普通预览仍只解析被正文引用的脚注",normalized.UsedFootnotes.Count==1 &&
                normalized.Footnotes["UNUSED"].Blocks[0].Inlines==null);
            report=BatchPublishing.Run(new[]{privacy,second},BatchFormat.Markdown,privateMerge,false,new ExportProgress());
            string filtered=File.ReadAllText(privateMerge);
            Check("关闭外链时合并也检查未引用脚注、嵌套脚注、图片、邮件、表格与引用定义",
                !filtered.Contains("example.invalid") && filtered.Contains("[^unused]: [link](#) ![remote](#) [本地](../A/inside.png)") &&
                filtered.Contains("[mail](#)") && filtered.Contains("[标题](#)") && filtered.Contains("[多余单元](#)") && filtered.Contains("[hidden]: #"));
            report=BatchPublishing.Run(new[]{privacy,second},BatchFormat.Markdown,Path.Combine(output,"explicit.md"),true,new ExportProgress());
            string included=File.ReadAllText(report.LastFile);
            Check("显式保留外链时未引用脚注的网页、邮件与相对路径正确",included.Contains("https://example.invalid/hidden") &&
                included.Contains("mailto:private@example.invalid") && included.Contains("https://example.invalid/nested") &&
                included.Contains("[本地](../A/inside.png)") && File.ReadAllText(privacy)==hidden);
            report=BatchPublishing.Run(new[]{privacy},BatchFormat.Html,output,false,new ExportProgress());
            html=File.ReadAllText(report.LastFile);
            Check("关闭批量外链时正文与脚注 DOI 只显示文字，保留脚注回跳",html.Contains("10.2345/testid") && html.Contains("10.2345/seen") &&
                !html.Contains("doi.org") && !html.Contains("example.invalid") && html.Contains("href=\"#fn-1\""));
            report=BatchPublishing.Run(new[]{privacy},BatchFormat.Html,output,true,new ExportProgress());
            html=File.ReadAllText(report.LastFile);
            Check("批量显式开启与普通网页导出保留 DOI 跳转，不输出未引用脚注",html.Contains("href=\"https://doi.org/10.2345/testid\"") &&
                html.Contains("href=\"https://doi.org/10.2345/seen\"") && !html.Contains("example.invalid/hidden") &&
                new HtmlExporter(a,null).Export(normalized,"文稿").Contains("href=\"https://doi.org/10.2345/testid\""));
            var standalone=new HtmlExporter(a,null) {AllowWeb=false};
            html=standalone.Export(MarkdownParser.Parse("[网页](https://example.invalid/page) [邮件](mailto:private@example.invalid) "+
                "![图](https://example.invalid/img.png) 10.2345/sample [返回](#top)"),"文稿");
            Check("网页写入时统一复核外链策略，禁用网页、邮件、远程图片与 DOI 跳转，保留锚点和文字",
                html.Contains("href=\"#top\"") && html.Contains("10.2345/sample") && !html.Contains("doi.org") && !html.Contains("example.invalid"));
            string duplicate=Path.Combine(a,"duplicate.md");
            File.WriteAllText(duplicate,"正文\n\n[^Id]: 首项\n\n[^id]: [重复](https://example.invalid/duplicate)");
            stopped=false;
            try { BatchPublishing.Run(new[]{duplicate,second},BatchFormat.Markdown,bad,false,new ExportProgress()); }
            catch (IOException ex) {stopped=ex.Message.Contains("脚注");}
            Check("单篇内部重复脚注定义不再被忽略，拒绝生成可能带隐藏目标的输出",stopped && !File.Exists(bad));
        }
    }
}
