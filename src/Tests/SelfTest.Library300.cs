using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;
using MdInline = CodexMarkdownReader.Markdown.Inline;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Library300Checks(string temp)
        {
            Diagram300Checks();
            string root = Directory.CreateDirectory(Path.Combine(temp, "资料库")).FullName;
            string sub = Directory.CreateDirectory(Path.Combine(root, "论文")).FullName;
            string other = Directory.CreateDirectory(Path.Combine(root, "记录")).FullName;
            string hidden = Directory.CreateDirectory(Path.Combine(root, ".git")).FullName;
            WriteText(hidden, "不要索引.md", "不可见");
            WriteText(root, "不要索引.exe", "不可见");
            string home = WriteText(root, "索引.md", "# 目录\n\n第一行\n[[论文/光谱#红光 信号|谱图]]\n\n" +
                "[参考](论文/%E5%85%89%E8%B0%B1.md)\n\n```\n[[光谱]]\n```\n\n`[[光谱]]` <!-- [[光谱]] -->\n");
            string target = WriteText(sub, "光谱.md", "光谱数据\n===\n\n## 红光 信号\n\n观测到 617 nm 的信号\n\n[[../索引]]");
            string first = WriteText(sub, "重复.md", "一");
            WriteText(other, "重复.md", "二");
            WriteText(other, "笔记.markdown", "正文 Alpha Beta\n[[无此文件]] " + new string('字', 200) + "[[数值%20样本.txt|长行引用]]");
            string literal = WriteText(sub, "数值%20样本.txt", "百分号");
            string big = Path.Combine(root, "超大.md");
            using (var stream = File.Create(big)) stream.SetLength(LibraryFiles.MaxBytes + 1);
            File.SetLastWriteTimeUtc(target, DateTime.UtcNow.AddHours(1));

            var inline = new InlineParser(null).Parse("[[光谱#红光 信号|谱图]]");
            Check("双向链接区分目标、锚点和显示别名", inline.Count == 1 && inline[0].WikiTarget == "光谱#红光 信号" &&
                MdInline.PlainText(inline) == "谱图" && inline[0].Href.Contains("#"));
            Check("转义、代码和注释中的双括号保持原义",
                !new InlineParser(null).Parse("\\[[条目]] `[[条目]]` <!-- [[条目]] -->").Any(i => i.WikiTarget != null));
            Check("标准 Markdown 链接及嵌套标签优先", new InlineParser(null).Parse("[[标签]](a.md)")[0].Href == "a.md");
            Check("阻止 Wiki 网络地址、驱动器、可执行文件和数据流",
                !new InlineParser(null).Parse("[[https://example.com]] [[\\\\server\\a.md]] [[C:\\a.md]] [[a.exe]] [[a:b.md]]")
                .Any(i => i.Kind == InlineKind.Link));
            var token = CancellationToken.None;
            var index = LibraryIndex.Build(root, token);
            Check("资料库只索引本地 Markdown 和文本文件，跳过点目录", index.Files.Count == 7 && index.Tree.Folders.Count == 2);
            Check("大文件保留文件名并明确标为部分索引", !index.ByPath[big].HasText && index.Partial == 1);
            Check("按修改时间跨文件夹降序排列", index.ByTime[0].FullPath == target);
            bool ambiguous;
            string fragment;
            var doc = index.Resolve(home, "光谱#红光 信号", out fragment, out ambiguous);
            Check("唯一短名、中文锚点与悬停片段", doc != null && doc.FullPath == target && fragment == "红光 信号" &&
                doc.Describe(fragment).Contains("617 nm"));
            Check("同名短链接不猜测，优先当前目录", index.Resolve(home, "重复", out fragment, out ambiguous) == null &&
                ambiguous && index.Resolve(target, "重复", out fragment, out ambiguous).FullPath == first);
            Check("保留字面百分号，识别多种 Markdown 扩展名",
                index.Resolve(home, "数值%20样本.txt", out fragment, out ambiguous) != null &&
                index.Resolve(home, "笔记", out fragment, out ambiguous) != null);
            Check("只允许资料库范围内的相对路径", index.Resolve(target, "../索引", out fragment, out ambiguous).FullPath == home &&
                index.Resolve(home, "../资料库外", out fragment, out ambiguous) == null &&
                LibraryFiles.Beside(target, "../索引", out fragment) == null && !LibraryFiles.Local(@"\\server\share\test.md"));
            Check("双向链接与普通相对链接按引用所在行反查，忽略代码示例",
                index.Incoming[target].Select(h => h.Line).SequenceEqual(new[] { 3, 5 }) && index.Incoming[home].Count == 1);
            Check("长行反向引用的上下文以实际链接为中心", index.Incoming[literal].Single().Context.Contains("长行引用"));
            Check("跨文档标题搜索定位 Setext 和 ATX 标题",
                index.Search("光谱数据", LibraryScope.Headings, false, token).Single().Line == 0 &&
                index.Search("红光", LibraryScope.Headings, false, token).Single().Line == 3);
            var found = index.Search("617 NM", LibraryScope.Body, false, token).Single();
            Check("正文搜索忽略大小写，保留上下文及行号", found.Document.FullPath == target && found.Line == 5 &&
                found.Context.Contains("观测到") && index.Search("617", LibraryScope.Headings, false, token).Count == 0);
            Check("扫描与搜索支持取消", LibraryCancelled(() => LibraryIndex.Build(root, new CancellationToken(true))) &&
                LibraryCancelled(() => index.Search("检索", LibraryScope.All, false, new CancellationToken(true))));
            WriteText(other, "笔记.markdown", "改动后查找");
            var updated = LibraryIndex.Build(root, token, index);
            Check("刷新后复用未变文档并更新修改过的正文", Object.ReferenceEquals(index.ByPath[target], updated.ByPath[target]) &&
                updated.Search("改动后", LibraryScope.Body, false, token).Count == 1);

            bool wasPrivate = AppSettings.PrivateSession;
            string profile = AppSettings.TestDataDirectory;
            var settings = ReaderApp.Settings;
            bool sidebar = settings.SidebarVisible;
            var tab = settings.Sidebar;
            var view = settings.View;
            MainWindow window = null;
            try
            {
                AppSettings.TestDataDirectory = Path.Combine(temp, "library-profile");
                AppSettings.PrivateSession = false;
                var prefs = new LibraryPreferences();
                prefs.Remember(root);
                prefs.Star(target, true);
                prefs.Remember(root);
                var reopened = new LibraryPreferences();
                reopened.Load();
                Check("收藏与最近资料库持久化并去重", reopened.Favorites.Contains(target) && reopened.Recent.Single() == root);
                string store = Path.Combine(AppSettings.DataDirectory, "library.ini");
                string before = File.ReadAllText(store);
                AppSettings.PrivateSession = true;
                var transient = new LibraryPreferences();
                transient.Load();
                bool empty = transient.Recent.Count == 0 && transient.Favorites.Count == 0;
                transient.Remember(sub);
                transient.Star(home, true);
                Check("临时会话不读取或写入常规资料库记录", empty && transient.Favorites.Contains(home) &&
                    File.ReadAllText(store) == before);
                settings.View = ViewMode.Split;
                settings.SidebarVisible = true;
                settings.Sidebar = SidebarTab.Outline;
                window = new MainWindow(home, null, false);
                window.ExerciseLibraryForTest(root, target, Check);
            }
            finally
            {
                if (window != null) CloseQuietly(window);
                settings.SidebarVisible = sidebar;
                settings.Sidebar = tab;
                settings.View = view;
                AppSettings.PrivateSession = wasPrivate;
                AppSettings.TestDataDirectory = profile;
            }
        }

        private static bool LibraryCancelled(Action action)
        {
            try { action(); return false; }
            catch (OperationCanceledException) { return true; }
        }

        private static bool DiagramContrast(Viewbox box, bool dark)
        {
            if (box == null) return false;
            var size = new Size(360, 240);
            box.Measure(size);
            box.Arrange(new Rect(size));
            box.UpdateLayout();
            var bitmap = new RenderTargetBitmap(360, 240, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(box);
            var pixels = new byte[360 * 240 * 4];
            bitmap.CopyPixels(pixels, 360 * 4, 0);
            int ink = 0, paper = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] < 250) continue;
                int value = pixels[i] + pixels[i + 1] + pixels[i + 2];
                if (dark ? value < 165 : value > 690) paper++;
                if (dark ? value > 410 : value < 460) ink++;
            }
            return paper > 1000 && ink > 60 && paper > 2 * ink;
        }

        private static void Diagram300Checks()
        {
            string[] samples = {
                "flowchart TD\n A([开始]) --> B{合格？}\n B -->|是| C[记录]\n B -->|否| D[复测]\n D --> B\n C --> E((结束))",
                "graph LR; A[配样] --> B{检查}; B -- 通过 --> C[导出]; B -- 未通过 --> D[复核]; D --> B",
                "sequenceDiagram\n autonumber\n actor R as 研究员\n participant A as 采集端\n R->>+A: 检测\n alt 有信号\n A-->>R: 记录\n else 缺失\n A->>A: 复核\n end\n A-->>-R: 完成\n Note over R,A: 测量结束",
                "gantt\n title 成像实验\n dateFormat YYYY-MM-DD\n axisFormat %m-%d\n section 实验\n 准备 :done, a, 2026-01-01, 3d\n 采集 :active,b,after a,4d\n section 分析\n 分析 :crit,c,after b,1w\n 汇报 :milestone,after c,0d"
            };
            foreach (string raw in samples)
            {
                var preview = LocalDiagram.TryRender(raw, false, 0, Double.PositiveInfinity) as Viewbox;
                var paper = LocalDiagram.TryRender(raw, true, 340, 220, true) as Viewbox;
                var darkPreview = LocalDiagram.TryRender(raw, false, 0, Double.PositiveInfinity, true) as Viewbox;
                Check("深色图表含可见内容、打印保留浅色纸张 " + raw.Split('\n', ';')[0],
                    DiagramContrast(darkPreview, true) && DiagramContrast(paper, false));
                if (paper != null) paper.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
                string image = LocalDiagram.TryImage(raw);
                Check("离线图表预览、纸张适配和 PNG 输出 " + raw.Split('\n', ';')[0], preview != null && paper != null &&
                    paper.DesiredSize.Width > 0 && paper.DesiredSize.Height > 0 && paper.DesiredSize.Width <= 340.01 &&
                    paper.DesiredSize.Height <= 220.01 && image != null && image.StartsWith("data:image/png;base64,iVBORw0KGgo"));
            }
            string[] invalid = { "flowchart TD\nA -->", "graph LR\nA-->B\nclick B \"https://example.com\"",
                "sequenceDiagram\nalt\nA->>B: 继续", "gantt\n任务 :after unknown, 2d", "pie\n\"样本\" : 4",
                "flowchart TD\nA[" + new string('字', 21000) + "]" };
            Check("未支持或不完整的图表整块回退", invalid.All(raw =>
                LocalDiagram.TryRender(raw, false, 0, 0) == null && LocalDiagram.TryImage(raw) == null));
            var parsed = MarkdownParser.Parse("~~~mermaid\n" + samples[0] + "\n~~~\n\n~~~mermaid\npie\n\"样本\" : 4\n~~~");
            var render = new FlowDocumentRenderer(new PreviewRenderOptions()).Render(parsed);
            string html = new HtmlExporter(null, null).Export(parsed, "图表");
            Check("图表接入 Markdown 预览和静态 HTML，另保留未支持的原代码块", render.CodeBoxes.Count == 1 &&
                html.Contains("data:image/png;base64,") && html.Contains("pie") && !html.Contains("<script"));
        }
    }
}

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal void ExerciseLibraryForTest(string rootPath, string target, Action<string, bool> check)
        {
            libraryTab.IsChecked = true;
            check("首次切换资料库侧栏即可打开文件夹", libraryPane.Visibility == Visibility.Visible &&
                libraryOpen.IsEnabled && libraryTitle.Text.Contains("打开文件夹"));
            chooseLibraryFolder = () => rootPath;
            libraryOpen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitLibraryForTest(() => Library.Scan == null);
            var surface = (FrameworkElement)Content;
            var size = new Size(1180, 750);
            surface.Measure(size);
            surface.Arrange(new Rect(size));
            surface.UpdateLayout();
            check("点击打开文件夹后异步填充虚拟化目录树", Library.Index != null && libraryRows.Items.Count > 0 &&
                libraryRows.Items.Cast<LibraryRow>().Any(r => r.Folder != null));
            var folder = libraryRows.Items.Cast<LibraryRow>().First(r => r.Folder != null && r.Label == "论文");
            ActivateLibraryRow(folder);
            check("展开文件夹列出子文件", libraryRows.Items.Cast<LibraryRow>().Any(r => r.Document != null && r.Document.FullPath == target));
            libraryQuery.Text = "第一行";
            libraryQuery.Text = "617 nm";
            WaitLibraryForTest(() => librarySearch == null);
            var row = libraryRows.Items.Cast<LibraryRow>().Single();
            check("连续输入仅采用最后一次搜索结果", row.Line == 5 && row.Document.FullPath == target);
            ActivateLibraryRow(row);
            check("单击命中在新标签打开文件并共享索引", activeTab != this && activeTab.currentPath == target &&
                Object.ReferenceEquals(activeTab.Library.Index, Library.Index));
            activeTab.SwitchLibraryPage(LibraryPage.Backlinks);
            check("新标签可查看反向引用", activeTab.libraryRows.Items.Count == 2);
            ActivateTab(this);
            var link = preview.Document.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Hyperlink>())
                .First(h => new TextRange(h.ContentStart, h.ContentEnd).Text == "谱图");
            var tip = new TextBlock();
            WikiPreview("论文/光谱#红光 信号", tip);
            link.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
            check("预览中的别名超链接可悬停查看锚点片段并复用已打开的标签", tip.Text.Contains("617 nm") &&
                activeTab.currentPath == target && tabs.Count == 2);
        }

        private static void WaitLibraryForTest(Func<bool> ready)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 5000)
            {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                Thread.Sleep(8);
            }
        }
    }
}
