using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.UI;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal MainWindow ActiveTabForTest { get {return Host.activeTab;} }
        internal int TabCountForTest { get {return Host.tabs.Count;} }
        internal bool PinnedForTest { get {return pinned;} }
        internal void TogglePinForTest() {TogglePin();}
        internal void OpenNewForTest() {NewTab();}
        internal bool PatchForTest() {renderTimer.Stop();return TryPatchParagraph();}
        internal void CloseTabForTest() {CloseTab();}
        internal void RestoreTabsForTest() {RestoreTabs();}
    }
}
namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Shell300Checks(string temp)
        {
            string folder=Path.Combine(temp,"shell3");
            Directory.CreateDirectory(folder);
            string first=WriteText(folder,"one.md","# 第一份文稿\n\n版本甲");
            string second=WriteText(folder,"two.md","# 第二份文稿\n\n版本乙");
            AppSettings previous=ReaderApp.Settings;
            MainWindow host=null;
            try
            {
                ReaderApp.InitializeForTests(new AppSettings { View=ViewMode.Preview });
                ThemedDialog.TestResponder=delegate {return 1;};
                host=new MainWindow(first,null,true);
                LayoutReadingWindow(host);
                host.SourceBoxForTest.AppendText("文稿修改");
                host.SaveDraftForTest();
                host.OpenStartupTab(second);
                LayoutReadingWindow(host);
                var other=host.ActiveTabForTest;
                other.SourceBoxForTest.AppendText("第二处修改");
                other.SaveDraftForTest();
                Check("打开两个标签保留各自文稿和未保存状态",host.TabCountForTest==2 && host!=other &&
                    other.CurrentPath==second && host.IsDirtyForTest && other.IsDirtyForTest && !other.SourceBoxForTest.Text.Contains("文稿修改"));
                Check("各标签独立持有已落盘的草稿",host.DraftPathForTest!=other.DraftPathForTest &&
                    File.Exists(host.DraftPathForTest) && File.Exists(other.DraftPathForTest));
                other.TogglePinForTest();
                host.OpenStartupTab(first);
                Check("重复打开选中原标签，编辑撤销栈隔离",host.ActiveTabForTest==host && host.TabCountForTest==2 &&
                    host.SourceBoxForTest.Undo() && !host.IsDirtyForTest && other.IsDirtyForTest && other.PinnedForTest);
                host.OpenNewForTest();
                Check("新建空白标签不覆盖原稿",host.TabCountForTest==3 && host.ActiveTabForTest.SourceBoxForTest.Text.Length==0);
                host.ActiveTabForTest.CloseTabForTest();
                Check("关闭标签不关闭同组其他文档",host.TabCountForTest==2 && other.IsDirtyForTest);
                host.SourceBoxForTest.AppendText("留存");
                int prompts=0;
                ThemedDialog.TestResponder=delegate { return ++prompts==1?1:2; };
                host.Close();
                Check("依次放弃、取消后保留两份草稿",prompts==2 && host.TabCountForTest==2 && File.Exists(host.DraftPathForTest) && File.Exists(other.DraftPathForTest));
                ThemedDialog.TestResponder=delegate {return 1;};
                host.OpenStartupTab(first);host.Close();
                Check("放弃更改关闭时清除本次草稿且未写入原件",!File.Exists(other.DraftPathForTest) && !File.Exists(host.DraftPathForTest) &&
                    !File.ReadAllText(first).Contains("留存") && !File.ReadAllText(second).Contains("第二处修改"));
                host=new MainWindow(null,null,true);
                host.RestoreTabsForTest();host.OpenStartupTab(second);
                Check("会话恢复标签、顺序和固定标志",host.TabCountForTest==2 && host.ActiveTabForTest.PinnedForTest);
                host.CloseTabForTest();
                Check("关闭首标签后其他文档仍可编辑",host.TabCountForTest==1 && host.ActiveTabForTest.CurrentPath==second);
                var article=new StringBuilder("# 阅读性能\n\n");
                for (int i=0;i<360;i++) article.AppendLine("普通文字段落 "+i+" 包含一段新的测量记录。\n");
                var longPath=WriteText(folder,"long.md",article.ToString());
                host.OpenStartupTab(longPath);
                var live=host.ActiveTabForTest;
                var oldFlow=live.PreviewDocumentForTest;
                live.SourceBoxForTest.Text=live.SourceBoxForTest.Text.Replace("段落 152 ","段落 已更新 ");
                Check("单段增量解析保留已有文档并更新正文",live.PatchForTest() &&
                    Object.ReferenceEquals(oldFlow,live.PreviewDocumentForTest) &&
                    new System.Windows.Documents.TextRange(oldFlow.ContentStart,oldFlow.ContentEnd).Text.Contains("已更新"));
                live.SourceBoxForTest.Text=live.SourceBoxForTest.Text.Replace("已更新","**强调**");
                Check("带格式的更改回到完整排版",!live.PatchForTest());
                live.CloseTabForTest();
                ReaderApp.Settings.ClearRecent();
                host.Close();
                Check("清除历史后关闭窗口不会重建会话",String.IsNullOrEmpty(ReaderApp.Settings.SessionTabs) && String.IsNullOrEmpty(ReaderApp.Settings.LastFile));
                host=new MainWindow(first,null,false);
                string name=WriteText(folder,"数据.txt","公开附件");
                var md=MarkdownParser.Parse("[原始文件](数据.txt)\n\n[外链](https://example.org)");
                var attachments=DocumentImages.Collect(md,folder,true);
                var bundle=new WebBundle();
                var exporter=new HtmlExporter(folder,MathImageRenderer.RenderVector);
                exporter.BundleLink=bundle.Link;
                string html=exporter.Export(md,"摘要");
                Check("未批准的链接文件只保留文字",attachments.Count==1 && !html.Contains("数据.txt") && html.Contains("原始文件") && html.Contains("https://example.org"));
                bundle.Include(attachments[0]);
                html=exporter.Export(md,"摘要");
                string zip=Path.Combine(folder,"分享.zip");
                bundle.Save(zip,html);
                using(var archive=ZipFile.OpenRead(zip))
                    Check("ZIP 内资源与网页引用一致，未泄露本地路径",archive.Entries.Count==2 && archive.GetEntry("index.html")!=null &&
                        archive.GetEntry("attachments/file-1.txt").Length==new FileInfo(name).Length &&
                        html.Contains("attachments/file-1.txt") && !html.Contains(folder));
                File.AppendAllText(name,"有改动");
                bool stopped=false;
                try {bundle.Save(zip,html);} catch(IOException) {stopped=true;}
                Check("附件变更时停止打包，保留原压缩包",stopped && File.Exists(zip));
                var report=new StringBuilder("# 中文与 English\n\n$$\\ce{H2O}$$\n\n");
                for(int i=0;i<44;i++) report.AppendLine("Test "+i+"\n");
                report.Append("\n## 第二部分\n\n数学公式 $x^2$ 和单位。");
                var layout=host.ActiveTabForTest.CreatePaper(MarkdownParser.Parse(report.ToString()),new Size(600,800),45,"页眉","页脚",true);
                Check("分页预览含多页和正确的标题书签",layout.Count>1 && layout.Headings.Count==2 && layout.Headings[1].Value>0 && layout.Raster(0,.5).PixelWidth==300);
                string file=Path.Combine(folder,"文档.pdf");
                PortablePdf.Save(file,layout);
                var pdf=Encoding.ASCII.GetString(File.ReadAllBytes(file));
                Check("原生 PDF 含页树、书签、文字映射和交叉引用",pdf.StartsWith("%PDF-1.7") && pdf.Contains("/ToUnicode") && pdf.Contains("/Outlines") && pdf.Contains("startxref") && pdf.EndsWith("%%EOF\n"));
            }
            finally
            {
                ThemedDialog.TestResponder=delegate {return 1;};
                if(host!=null) host.Close();
                ThemedDialog.TestResponder=null;
                ReaderApp.InitializeForTests(previous);
            }
        }
    }
}
