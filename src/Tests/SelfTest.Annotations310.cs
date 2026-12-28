using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Annotations310(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, "annotations-310")).FullName;
            string profile = AppSettings.TestDataDirectory;
            bool wasPrivate = AppSettings.PrivateSession;
            var responder = ThemedDialog.TestResponder;
            var previous = ReaderApp.Settings;
            MainWindow window = null;
            try
            {
                AppSettings.TestDataDirectory = Directory.CreateDirectory(Path.Combine(folder, "data")).FullName;
                AppSettings.PrivateSession = false;
                ReaderApp.InitializeForTests(new AppSettings { View = ViewMode.Split, ReopenTabs = false, SidebarVisible = false });
                ThemedDialog.TestResponder = AuditResponder;
                AnnotationStores(folder);
                const string article = "重复 EPR 选取 EPR 信号\r\n\r\n需要核实的段落\r\n\r\n末段内容";
                string path = WriteText(folder, "读书记录.md", article);
                string other = WriteText(folder, "第二篇.md", "跨篇摘录内容");
                window = new MainWindow(path, null, false);
                window.AnnotationPanelChecks(AssertAnnotation);
                window.AnnotationExportChecks(other, folder, AssertAnnotation);
                Check("审阅、重定位和导出未写正文、未添加撤销记录", File.ReadAllText(path) == article &&
                    !window.IsDirtyForTest && !window.SourceBoxForTest.CanUndo && File.ReadAllText(other) == "跨篇摘录内容");
                CloseQuietly(window);
                byte[] store = File.ReadAllBytes(ReviewMarks.StorePath(path));
                AppSettings.PrivateSession = true;
                window = new MainWindow(path, null, false);
                window.AnnotationPrivateChecks(AssertAnnotation);
                Check("临时批注和显式汇总预览均不修改常规标记库", store.SequenceEqual(File.ReadAllBytes(ReviewMarks.StorePath(path))));
            }
            finally
            {
                CloseQuietly(window);
                AppSettings.PrivateSession = wasPrivate;
                AppSettings.TestDataDirectory = profile;
                ThemedDialog.TestResponder = responder;
                ReaderApp.InitializeForTests(previous);
            }
        }

        private static void AssertAnnotation(string name, bool ok) { Check(name, ok); }

        private static void AnnotationStores(string folder)
        {
            string path = WriteText(folder, "旧版.md", "原文示例");
            var note = new ReviewMark { Anchor = new LineReferenceIndex("原文示例", null).Capture(0), Note = "旧版批注" };
            string legacy = ReviewMarks.LegacyStorePath(path), current = ReviewMarks.StorePath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(legacy));
            File.WriteAllText(legacy, "\nModuMarks 1\n\n" + note.Serialize() + "\n", new UTF8Encoding(true));
            byte[] before = File.ReadAllBytes(legacy);
            var original = ReviewMarks.Load(path).Single();
            Check("旧库只读打开，首次编辑前无新版文件", original.Hue == ReviewHue.Amber && !original.Underline &&
                original.Note == "旧版批注" && !File.Exists(current));
            var changed = ReviewMark.Read(original.Serialize());
            changed.Hue = ReviewHue.Blue;
            changed.Underline = true;
            bool blocked = false;
            using (new FileStream(legacy + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                try { ReviewMarks.Save(path, original, changed); } catch (IOException) { blocked = true; }
            Check("旧版正在写时不抢先复制，旧库仍逐字节一致", blocked && !File.Exists(current) && before.SequenceEqual(File.ReadAllBytes(legacy)));
            ReviewMarks.Save(path, original, changed);
            Check("首次添加样式生成独立新版库，旧版可回退", before.SequenceEqual(File.ReadAllBytes(legacy)) &&
                ReviewMarks.Load(path).Single().Serialize() == changed.Serialize() && File.ReadAllText(current).StartsWith("ModuMarks 2"));
            blocked = false;
            try { ReviewMarks.Save(path, original); } catch (IOException) { blocked = true; }
            Check("并发修改仅颜色或线型也阻止旧窗口覆盖", blocked && ReviewMarks.Load(path).Single().Underline);
            var styles = new List<ReviewMark>();
            foreach (ReviewHue hue in Enum.GetValues(typeof(ReviewHue)))
                foreach (bool underline in new[] { true, false })
                    styles.Add(new ReviewMark { Hue = hue, Underline = underline, Anchor = original.Anchor, Note = "✓\n🧪\t" });
            ReviewMarks.Save(path, changed, styles.ToArray());
            Check("五色高亮和下划线共十种组合无损持久化",
                ReviewMarks.Load(path).Select(m => m.Serialize()).SequenceEqual(styles.Select(m => m.Serialize())));
            foreach (var mark in styles) ReviewMarks.Save(path, mark);
            Check("删空新版库后不重新导入旧批注", ReviewMarks.Load(path).Count == 0 && before.SequenceEqual(File.ReadAllBytes(legacy)));
            var invalid = new ReviewMark { Anchor = note.Anchor, Note = new string('长', 8193) };
            blocked = false;
            try { ReviewMarks.Save(path, null, invalid); } catch (InvalidDataException) { blocked = true; }
            Check("超过可读取长度的批注拒绝写入", blocked && ReviewMarks.Load(path).Count == 0);
            File.WriteAllText(current, "ModuMarks 2\r\n" + original.Serialize() + "\tU9");
            byte[] damaged = File.ReadAllBytes(current);
            blocked = false;
            try { ReviewMarks.Save(path, null, changed); } catch (InvalidDataException) { blocked = true; }
            Check("新版样式损坏时既不回落旧库也不覆盖", blocked && damaged.SequenceEqual(File.ReadAllBytes(current)));
            string backup = ReviewMarks.BackupAndRebuild(path);
            Check("修复只备份损坏的新版副本，旧库保留", damaged.SequenceEqual(File.ReadAllBytes(backup)) &&
                ReviewMarks.Load(path).Count == 0 && before.SequenceEqual(File.ReadAllBytes(legacy)));
            string badPath = WriteText(folder, "旧版损坏.md", "样例正文");
            File.WriteAllText(ReviewMarks.LegacyStorePath(badPath), "bad");
            string oldBackup = ReviewMarks.BackupAndRebuild(badPath);
            Check("旧库损坏时保留原件并另备份，新版单独重建", File.ReadAllText(oldBackup) == "bad" &&
                File.ReadAllText(ReviewMarks.LegacyStorePath(badPath)) == "bad" && File.Exists(ReviewMarks.StorePath(badPath)));
            string injection = "~~~\r\n![外链](https://invalid.example/image)\n~~~~\n<script>sample</script>";
            var summary = new ReviewSummary();
            var hostile = new ReviewMark { Line = -1, Note = injection, Quote = "~~\n[[样例]]", Anchor = note.Anchor };
            var entry = new ReviewEntry(hostile, hostile.Quote);
            summary.Append("读书.md", new[] { entry }, true, true);
            string md = summary.Markdown();
            Check("待定位条目保留摘录，嵌入围栏与链接仅作为文字展示", entry.Matches(ReviewFilter.Missing, null, "样例") &&
                md.Contains("待定位") && md.Contains("[[样例]]") && Blocks(md).Count(b => b.Kind == BlockKind.CodeBlock) == 3 &&
                Blocks(md).Any(b => b.Kind == BlockKind.CodeBlock && b.RawText.Contains("![外链]") && b.RawText.Contains("<script>")));
            Check("导出预览拒绝空筛选", !TryEmptySummary());
            string oversized = Path.Combine(folder, "过大的汇总.md");
            blocked = false;
            try
            {
                ReviewSummary.Save(ReviewSummary.NewTarget(oversized, new string[0]),
                    new string('文', TextFileCodec.MaxDocumentBytes / 3 + 1));
            }
            catch (IOException) { blocked = true; }
            Check("汇总按 UTF-8 字节数校验可重开上限，超限不写入", blocked && !File.Exists(oversized));
        }

        private static bool TryEmptySummary()
        {
            try { new ReviewSummary().Markdown(); return true; }
            catch (InvalidOperationException) { return false; }
        }
    }
}

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private void AnnotationLayout(double width)
        {
            var element = (FrameworkElement)Host.Content;
            var size = new Size(width, 680);
            element.Measure(size);
            element.Arrange(new Rect(size));
            element.UpdateLayout();
            Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            element.UpdateLayout();
        }

        private static IEnumerable<T> AnnotationControls<T>(DependencyObject item) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(item); i++)
            {
                var next = VisualTreeHelper.GetChild(item, i);
                if (next is T) yield return (T)next;
                foreach (var descendant in AnnotationControls<T>(next)) yield return descendant;
            }
        }

        internal void AnnotationPanelChecks(Action<string, bool> check)
        {
            AnnotationLayout(1360);
            var menu = ReviewMenu().Items.OfType<MenuItem>().ToList();
            var panel = menu.Single(item => item.InputGestureText == "Ctrl+Shift+M");
            var underline = menu.Single(item => (string)item.Header == "快速下划线");
            var highlight = menu.Single(item => (string)item.Header == "快速高亮");
            check("审阅菜单列出面板、段落、五色双样式和汇总入口", panel.IsEnabled && underline.Items.Count == 5 && highlight.Items.Count == 5 &&
                menu.Any(item => (string)item.Header == "添加段落批注…") && menu.Any(item => (string)item.Header == "导出批注汇总…"));
            source.Select(source.Text.LastIndexOf("EPR", StringComparison.Ordinal), 3);
            lastFocusWasPreview = false;
            ((MenuItem)underline.Items[(int)ReviewHue.Blue]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var underlined = reviewMarks.Single();
            check("快速下划线命令标记源码中第二处同名选区", underlined.Underline && underlined.Hue == ReviewHue.Blue &&
                underlined.Quote == "EPR" && underlined.Occurrence == 1 && !IsDirty);
            foreach (bool editor in new[] { true, false })
            {
                var drawing = new DrawingGroup();
                using (var dc = drawing.Open()) PaintReviewQuote(dc, editor, underlined, Brushes.Blue);
                check((editor ? "源码" : "预览") + "绘制真实细下划线，不覆盖整段", !drawing.Bounds.IsEmpty &&
                    drawing.Bounds.Width > 4 && drawing.Bounds.Height > 0 && drawing.Bounds.Height <= 2.1);
            }
            var range = ReviewQuoteRange(ParagraphForLine(0) as Paragraph, underlined);
            preview.Selection.Select(range.Start, range.End);
            lastFocusWasPreview = true;
            ((MenuItem)highlight.Items[(int)ReviewHue.Green]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            check("预览实际选区能添加另一颜色的高亮", reviewMarks.Count == 2 && reviewMarks.Exists(m =>
                !m.Underline && m.Hue == ReviewHue.Green && m.Occurrence == 1 && m.Quote == "EPR"));
            lastFocusWasPreview = false;
            source.Select(source.Text.IndexOf("需要", StringComparison.Ordinal), 0);
            ReviewMakeMark(true);
            var annotation = ReviewAtCursor(false);
            bool saved = false;
            var editorWindow = ReviewPrepareEditor(Host, annotation, null, delegate { saved = true; });
            var options = editorWindow.Layout.Children.OfType<DockPanel>().SelectMany(p => p.Children.OfType<UniformGrid>()).ToArray();
            ((RadioButton)options[0].Children[1]).IsChecked = true;
            ((RadioButton)options[1].Children[(int)ReviewHue.Violet]).IsChecked = true;
            var input = editorWindow.Layout.Children.OfType<TextBox>().Single();
            var submit = editorWindow.Actions.Children.OfType<Button>().Single(b => b.IsDefault);
            input.Text = "PET 需要复核";
            using (new FileStream(ReviewMarks.StorePath(currentPath) + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check("彩色段落批注写失败时保留样式和输入", !saved && input.Text == "PET 需要复核" && annotation.Underline &&
                annotation.Hue == ReviewHue.Violet && reviewMarks.Count == 3);
            submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check("在同一编辑器重试仅写一次且保留样式", saved && reviewMarks.Count == 4 &&
                ReviewMarks.Load(currentPath).Single(m => m.Id == annotation.Id).Serialize() == annotation.Serialize());
            panel.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            AnnotationLayout(1360);
            var list = FindVisualChild<ReviewList>(reviewPanel);
            check("面板按标签停靠，实际列表可见并使用虚拟化", reviewPanel.ActualWidth >= 300 && contentGrid.Margin.Right == reviewPanel.Width &&
                list.Items.Count == 4 && VirtualizingPanel.GetIsVirtualizing(list) && list.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem);
            reviewPanel.Search.Text = "pet";
            reviewPanel.Kind = ReviewFilter.Paragraph;
            reviewPanel.Hue = ReviewHue.Violet;
            reviewPanel.Filter();
            check("段落、颜色与大小写无关搜索可组合", list.Items.Count == 1 && ((ReviewEntry)list.Items[0]).Mark.Id == annotation.Id);
            reviewPanel.Hue = ReviewHue.Red;
            reviewPanel.Filter();
            check("无匹配项目时停用跳转", list.Items.Count == 0 && !AnnotationControls<Button>(reviewPanel).Single(b => (string)b.Content == "跳转").IsEnabled);
            reviewPanel.Search.Clear();
            reviewPanel.Hue = null;
            reviewPanel.Kind = ReviewFilter.Underline;
            reviewPanel.Filter();
            check("下划线筛选同时包含纯样式和文字批注", list.Items.Count == 2);
            reviewPanel.Kind = ReviewFilter.Note;
            reviewPanel.Filter();
            source.Select(source.Text.IndexOf("末段", StringComparison.Ordinal), 0);
            AnnotationControls<Button>(reviewPanel).Single(b => (string)b.Content == "重定位").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var moved = ReviewMarks.Load(currentPath).Single(m => m.Id == annotation.Id);
            check("从面板重新定位后保留原批注、线型与颜色", moved.Anchor.Line == 4 && moved.Note == annotation.Note &&
                moved.Underline && moved.Hue == ReviewHue.Violet);
            AnnotationLayout(720);
            check("窄窗不再从正文宽度扣除面板", contentGrid.Margin.Right == 0);
            AnnotationControls<Button>(reviewPanel).Single(b => (string)b.Content == "跳转").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check("窄窗跳转后面板收起，选中标记保持正确", reviewPanel == null && reviewSelectedMark == annotation.Id);
            AnnotationLayout(1280);
        }

        private static string AnnotationPreview(MainWindow page, bool filtered, bool all, bool omitDetails)
        {
            string value = null;
            var options = page.ReviewExportOptions(page.Host.tabs.ToList(), filtered,
                delegate(Window window, string text) { value = text; return false; });
            try
            {
                var checks = ((StackPanel)options.Layout.Children.OfType<ScrollViewer>().Single().Content).Children.OfType<CheckBox>();
                if (all) foreach (var check in checks) check.IsChecked = true;
                if (omitDetails)
                    foreach (var check in options.Layout.Children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<CheckBox>()))
                        check.IsChecked = false;
                options.Actions.Children.OfType<Button>().Single(b => b.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return value;
            }
            finally { options.Close(); }
        }

        internal void AnnotationExportChecks(string other, string folder, Action<string, bool> check)
        {
            OpenStartupTab(other);
            var second = Host.activeTab;
            second.lastFocusWasPreview = false;
            second.source.Select(0, 4);
            second.ReviewNoteForTest("第二篇标记");
            Host.ActivateTab(this);
            AnnotationLayout(1280);
            ReviewManageMarks();
            reviewPanel.Search.Text = "pet";
            string single = AnnotationPreview(this, false, false, false);
            check("汇总默认只勾选当前标签，菜单导出独立于面板筛选", single != null && single.Contains("1 篇文档 · 4 条标记") &&
                !single.Contains("第二篇") && single.Contains("EPR") && single.Contains("PET"));
            string all = AnnotationPreview(this, false, true, false);
            check("明确勾选后可跨标签汇总，自动省略目录", all != null && all.Contains("2 篇文档 · 5 条标记") &&
                all.Contains("第二篇标记") && all.Contains("跨篇摘录") && !all.Contains(folder));
            string selected = AnnotationPreview(this, true, true, true);
            check("面板汇总按筛选结果导出，可同时隐藏文件名和摘要", selected != null && selected.Contains("1 篇文档 · 1 条标记") &&
                !selected.Contains("读书记录") && !selected.Contains("末段") && !selected.Contains("第二篇") && selected.Contains("PET"));
            string target = Path.Combine(folder, "汇总.md");
            ReviewSummary.Save(ReviewSummary.NewTarget(target, ReviewOpenDocuments()), all);
            check("原子写入的 UTF-8 汇总与预览完全一致", File.ReadAllText(target) == all);
            int rejected = 0;
            foreach (string path in new[] { currentPath, other, target, Path.Combine(folder, "汇总.html") })
                try { ReviewSummary.NewTarget(path, ReviewOpenDocuments()); } catch (IOException) { rejected++; }
            check("汇总拒绝当前原文、背景标签、既有文件及错误扩展名", rejected == 4);
            string race = Path.Combine(folder, "被占用.md");
            var snapshot = ReviewSummary.NewTarget(race, ReviewOpenDocuments());
            File.WriteAllText(race, "先创建的内容");
            bool stopped = false;
            try { ReviewSummary.Save(snapshot, selected); } catch (IOException) { stopped = true; }
            check("导出途中同名文件出现则拒绝覆盖", stopped && File.ReadAllText(race) == "先创建的内容");
            ReviewClosePanel(false);
        }

        internal void AnnotationPrivateChecks(Action<string, bool> check)
        {
            source.Select(0, 2);
            lastFocusWasPreview = false;
            bool saved = ReviewNoteForTest("仅在此标签保留");
            string summary = AnnotationPreview(this, false, false, false);
            check("临时会话仅预览临时批注，默认关闭文件名与摘录", saved && reviewMarks.Count == 1 &&
                summary != null && summary.Contains("仅在此标签保留") && !summary.Contains("读书记录") && !summary.Contains("重复") && !summary.Contains("PET"));
        }
    }
}
