using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Content230(string temp)
        {
            foreach (Encoding enc in new Encoding[] { new UTF32Encoding(false,true), new UTF32Encoding(true,true),
                new UnicodeEncoding(false,true), new UnicodeEncoding(true,true), new UnicodeEncoding(false,false),
                new UnicodeEncoding(true,false), new UTF8Encoding(false) })
            {
                string input = enc.GetPreamble().Length == 0 ? "ABCD" : "中文AB";
                var decoded = TextFileCodec.Decode(enc.GetPreamble().Concat(enc.GetBytes(input)).ToArray(), 0);
                Check("检测后编辑写回 " + enc.WebName + " BOM " + enc.GetPreamble().Length,
                    decoded.Text == input && !decoded.Format.LossyDecode &&
                    TextFileCodec.Encode(decoded.Text + "Z", decoded.Format).SequenceEqual(enc.GetPreamble().Concat(enc.GetBytes(input + "Z"))));
            }
            Check("非预期的空字符不会静默覆盖", TextFileCodec.Decode(new byte[] { 65,0,0,0,0,66 },0).Format.LossyDecode);
            string longName = Path.Combine(temp, new string('a', Math.Max(15, 225 - temp.Length)) + ".md");
            File.WriteAllText(longName, "before");
            TextFileCodec.WriteAtomic(longName, Encoding.UTF8.GetBytes("after"));
            Check("超过 222 个字符的路径仍可安全写入", File.ReadAllText(longName) == "after");
            Check("小数下标与明确写法一致", Shape(@"\ce{Fe0.95O}") == Shape(@"\ce{Fe_{0.95}O}") &&
                Shape(@"\ce{La0.7Sr0.3MnO3}") == Shape(@"\ce{La_{0.7}Sr_{0.3}MnO3}"));
            Check("连接键与物态前电荷各自保留", Shape(@"\ce{CH3-(CH2)4-CH3}") == Shape(@"\mathrm{CH}_{3}{-}(\mathrm{CH}_{2})_{4}{-}\mathrm{CH}_{3}") &&
                Shape(@"\ce{OH-(aq)}") == Shape(@"\ce{OH^{-}(aq)}"));
            Check("舍入与分数模式", Shape(@"\SI[round-mode=places,round-precision=1]{1.234}{\metre}") == Shape(@"\SI{1.2}{\metre}") &&
                Shape(@"\si[per-mode=fraction]{\metre\per\second}") == Shape(@"\frac{\mathrm{m}}{\mathrm{s}}"));
            Check("未知选项保留公式原文", MathImageRenderer.Render(@"\SI[unknown=value]{3}{\metre}",false) == null);
            var exporter = new HtmlExporter(temp, MathImageRenderer.RenderVector);
            string row = "|量|值|\n|---|---|\n|$P(A|B)$|42 nm|\n|$|x|$|73 ns|\n|\\(a|b\\)|9 m|";
            var ast = MarkdownParser.Parse(row);
            var doc = Render(row,temp).Document;
            string plain = new TextRange(doc.ContentStart,doc.ContentEnd).Text;
            string html = exporter.Export(ast,"table");
            Check("数学竖线在 WPF 和网页中保留后续列", plain.Contains("42 nm") && plain.Contains("73 ns") &&
                plain.Contains("9 m") && html.Contains("42 nm") && html.Contains("73 ns") && html.Contains("9 m") && ast.Blocks[0].Rows.Count == 3);
            Check("转义反斜杠按奇偶分列", MarkdownParser.SplitTableRow(@"|a\\|b|").Count == 2 && MarkdownParser.SplitTableRow(@"|a\|b|").Count == 1);
            Check("价格不会抢走行内数学的开始符", CountInlinesDeep(Blocks("$5，再算$x+1$"), InlineKind.Math) == 1 &&
                exporter.Export(MarkdownParser.Parse("$5 and $x+1$"),"price").Contains("alt=\"x+1\""));
            Check("成对数字美元符号按公式排版", CountInlinesDeep(Blocks("$0$ 和 $3.14$ 和 $19.99$"), InlineKind.Math) == 3);
            Check("多个价格与转义美元符号保持正文", CountInlinesDeep(Blocks(@"$5 and $8, \$19.99\$"), InlineKind.Math) == 0);
            Check("中文样品编号和普通强调", CountInlinesDeep(Blocks("样品_A_测试 和 _a_"), InlineKind.Emphasis) == 1);
            Check("嵌套同名标签", exporter.Export(MarkdownParser.Parse("<b>a<b>b</b>c</b>"),"bold").Contains("<strong>a<strong>b</strong>c</strong>"));
            Check("中文软换行、实体及扩展区汉字", exporter.Export(MarkdownParser.Parse("这是\n**重点**\n内容 &alpha;"),"CJK").Contains("这是<strong>重点</strong>内容 α") &&
                TextUtil.Slugify("𠀀测试") == "𠀀测试");
            var yaml = MarkdownParser.Parse("---\ntitle: Example\n---\n\n# Heading\n\n[TOC]");
            Check("元数据保持原始行号且不污染目录", yaml.Headings.Count == 1 && yaml.Headings[0].SourceLine == 4 &&
                exporter.Export(yaml,"title").Contains("href=\"#heading\""));
            Check("未闭合的元数据不吞正文", MarkdownParser.Parse("---\ntitle: kept\n\n# Heading").Blocks.Count >= 3);
            Check("跨空行注释正确关闭", exporter.Export(MarkdownParser.Parse("<!-- A\n\nB -->\n\nshown"),"comment").Contains("<p>shown</p>"));
            Check("暗色规则只作用于屏幕，打印移除反色", html.Contains("@media screen and (prefers-color-scheme: dark)") &&
                html.Contains("filter: none") && html.Contains("Content-Security-Policy"));
            var svg = MathImageRenderer.RenderVector(@"\frac{x+1}{\sqrt{2}}",true);
            string xml = svg == null ? "" : Encoding.UTF8.GetString(Convert.FromBase64String(svg.DataUri.Split(',')[1]));
            Check("矢量公式包含可缩放路径", svg != null && svg.DataUri.StartsWith("data:image/svg+xml;") && xml.Contains("<path ") && !xml.Contains("<text"));
            var tagged = Render("$$\nx=1\\tag{1}\\label{a}\n$$\n\n$\\eqref{a}$",temp);
            Check("公式标签注册为导航目标", tagged.Anchors.ContainsKey("eq:a"));
            var opts = Options(temp);
            opts.PrintMode = true;
            opts.PrintWidth = 500;
            opts.PrintHeight = 800;
            var printed = new FlowDocumentRenderer(opts).Render(MarkdownParser.Parse("$$\n" + String.Concat(Enumerable.Repeat("x+",60)) + "999\\tag{42}\n$$"));
            var fit = ((BlockUIContainer)printed.Document.Blocks.FirstBlock).Child as Viewbox;
            if (fit != null) fit.Measure(new Size(500,800));
            Check("打印超宽公式和编号适配页面并提示缩放", printed.OversizeEquations == 1 && fit != null && fit.DesiredSize.Width <= 500.01 && CountAutomationId(fit, "FormulaTag") == 1);
            string continuation = String.Concat(Enumerable.Repeat("continued text\n",2000));
            Check("长引用和列表续行仍归在单块内", Blocks("> test\n"+continuation).Count == 1 && Blocks("- test\n"+continuation).Count == 1);
        }

        private static void Editor230(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp,"editor23")).FullName;
            string path = Path.Combine(folder,"input.md");
            File.WriteAllText(path,"# Test\r\n\r\none two one");
            string oldRoot = AppSettings.TestDataDirectory;
            bool oldBackground = AppSettings.BackgroundWrites, oldPrivate = AppSettings.PrivateSession;
            try
            {
                AppSettings.TestDataDirectory = Path.Combine(folder, "preferences");
                AppSettings.BackgroundWrites = true;
                var prefs = AppSettings.Load();
                for (int i = 0; i < 20; i++)
                {
                    prefs.LineNumbers = i % 2 == 1;
                    prefs.AddRecent(path);
                    prefs.Save();
                }
                bool drained = prefs.FinishWrites();
                var saved = AppSettings.Load();
                Check("后台合并写入保留最近的偏好和记录", drained && saved.LineNumbers && saved.RecentFiles.SequenceEqual(new[] { path }));
                AppSettings.PrivateSession = true;
                var isolated = AppSettings.Load();
                bool empty = isolated.RecentFiles.Count == 0 && !isolated.LineNumbers;
                isolated.AddRecent("temporary.md");
                isolated.Save();
                AppSettings.PrivateSession = false;
                Check("临时会话不读写现有记录", empty && AppSettings.Load().RecentFiles.SequenceEqual(new[] { path }));
            }
            finally
            {
                AppSettings.TestDataDirectory = oldRoot;
                AppSettings.BackgroundWrites = oldBackground;
                AppSettings.PrivateSession = oldPrivate;
            }
            ViewMode old = ReaderApp.Settings.View;
            ReaderApp.Settings.View = ViewMode.Source;
            var window = new MainWindow(null,null,false);
            try
            {
                window.OpenAfterConfirmForTest(path);
                Check("首次打开不加入空路径历史", window.HistoryCountForTest == 0);
                var box = window.SourceBoxForTest;
                var before = window.PreviewDocumentForTest;
                box.AppendText("\r\n# Next");
                window.RenderForTest();
                Check("源码模式只更新大纲", Object.ReferenceEquals(before,window.PreviewDocumentForTest) && window.OutlineListForTest.Items.Count == 2);
                window.SetViewMode(ViewMode.Split);
                Check("切回预览时补齐最新内容", !Object.ReferenceEquals(before,window.PreviewDocumentForTest) &&
                    new TextRange(window.PreviewDocumentForTest.ContentStart,window.PreviewDocumentForTest.ContentEnd).Text.Contains("Next"));
                box.Text = "one someone one";
                window.ReplaceForTest("one","two",false,true);
                Check("全词替换", box.Text == "two someone two");
                box.Undo();
                Check("一次撤销整批替换", box.Text == "one someone one");
                box.Text = "A12 B3";
                window.ReplaceForTest(@"([AB])(\d+)", "$2$1",true,false);
                Check("正则捕获组替换", box.Text == "12A 3B");
                window.ReplaceForTest("(", "x",true,false);
                Check("无效正则不改原文", box.Text == "12A 3B");
                window.CloseFindForTest();
                box.Text = "a\r\nb\r\nc";
                box.Select(0,6);
                bool indent = window.IndentForTest(false) && box.Text == "    a\r\n    b\r\nc";
                Check("多行缩进与反向缩进", indent && window.IndentForTest(true) && box.Text == "a\r\nb\r\nc");
                box.Text = "- [x] Done";
                box.CaretIndex = box.Text.Length;
                Check("续行新任务未勾选", window.ListForTest() && box.Text.EndsWith("\r\n- [ ] "));
                string tasks = "# Plan\r\n\r\n- [ ] first\r\n- [ ] second";
                box.Text = tasks;
                window.RenderForTest();
                var task = FindLogical<InlineUIContainer>(window.PreviewDocumentForTest).Child;
                task.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                    { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                Check("拖选文字松在任务框上不会修改文档", box.Text == tasks);
                Action click = delegate { task.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); };
                click();
                Check("点击任务只更新对应的源码行", box.Text == tasks.Replace("[ ] first", "[x] first"));
                if (box.CanUndo) box.Undo();
                Check("任务切换可以撤销", box.Text == tasks);
                box.AppendText("!");
                click();
                Check("已过期的任务点击不改动文档", box.Text == tasks + "!");
                box.Text = File.ReadAllText(path);
            }
            finally
            {
                window.SourceBoxForTest.Text = File.ReadAllText(path);
                window.Close();
                ReaderApp.Settings.View = old;
            }
            string pic = WriteGrayPng(temp, 16, 8);
            string copy = Path.Combine(folder,"sample.png");
            File.Copy(pic,copy,true);
            var doc = MarkdownParser.Parse("![A](sample.png)\n\n![again](sample.png)\n\n![B](../"+ Path.GetFileName(pic) + ")");
            var files = DocumentImages.Collect(doc,folder);
            Check("嵌入前区分目录外图片并合并重复路径", files.Count == 2 && files[0].Inside && files[0].Occurrences == 2 && !files[1].Inside);
            var exporter = new HtmlExporter(folder,null);
            exporter.Export(doc,"local");
            Check("默认导出跳过目录外图片", exporter.EmbeddedImageCount == 2 && exporter.MissingImageCount == 1);
            exporter.ApproveImage = delegate(string name){ return false; };
            string html = exporter.Export(doc,"skip");
            Check("取消选择后不复用上次图片缓存", exporter.EmbeddedImageCount == 0 && !html.Contains("data:image/png"));
            var history = new NavigationHistory();
            history.Visit(new NavEntry());
            bool initial = history.BackCount == 0;
            for (int i = 1; i <= 70; i++) history.Visit(new NavEntry { Path = i + ".md" });
            bool bounded = history.BackCount == 60 && history.Peek(true).Path == "70.md";
            history.Complete(true, new NavEntry { Path = "current.md" });
            bool canReturn = history.Peek(false).Path == "current.md";
            history.Visit(new NavEntry { Path = "jump.md" });
            Check("导航忽略空路径、限制长度且新跳转清除前进记录", initial && bounded && canReturn && history.ForwardCount == 0);
            Check("不直接打开磁盘映像或系统配置文件", new[] { ".iso", ".vhd", ".vhdx", ".jnlp", ".theme" }
                .All(ext => LinkPolicy.ClassifyFile("data" + ext) == FileSafety.Blocked));
            Check("复杂本地文件改为确认", LinkPolicy.ClassifyFile("data.html") == FileSafety.Confirm && LinkPolicy.ClassifyFile("data.svg") == FileSafety.Confirm);
        }
    }
}
