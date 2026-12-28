using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Rc2Library(string temp)
        {
            string root = Directory.CreateDirectory(Path.Combine(temp, "rc2-library")).FullName;
            string profile = AppSettings.TestDataDirectory;
            var responder = ThemedDialog.TestResponder;
            bool wasPrivate = AppSettings.PrivateSession;
            var view = ReaderApp.Settings.View;
            var side = ReaderApp.Settings.Sidebar;
            bool sidebar = ReaderApp.Settings.SidebarVisible;
            MainWindow window = null;
            try
            {
                AppSettings.TestDataDirectory = Directory.CreateDirectory(Path.Combine(temp, "rc2-library-profile")).FullName;
                AppSettings.PrivateSession = false;
                ThemedDialog.TestResponder = AuditResponder;
                string page = WriteText(root, "page.md", "# 日期30%20值\n\n旧数据");
                string other = WriteText(root, "other.md", "其他正文");
                Rc2Preferences(root, page, other);
                Rc2References(root, page, other);
                Rc2Diagrams();
                ReaderApp.Settings.View = ViewMode.Split;
                window = new MainWindow(null, null, false);
                window.Rc2MarkWindow(root, other, Check);
                CloseQuietly(window);
                window = new MainWindow(page, null, false);
                window.Rc2LibraryWindow(root, page, Check);
            }
            finally
            {
                ThemedDialog.TestResponder = heading => heading == "书签或批注尚未保存" ? 2 :
                    heading == "资料库更改尚未保存" ? 1 : AuditResponder(heading);
                CloseQuietly(window);
                ReaderApp.Settings.View = view;
                ReaderApp.Settings.SidebarVisible = sidebar;
                ReaderApp.Settings.Sidebar = side;
                ThemedDialog.TestResponder = responder;
                AppSettings.PrivateSession = wasPrivate;
                AppSettings.TestDataDirectory = profile;
            }
        }

        private static void Rc2Preferences(string folder, string page, string other)
        {
            string ini = Path.Combine(AppSettings.DataDirectory, "library.ini");
            var original = new LibraryPreferences();
            Check("资料库首次写入仅在记录不存在时创建", original.Load() && original.Remember(folder) && original.Star(page, true));
            byte[] baseline = File.ReadAllBytes(ini);
            string sub = Directory.CreateDirectory(Path.Combine(folder, "分组")).FullName;
            var prefs = new LibraryPreferences();
            bool failed;
            using (var held = new FileStream(ini, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            {
                held.Lock(0, 1);
                try { failed = !prefs.Load() && !prefs.Remember(sub) && !prefs.Star(other, true); }
                finally { held.Unlock(0, 1); }
            }
            Check("读取收藏记录失败时原文件字节不变，待保存更改仍在", failed && !prefs.Damaged && prefs.Pending &&
                prefs.Recent.Contains(sub) && prefs.Favorites.Contains(other) && baseline.SequenceEqual(File.ReadAllBytes(ini)));
            string concurrent = WriteText(folder, "concurrent.md", "另一个窗口");
            var reopened = new LibraryPreferences();
            Check("解除占用后合并并发新增的收藏，重开可见", original.Star(concurrent, true) && prefs.Retry() && !prefs.Pending &&
                reopened.Load() && reopened.Favorites.SetEquals(new[] { page, other, concurrent }) &&
                reopened.Recent.SequenceEqual(new[] { sub, folder }));
            Check("只清除最近资料库，不影响收藏", reopened.ClearRecent() && prefs.Load() && prefs.Recent.Count == 0 && prefs.Favorites.Count == 3);

            File.WriteAllText(ini, "R=" + AppSettings.Encode(folder) + "\nR=" + AppSettings.Encode(folder.ToUpperInvariant()) + "\n\n",
                new UTF8Encoding(true));
            Check("最近目录接受 BOM 和空行，大小写去重", prefs.Load() && prefs.Recent.Count == 1);
            string longFolder = @"C:\" + new string('x', 250);
            Check("长目录名以纯文本生成，不探测文件系统", LibraryFiles.DisplayName(longFolder).Length == 250);
            string bad = "R=" + AppSettings.Encode(@"C:\test" + "\u202e" + "folder");
            File.WriteAllText(ini, bad);
            Check("方向控制符记录拒绝写回，不丢待保存收藏", !prefs.Star(page, true) && prefs.Damaged &&
                File.ReadAllText(ini) == bad && prefs.Pending);
            string backup;
            Check("确认重建后完整备份损坏记录，再保存本次收藏", prefs.BackupAndRebuild(out backup) && File.ReadAllText(backup) == bad &&
                reopened.Load() && reopened.Favorites.SetEquals(new[] { page }));
            File.WriteAllBytes(ini, new byte[] { 0xff, 0x00, 0x8f });
            Check("未知编码保留原字节，拒绝静默清空", !reopened.Load() && reopened.Damaged &&
                !reopened.ClearRecent() && File.ReadAllBytes(ini).SequenceEqual(new byte[] { 0xff, 0x00, 0x8f }));
            reopened.BackupAndRebuild(out backup);
        }

        private static void Rc2References(string folder, string page, string other)
        {
            string fragment;
            string hidden = Directory.CreateDirectory(Path.Combine(folder, ".local")).FullName;
            WriteText(hidden, "invisible.md", "隐藏层级");
            string package = Directory.CreateDirectory(Path.Combine(folder, "node_modules")).FullName;
            WriteText(package, "package.md", "非资料目录");
            Check("无资料库双链校验每层目录和普通同级文件", LibraryFiles.Beside(page, ".local/invisible", out fragment) == null &&
                LibraryFiles.Beside(page, "node_modules/package", out fragment) == null &&
                LibraryFiles.Beside(page, "other", out fragment) == other);
            var nodes = new InlineParser(null).Parse("![[演示.png]]");
            Check("未实现的嵌入语法保留原文，不创建伪文档链接", !nodes.Any(n => n.WikiTarget != null) &&
                Markdown.Inline.PlainText(nodes) == "![[演示.png]]");
            string table = WriteText(folder, "table.md", "|前|后|\n|---|---|\n|" + new string('甲', 150) + "|[表中目标](page.md)|");
            string body = WriteText(folder, "body.md", "开始\r正文甲");
            string refs = WriteText(folder, "refs.md", String.Join("\n\n", Enumerable.Repeat("[正文](page.md)", 23)));
            var index = LibraryIndex.Build(folder, CancellationToken.None);
            Check("表格反向引用上下文来自第 2 列链接", index.Incoming[page].Any(h =>
                h.Document.FullPath == table && h.Line == 2 && h.Context.Contains("表中目标")));
            var hits = index.Incoming[page].Where(h => h.Document.FullPath == refs).ToList();
            hits.Sort(LibraryIndex.CompareRecent);
            Check("同一来源的反向引用按原行号排序", hits.Count == 23 && hits.Select(h => h.Line).SequenceEqual(Enumerable.Range(0, 23).Select(n => n * 2)));
            Check("资料库正文搜索识别独立回车", index.Search("正文甲", LibraryScope.Body, false, CancellationToken.None).Single().Line == 1);
            DateTime stamp = File.GetLastWriteTimeUtc(body);
            File.WriteAllText(body, "开始\r正文乙", new UTF8Encoding(false));
            File.SetLastWriteTimeUtc(body, stamp);
            var next = LibraryIndex.Build(folder, CancellationToken.None, index, null, new HashSet<string> { body });
            Check("等时间戳和等长度保存也强制重读当前路径，其他文档仍复用", next.ByPath[body].Content.Contains("正文乙") &&
                Object.ReferenceEquals(index.ByPath[page], next.ByPath[page]));
            var small = new LibraryDocument { FullPath = table, Bytes = new FileInfo(table).Length };
            int remaining = 0, records = 10;
            small.Load(CancellationToken.None, ref remaining, ref records, folder, 32);
            Check("索引元数据预算不足时保留可搜索标志并报告部分索引", small.HasText && small.Content == null && small.Partial && small.MetadataChars <= 32);
            const string original = "# 一节\n\n---\n\n甲\n\n# 二节\n\n---\n\n乙";
            const string changed = "# 一节\n\n甲\n\n# 二节\n\n---\n\n乙";
            var anchor = new LineReferenceIndex(original, MarkdownParser.Parse(original)).Capture(2);
            Check("短分隔线删除后不漂移到另一节", new LineReferenceIndex(changed, MarkdownParser.Parse(changed)).Find(anchor) == -1);
            var mixed = new LineReferenceIndex("甲\r乙\r\n丙\n丁", null);
            Check("批注逻辑行兼容 CR、CRLF 与 LF", mixed.Capture(3).Line == 3 &&
                mixed.Capture(1).Text == new LineReferenceIndex("乙", null).Capture(0).Text);
            var mark = new ReviewMark { Anchor = anchor, Note = "保留原文" };
            string store = ReviewMarks.StorePath(other);
            Directory.CreateDirectory(Path.GetDirectoryName(store));
            File.WriteAllText(store, "\nModuMarks 1\r\n\n" + mark.Serialize() + "\r\n \t\r\n", new UTF8Encoding(true));
            Check("批注库兼容 UTF-8 BOM 和额外空行", ReviewMarks.Load(other).Single().Note == mark.Note);
            File.WriteAllText(store, "unreadable");
            string backup = ReviewMarks.BackupAndRebuild(other);
            Check("损坏批注先逐字节备份，恢复后可读写", File.ReadAllText(backup) == "unreadable" &&
                ReviewMarks.Save(other, null, mark).Count == 1 && ReviewMarks.Load(other).Single().Note == mark.Note);
            var bookmark = new ReviewMark { Anchor = anchor, Bookmark = true };
            ReviewMarks.Save(other, null, bookmark);
            bool conflict = false;
            try { ReviewMarks.Save(other, null, new ReviewMark { Anchor = anchor, Bookmark = true }); }
            catch (IOException) { conflict = true; }
            Check("并发添加同一位置的重复书签被拦截", conflict && ReviewMarks.Load(other).Count == 2);
        }

        private static IEnumerable<GlyphRunDrawing> Rc2Glyphs(Drawing drawing)
        {
            var glyph = drawing as GlyphRunDrawing;
            if (glyph != null) yield return glyph;
            var group = drawing as DrawingGroup;
            if (group == null) yield break;
            foreach (Drawing item in group.Children)
                foreach (var g in Rc2Glyphs(item)) yield return g;
        }

        private static void Rc2Diagrams()
        {
            const string chart = "graph LR; A[\"实验;复核 ] (1)\"] --> B(复测(二)); B -->|重复;验证| C";
            Check("流程图引号、括号和边标签里的分号都保留", LocalDiagram.TryImage(chart) != null);
            foreach (string direction in new[] { "TD", "BT" })
            {
                var loop = LocalDiagram.TryRender("graph " + direction + "\nA-->|八<br/>七<br/>六<br/>五<br/>四<br/>三<br/>二<br/>一|A", false, 0, 0) as Viewbox;
                Check("首尾层多行自环标签在图纸范围内 " + direction, delegate
                {
                    var drawing = ((DrawingImage)((Image)loop.Child).Source).Drawing;
                    return Rc2Glyphs(drawing).All(g => g.Bounds.Top >= 0 && g.Bounds.Bottom <= drawing.Bounds.Bottom);
                });
            }
            const string seq = "sequenceDiagram\nMe->>+You: 请求\nMe->>+You: 再次请求\nYou-->>-Me: 完成\nYou-->>-Me: 返回";
            Check("时序图支持同一参与者嵌套激活", LocalDiagram.TryImage(seq) != null);
            Check("含多余连字符的箭头回退，避免误造参与者", LocalDiagram.TryImage("sequenceDiagram\nA--->B: 记录") == null);
            const string year = "gantt\naxisFormat %m-%d\n审核 :2026-02-05,310d";
            Check("跨年甘特图尊重指定的月日格式", delegate
            {
                var box = (Viewbox)LocalDiagram.TryRender(year, false, 0, 0);
                var drawing = ((DrawingImage)((Image)box.Child).Source).Drawing;
                string text = String.Concat(Rc2Glyphs(drawing).Where(g => g.GlyphRun.Characters != null)
                    .Select(g => new string(g.GlyphRun.Characters.ToArray())));
                return text.Contains("02-05") && !text.Contains("2026");
            });
            Check("甘特图支持边界单里程碑与长中文日期", LocalDiagram.TryImage("gantt\n审核 :milestone,9999-12-31,0d") != null &&
                LocalDiagram.TryImage("gantt\naxisFormat %Y 年 %m 月 %d 日\n审核 :2026-12-27,60d") != null);
            Check("甘特图拒绝没有日期占位符的格式", LocalDiagram.TryImage("gantt\naxisFormat /\n审核 :2026-12-27,1d") == null);
            var tip = LocalDiagram.TryRender("graph TD\n%% 批注示例\nA --> B", false, 0, 0);
            Check("图表无障碍描述不包含注释", tip != null && !AutomationProperties.GetHelpText(tip).Contains("批注示例"));
        }
    }
}

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal void Rc2MarkWindow(string root, string other, Action<string, bool> check)
        {
            NewDocument();
            source.Text = "普通文本";
            RenderNow(false);
            var mark = ReviewAtCursor(false);
            mark.Note = "未存的批注";
            ReviewChangeMark(Host, null, mark);
            string path = Path.Combine(root, "首次保存.md");
            string file = ReviewMarks.StorePath(path);
            var responder = ThemedDialog.TestResponder;
            try
            {
                using (new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    bool saved = SaveToSelectedPath(path, () => null);
                    check("正文已保存但批注失败时保留单独的待保存状态", saved && !IsDirty && ReviewNeedsSave &&
                        reviewMarks.Count == 1 && reviewMarks[0].Note == mark.Note && !File.Exists(file));
                    ThemedDialog.TestResponder = title => title == "书签或批注尚未保存" ? 3 : responder(title);
                    ReloadFromDisk();
                    check("批注待保存时可取消重载", ReviewNeedsSave && currentPath == path && reviewMarks.Single().Note == mark.Note);
                    check("批注待保存时取消切换，保留原标记", !ReviewVisitForTest(other) && ReviewNeedsSave &&
                        currentPath == path && reviewMarks.Single().Note == mark.Note);
                    Close();
                    check("有待保存批注时可取消整窗退出", !windowClosed && ReviewNeedsSave);
                    ThemedDialog.TestResponder = title => title == "书签或批注尚未保存" ? 2 : responder(title);
                    check("放弃只授权后续操作，在真正关闭前仍保留标记", ReviewConfirmPending(true) && ReviewNeedsSave);
                }
                ThemedDialog.TestResponder = responder;
                check("解锁后仅重试标记即可写入，重读不丢失", ReviewConfirmPending(false) && !ReviewNeedsSave &&
                    ReviewMarks.Load(path).Single().Note == mark.Note);
                var extra = ReviewAtCursor(false);
                bool committed = false;
                var editor = ReviewPrepareEditor(Host, extra, null, delegate { committed = true; });
                var input = editor.Layout.Children.OfType<TextBox>().Single();
                var save = editor.Actions.Children.OfType<Button>().Single(b => b.IsDefault);
                input.Text = "编辑器中的新输入";
                using (new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    check("普通批注保存失败时编辑器保留输入，磁盘旧标记不变", !committed && input.Text == "编辑器中的新输入" && ReviewMarks.Load(path).Count == 1);
                }
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check("同一编辑器再次提交成功且无重复标记", committed && ReviewMarks.Load(path).Count == 2);
                var reopened = new MainWindow(path, null, false);
                try { check("重开文档后两条批注均可恢复", reopened.reviewMarks.Count == 2 && reopened.reviewMarks.Any(m => m.Note == "编辑器中的新输入")); }
                finally { reopened.Close(); }
                string bad = Path.Combine(root, "invalid.txt");
                File.WriteAllBytes(bad, new byte[] { 0xef, 0xbb, 0xbf, 0xc3 });
                ThemedDialog.TestResponder = title => title == "确认对比文件的编码" ? 1 : responder(title);
                check("有损解码时可取消对比，原对比状态不变", !ReviewLoadComparison(bad) && reviewDiff == null);
                ThemedDialog.TestResponder = responder;
                check("明确接受有损对比后标题含编码提示", ReviewLoadComparison(bad) && reviewLeftCaption.Contains("解码有损"));
            }
            finally { ThemedDialog.TestResponder = responder; }
        }

        internal void Rc2LibraryWindow(string root, string page, Action<string, bool> check)
        {
            SetViewMode(ViewMode.Split);
            RenderNow(false);
            Library.Index = LibraryIndex.Build(root, CancellationToken.None);
            check("原样匹配包含百分号的 Wiki 锚点", FindAnchor("日期30%20值") != null);
            StartLibrary(root, true);
            source.Text = "# 日期30%20值\n\n新数据";
            bool saved = SaveToSelectedPath(page, () => null);
            WaitLibraryForTest(() => Library.Scan == null);
            check("扫描期间保存触发补扫，发布后可搜索到最新正文", saved && Library.Scan == null &&
                Library.Index.ByPath[page].Content.Contains("新数据") && Library.Index.Search("旧数据", LibraryScope.Body, false, CancellationToken.None).Count == 0);
            StartLibrary(root, true);
            RefreshLibrary();
            LibraryFooter("5 处反向引用");
            check("停止扫描提示不遮挡后续计数", libraryStatus.Text.Contains("5 处反向引用"));
            StartLibrary(root);
            bool cleared = ClearLibraryHistory();
            WaitLibraryForTest(() => Library.Scan == null);
            var afterClear = new LibraryPreferences();
            check("清空最近资料库后在途扫描不能恢复已清记录", cleared && Library.Scan == null && afterClear.Load() && afterClear.Recent.Count == 0);
            var otherWindow = new MainWindow(null, null, false);
            try
            {
                otherWindow.Library.Preferences.Load();
                bool starred = Library.Preferences.Star(page, true);
                otherWindow.LibraryMenu();
                check("另一窗口打开资料库菜单能看到最新收藏", starred && otherWindow.Library.Preferences.Favorites.Contains(page));
                Library.Preferences.Star(page, false);
            }
            finally { otherWindow.Close(); }
            var responder = ThemedDialog.TestResponder;
            try
            {
                ThemedDialog.TestResponder = title => title == "资料库更改尚未保存" ? 2 : responder(title);
                using (new FileStream(Path.Combine(AppSettings.DataDirectory, "library.ini.lock"),
                    FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    check("收藏暂时无法写入时可取消退出", !Library.Preferences.Star(page, true) &&
                        !ConfirmLibraryStorage() && Library.Preferences.Pending);
                var reopened = new LibraryPreferences();
                check("退出前重试收藏，解锁后可读回", ConfirmLibraryStorage() && !Library.Preferences.Pending &&
                    reopened.Load() && reopened.Favorites.Contains(page));
            }
            finally { ThemedDialog.TestResponder = responder; }
            source.Text = "[link](echo.md) echo\r\n\r\n" + new string('x', 119) + "🧪结尾\r\n\r\n多 行  文";
            RenderNow(false);
            source.Select(source.Text.LastIndexOf("echo", StringComparison.Ordinal), 4);
            lastFocusWasPreview = false;
            var quote = ReviewAtCursor(false);
            var paragraph = preview.Document.Blocks.OfType<Paragraph>().First();
            var range = ReviewQuoteRange(paragraph, quote);
            check("链接目标与正文重复时源码摘录映射到可见文本", quote.Occurrence == 1 && range != null && new TextRange(range.Start, range.End).Text == "echo");
            int line = 0;
            check("预览摘录映射回源码时跳过不可见的链接目标", ReviewMapOccurrence(paragraph, "echo", 0, false, ref line) == 1 && line == 0);
            string snippet = ReviewSnippet(new ReviewMark { Line = 2 });
            check("摘要截断不切开 UTF-16 代理对", snippet.Length == 120 && snippet.EndsWith("…", StringComparison.Ordinal) && !Char.IsHighSurrogate(snippet[118]));
            source.Select(source.Text.Length - 2, 1);
            var space = ReviewAtCursor(false);
            check("纯空白摘录清除无效序号", space.Quote.Length == 0 && space.Occurrence == 0);
            Rc2ReviewLayout(check);
        }

        private void Rc2ReviewLayout(Action<string, bool> check)
        {
            var surface = (FrameworkElement)Content;
            Action<double> layout = delegate(double width)
            {
                var size = new Size(width, 620);
                surface.Measure(size);
                surface.Arrange(new Rect(size));
                surface.UpdateLayout();
                Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                surface.UpdateLayout();
            };
            source.TextWrapping = TextWrapping.NoWrap;
            source.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            source.Margin = new Thickness(55, 0, 0, 0);
            const string quote = "可见边缘行横向滚动";
            source.Text = new string('x', 170) + quote + new string('z', 190);
            RenderNow(false);
            layout(1030);
            double x = source.GetRectFromCharacterIndex(170).Left;
            source.ScrollToHorizontalOffset(x + 25);
            layout(1030);
            var clipped = new DrawingGroup();
            using (var dc = clipped.Open()) PaintReviewQuote(dc, true, new ReviewMark { Line = 0, Quote = quote }, Brushes.Gold);
            check("横向滚动后摘录部分越界，高亮不遮住行号", source.GetRectFromCharacterIndex(170).Left < 0 &&
                !clipped.Bounds.IsEmpty && clipped.Bounds.Left >= source.Margin.Left);

            var table = new StringBuilder("# 标题\n\n|甲|乙|\n|---|---|\n");
            for (int i = 0; i < 40; i++) table.Append("|数据|").Append(i).Append("|\n");
            source.Text = table.Append("\n附注").ToString();
            RenderNow(false);
            var note = new ReviewMark { Line = 5, Anchor = ParagraphIndex.Capture(5), Note = "表中批注" };
            reviewMarks.Add(note);
            ReviewResolveMarks();
            bool visible = true;
            double originalZoom = preview.Zoom;
            try
            {
                foreach (double zoom in new[] { 75.0, 100.0, 175.0 })
                {
                    preview.Zoom = zoom;
                    layout(1000 + zoom);
                    var bounds = ReviewBoundsForTest(false);
                    visible &= !bounds.IsEmpty && ReviewFinite(bounds.Top) && ReviewFinite(bounds.Bottom) &&
                        bounds.Top >= 0 && bounds.Bottom <= preview.ActualHeight + 1;
                }
            }
            finally { reviewMarks.Remove(note); preview.Zoom = originalZoom; }
            check("长表格批注在三种缩放与窗口宽度下保持可见", visible);
        }
    }
}
