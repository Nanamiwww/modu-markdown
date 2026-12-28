using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Publishing310(string temp)
        {
            string folder=Directory.CreateDirectory(Path.Combine(temp,"publication31")).FullName;
            byte[] data=new byte[2300000];
            data[9999]=12;
            string file=Path.Combine(folder,"instrument.csv"),zip=Path.Combine(folder,"experiment.zip");
            File.WriteAllBytes(file,data);
            string a=FileRevision.Fingerprint(file,data.Length);
            Check("大文件校验结果与内存中原始数据一致",a==TextFileCodec.Hash(data));
            var item=new DocumentImage {Path=file,Length=data.Length,Written=File.GetLastWriteTimeUtc(file)};
            var bundle=new WebBundle();
            bundle.Include(item);
            item.Revision=0; // Simulate a volume without fine-grained change stamps.
            var target=new ExportTarget(file);
            using(var s=File.OpenWrite(file)) { s.Position=1250000;s.WriteByte(77); }
            data[1250000]=77;
            File.SetLastWriteTimeUtc(file,item.Written);
            string b=FileRevision.Fingerprint(file,data.Length);
            Check("同时间、同长度的中部改写可检出",a!=b && b==TextFileCodec.Hash(data) && !target.Current() && !item.Current());
            bool stopped=false;
            try { TextFileCodec.WriteAtomic(file,new byte[]{11},false,new ExportProgress{Target=target}); }
            catch (IOException) { stopped=true; }
            Check("大文件冲突后保留外部版本",stopped && TextFileCodec.Hash(File.ReadAllBytes(file))==b);
            File.WriteAllText(zip,"old zip");
            stopped=false;
            try {bundle.Save(zip,"<p>data</p>");} catch(IOException) { stopped=true; }
            Check("拒绝已替换的附件，保留旧 ZIP",stopped && File.ReadAllText(zip)=="old zip" && Directory.GetFiles(folder,"*.tmp").Length==0);
            var cancel=new ExportProgress{Target=new ExportTarget(file)};
            cancel.Changed=delegate(double pct,string message) { if(message.Contains("核对")) cancel.Cancel(); };
            stopped=false;
            try { TextFileCodec.WriteAtomic(file,new byte[]{1},false,cancel); } catch (OperationCanceledException) { stopped=true; }
            Check("提交前复核期间可取消，清理临时文件",stopped && FileRevision.Fingerprint(file,data.Length)==b && Directory.GetFiles(folder,"*.tmp").Length==0);
            var current=new WebBundle();
            current.Include(new DocumentImage {Path=file,Length=data.Length,Written=item.Written});
            current.Save(zip,"<p>checked</p>");
            using(var s=File.OpenRead(zip))
            using(var archive=new ZipArchive(s,ZipArchiveMode.Read))
            using(var input=archive.GetEntry("attachments/file-1.csv").Open())
            using(var buffer=new MemoryStream())
            {
                input.CopyTo(buffer);
                Check("新 ZIP 中的附件逐字节一致",TextFileCodec.Hash(buffer.ToArray())==b && archive.Entries.Count==2);
            }
            int reads=0;
            stopped=false;
            try {FileRevision.FingerprintChecked(file,data.Length,n=>{if (++reads==5) throw new OperationCanceledException();});}
            catch(OperationCanceledException){stopped=true;}
            Check("读取大目标时按块响应取消",stopped && reads==5);
            string path=Path.Combine(folder,"new.pdf");
            var initial=new ExportTarget(path);
            File.WriteAllText(path,"keep");
            stopped=false;
            try {TextFileCodec.WriteAtomic(path,new byte[]{1},false,new ExportProgress{Target=initial});}catch(IOException){stopped=true;}
            Check("确认后新出现的目标不被替换",stopped && File.ReadAllText(path)=="keep");
            Check("可选 AVIF 图像与导出校验范围一致",LinkPolicy.IsImagePath("scan.AVIF") && !LinkPolicy.IsImagePath("scan.avif.txt"));
            byte[] pixel8={7,51,99,0, 22,41,60,1};
            byte[] pixel16={1,2,3,4,5,6,0,0, 5,9,2,0,1,0,0,1};
            ExportImage.ClearTransparent(pixel8,System.Windows.Media.PixelFormats.Bgra32);
            ExportImage.ClearTransparent(pixel16,System.Windows.Media.PixelFormats.Rgba64);
            Check("清除完全透明像素的隐藏 RGB，保留半透明数据",pixel8[0]+pixel8[1]+pixel8[2]==0 &&
                pixel8[6]==60 && pixel16[5]==0 && pixel16[8]==5);
            var approvedImage=new DocumentImage {Path=file,Length=data.Length,Written=item.Written};
            var approve=MainWindow.ApprovePictures(new List<DocumentImage>{approvedImage},true);
            bool allowed=approve(file);
            using(var s=File.OpenWrite(file)) {s.Position=1300000;s.WriteByte(56);}
            File.SetLastWriteTimeUtc(file,item.Written);
            Check("已选图片忽略细粒度时间仍检查内容",allowed && !approve(file));
            var saved=ReaderApp.Settings;
            MainWindow win=null;
            try
            {
                ReaderApp.InitializeForTests(new AppSettings{View=ViewMode.Source,SuppressDefaultAppReminder=true});
                win=new MainWindow(WriteText(folder,"doc.md","# 实验"),null,false);
                var doc=MarkdownParser.Parse("# A\n\n$$\n\\frac{a}{b}+c % HideComment\n+d\n$$\n\n$\\phantom{HideText}x$");
                var items=new List<DocumentImage>();
                var normal=win.PdfFactory(doc,new Size(595,842),46,"LabHeader","LabFooter",true,items,true,false)();
                var privacy=win.PdfFactory(doc,new Size(595,842),46,"LabHeader","LabFooter",true,items,true,true)();
                Check("隐私模式省略 PDF 书签并保留正文",normal.Headings.Count==1 && privacy.Headings.Count==0 && privacy.Count==1);
                int raster=PortablePdf.Save(path,privacy);
                string raw=Encoding.ASCII.GetString(File.ReadAllBytes(path));
                Check("公式保留矢量外观，隐私 PDF 无书签和作者",raster==0 && !raw.Contains("/Outlines") && !raw.Contains("/Author") && !raw.Contains("/Subject"));
                string tag;
                var visual=FlowDocumentRenderer.CreateMathVisual("\\frac{a}{b}+c % HideComment\n+d",true,System.Windows.Media.Brushes.Black,16,out tag);
                var hidden=FlowDocumentRenderer.CreateMathVisual("\\phantom{HideText}x",true,System.Windows.Media.Brushes.Black,16,out tag);
                var brackets=FlowDocumentRenderer.CreateMathVisual(@"\left(\frac{a}{b}\right)",true,System.Windows.Media.Brushes.Black,16,out tag);
                Check("PDF 嵌套公式文本使用可见括号与分式",PortablePdf.FormulaText(brackets)=="((a)/(b))");
                Check("公式可复制分式，跳过隐藏文字和注释",PortablePdf.FormulaText(visual)=="(a)/(b)+c+d" && PortablePdf.FormulaText(hidden)==null);
            }
            finally {if(win!=null) win.Close();ReaderApp.InitializeForTests(saved);}
        }

        private static void Tables310(string temp)
        {
            string md="# 数据\n\n![图注](img.png)\n\n| 编号 | 吸收 | 备注 |\n| --- | --- | --- |\n| 01 | -1.6e-3 | A,B |\n| 02 | $y^2$ | =SUM(A1) |\n\n"+
                "~~~mermaid\ngraph LR\nA-->B\n~~~\n\n> 说明 $x_2$\n\n~~~\n![忽略](f.png)\n~~~";
            var doc=MarkdownParser.Parse(md);
            var index=new ResearchIndex(doc);
            Check("图表索引包含插图、表格、表中公式、图示与引用段公式，跳过代码",index.Entries.Count==5 &&
                index.Entries[0].Line==2 && index.Entries[1].Line==4 && index.Entries[2].Line==7 && index.Entries[3].Kind=="图示");
            Check("按章节、表头和类型筛选索引",index.Entries.FindAll(x=>x.Matches("表格","吸收")).Count==1 &&
                index.Entries.FindAll(x=>x.Matches("公式","数据")).Count==2);
            var safeIndex=new ResearchIndex(MarkdownParser.Parse("$$\nx % DraftHide\n+y\n$$\n\n$a % DraftHide\n+b$"));
            Check("图表目录跳过公式中的私人注释",safeIndex.Entries.Count==2 && !safeIndex.Entries.Exists(e=>e.Caption.Contains("DraftHide")));
            var multi=new ResearchIndex(MarkdownParser.Parse("**第一\n第二** 后的 $a$ ![一](a.png)\n\n正文 $x+\ny$ 其后 $b$\n\n换行<br>$c$"));
            Check("索引按真实源码行定位跨行强调和公式，忽略视觉换行",multi.Entries.Count==5 && multi.Entries[0].Line==1 &&
                multi.Entries[1].Line==1 && multi.Entries[3].Line==4 && multi.Entries[4].Line==6);
            Check("CSV 对分号或 Tab 分隔的内容也使用引号",TableData.Field("A;=1",',')=="\"A;=1\"" &&
                TableData.Field("A\t=1",',')=="\"A\t=1\"");
            var table=new TableData(doc.Blocks.Find(b=>b.Kind==BlockKind.Table));
            var rows=table.Filter("A,B");
            string csv=Encoding.UTF8.GetString(table.Csv(rows));
            Check("筛选 CSV 保留表头、中文、负指数及带逗号数据，UTF-8 BOM",csv=="\uFEFF编号,吸收,备注\r\n01,-1.6e-3,\"A,B\"\r\n");
            Check("TSV 复制保护公式型文本",table.Delimited(table.Rows,'\t').Contains("\t'=SUM(A1)\r\n") &&
                TableData.Field(" \u200b+cmd",',').StartsWith("'") && TableData.Field("-0.500",',')=="-0.500" &&
                TableData.Field("a\tb\nc",'\t')=="a b c" && TableData.Field("a\"b",',')=="\"a\"\"b\"");
            var options=Options(temp);
            options.InspectBlock=delegate { };
            var rendered=new FlowDocumentRenderer(options).Render(doc);
            bool ready=false;
            foreach (var b in rendered.Document.Blocks)
                if (b is System.Windows.Documents.Table) ready=b.ContextMenu!=null && b.ContextMenu.Items.Count>0;
            Check("表格可从右键菜单展开",ready);
        }
    }
}
