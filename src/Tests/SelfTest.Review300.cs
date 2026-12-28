using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal ReviewDiff ReviewDiffForTest { get { return reviewDiff; } }
        internal List<ReviewMark> ReviewMarksForTest { get { return reviewMarks; } }
        internal void FreezeForTest() { ReviewToggleFreeze(); }
        internal void TailForTest() { ReviewToggleTail(); }
        internal void StepReviewForTest(int direction) { ReviewStep(direction); }
        internal void ReviewBackForTest() { NavigateBack(); }
        internal bool ReviewVisitForTest(string path) { return NavigateToFile(path, null, true); }
        internal void ReviewBookmarkForTest() { ReviewMakeMark(true); }
        internal void ReviewNextMarkForTest() { ReviewNextMark(1); }
        internal bool ReviewNoteForTest(string text)
        {
            ReviewSyncMarks();
            ReviewMark mark = ReviewAtCursor(false);
            if (mark == null) return false;
            mark.Note = text;
            return ReviewChangeMark(Host, null, mark);
        }
        internal bool ReviewInfoForTest(string label, bool click)
        {
            foreach (Button button in infoActions.Children)
                if (button.Content as string == label)
                {
                    if (click) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return true;
                }
            return false;
        }
        internal Rect ReviewBoundsForTest(bool editor)
        {
            DrawingGroup group = new DrawingGroup();
            using (var dc = group.Open()) PaintReview(dc, editor);
            return group.Bounds;
        }
    }
}

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Review300Checks(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, "review300")).FullName;
            ReviewDiffChecks();
            ReviewMarkChecks(folder);
            ReviewWindowChecks(folder);
        }

        private static bool ReviewReconstructs(ReviewDiff diff)
        {
            int a = 0, b = 0;
            foreach (ReviewChange h in diff.Changes)
            {
                if (h.Left < a || h.Right < b || h.Left - a != h.Right - b || h.LeftCount + h.RightCount <= 0) return false;
                while (a < h.Left) if (diff.Left[a++] != diff.Right[b++]) return false;
                a += h.LeftCount; b += h.RightCount;
            }
            if (diff.Left.Length - a != diff.Right.Length - b) return false;
            while (a < diff.Left.Length) if (diff.Left[a++] != diff.Right[b++]) return false;
            return true;
        }

        private static void ReviewDiffChecks()
        {
            ReviewDiff mixed = new ReviewDiff("A\nB\nC\nD\nE\nF", "序\nA\nB*\nC\nE\nF");
            Check("逐处识别新增、修改、删除并给出对齐行号", mixed.Changes.Count == 3 &&
                mixed.Changes[0].Kind == ReviewKind.Added && mixed.Changes[1].Kind == ReviewKind.Changed &&
                mixed.Changes[2].Kind == ReviewKind.Removed && mixed.Changes[2].Row == 4 &&
                mixed.MapLine(0) == 1 && mixed.MapLine(4) == 4 && ReviewReconstructs(mixed));
            Check("忽略换行风格，保留空行与空文档边界", new ReviewDiff("一\r\n二", "一\n二").Changes.Count == 0 &&
                new ReviewDiff("", "一").Added == 1 && new ReviewDiff("一", "").Removed == 1 && new ReviewDiff("一", "一\n").Added == 1);
            var longText = new StringBuilder();
            for (int i = 0; i < 2400; i++) longText.Append("section-").Append(i).AppendLine();
            var large = new ReviewDiff("旧\n" + longText + "旧尾", "新\n" + longText + "新尾");
            Check("长文使用共有行拆分，开头和末尾保持为两处变更", large.Changes.Count == 2 && ReviewReconstructs(large));
            var repeat = new ReviewDiff(new string('a', 1200).Replace("a", "原\n"), new string('b', 1200).Replace("b", "新\n"));
            Check("大段重复文字有界合并且无丢行", repeat.Grouped && repeat.Changes.Count == 1 && ReviewReconstructs(repeat));
            bool good = true;
            Random random = new Random(3100);
            for (int k = 0; k < 180; k++)
            {
                string[] a = new string[random.Next(1, 40)], b = new string[random.Next(1, 40)];
                for (int i = 0; i < a.Length; i++) a[i] = random.Next(7).ToString();
                for (int i = 0; i < b.Length; i++) b[i] = random.Next(7).ToString();
                if (!ReviewReconstructs(new ReviewDiff(String.Join("\n", a), String.Join("\n", b)))) good = false;
            }
            Check("180 组重复行与混合编辑的左右区间均能还原", good);
            ReviewComparison comparison = new ReviewComparison(null, mixed, "原版", "当前版", -1);
            try
            {
                var content = (FrameworkElement)comparison.Content;
                content.Measure(new Size(920, 530)); content.Arrange(new Rect(0, 0, 920, 530)); content.UpdateLayout();
                ListBox list = MainWindow.FindVisualChild<ListBox>(content);
                Check("并排列表按对应行虚拟化，删除及新增行均有独立位置", list != null && list.Items.Count == 7 &&
                    list.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem && VirtualizingPanel.GetIsVirtualizing(list));
            }
            finally { comparison.Close(); }
        }

        private static void ReviewMarkChecks(string folder)
        {
            const string old = "# 标题甲\n相同段落\n\n# 标题乙\n前一段\n\n相同段落\n后一段";
            string moved = "开头\n\n" + old.Replace("前一段", "插入\n前一段");
            var index = new LineReferenceIndex(old, MarkdownParser.Parse(old));
            LineReference anchor = index.Capture(6);
            var next = new LineReferenceIndex(moved, MarkdownParser.Parse(moved));
            Check("利用标题和邻接段落区分重复文字", next.Find(LineReference.Read(anchor.Serialize())) == 9);
            Check("段落已消失时不按旧行号把批注贴到别处", new LineReferenceIndex("完全不同", null).Find(anchor) < 0);
            string path = WriteText(folder, "marks.md", old);
            var note = new ReviewMark { Anchor = anchor, Quote = "段落", Note = "重要\t段落\n第二行 ✓" };
            var bookmark = new ReviewMark { Anchor = index.Capture(1), Bookmark = true };
            ReviewMarks.Save(path, null, note);
            var concurrent = ReviewMarks.Load(path)[0];
            ReviewMarks.Save(path, null, bookmark);
            var changed = ReviewMark.Read(note.Serialize());
            changed.Note += " 修订";
            var all = ReviewMarks.Save(path, note, changed);
            Check("跨窗口合并书签，制表符、换行和中文批注可往返", all.Count == 2 && all.Exists(m => m.Id == changed.Id && m.Note == changed.Note));
            bool rejected = false;
            try { ReviewMarks.Save(path, concurrent); } catch (IOException) { rejected = true; }
            Check("旧窗口不能覆盖另一窗口先保存的同一条批注", rejected && ReviewMarks.Load(path).Count == 2);
            Check("删除书签保留另一条批注且原文未改变", ReviewMarks.Save(path, bookmark).Count == 1 && File.ReadAllText(path) == old);
            string broken = ReviewMarks.StorePath(path);
            File.WriteAllText(broken, "invalid metadata");
            bool refused = false;
            try { ReviewMarks.Save(path, null, bookmark); } catch (InvalidDataException) { refused = true; }
            Check("损坏的批注库保留原有字节，拒绝用空集合覆盖", refused && File.ReadAllText(broken) == "invalid metadata");
        }

        private static void ReviewWindowChecks(string folder)
        {
            StringBuilder content = new StringBuilder();
            for (int i = 0; i < 140; i++) content.Append("段落 ").Append(i).Append(" 的文字。\n\n");
            string original = content.ToString();
            string path = WriteText(folder, "article.md", original);
            string other = WriteText(folder, "other.md", "其他文件");
            MainWindow window = null;
            var originalView = ReaderApp.Settings.View;
            bool ephemeral = AppSettings.PrivateSession;
            var responder = ThemedDialog.TestResponder;
            try
            {
                ThemedDialog.TestResponder = AuditResponder;
                ReaderApp.Settings.View = ViewMode.Preview;
                window = new MainWindow(path, null, false);
                var preview = LayoutReadingWindow(window);
                ScrollViewer scroll = MainWindow.FindVisualChild<ScrollViewer>(preview);
                const string middle = "段落 66 的文字。";
                PreviewScrolling.ScrollToTop(scroll, FindReadingHeading(preview.Document, middle), 14);
                LayoutReadingWindow(window);
                double top = PreviewScrolling.ViewTop(FindReadingHeading(preview.Document, middle));
                string revised = "在前面插入的内容。\n\n" + original.Replace("段落 92 的文字。", "九十二段改写。");
                File.WriteAllText(path, revised);
                window.CheckDiskStateForTest();
                preview = LayoutReadingWindow(window);
                Check("无标题文档在前文增删后自动刷新仍锚定同一段", Math.Abs(top - PreviewScrolling.ViewTop(FindReadingHeading(preview.Document, middle))) < 5);
                Check("刷新产生独立变更记录且文档保持已保存状态", window.ReviewDiffForTest != null &&
                    window.ReviewDiffForTest.Changes.Count == 2 && !window.IsDirtyForTest);
                window.StepReviewForTest(1); LayoutReadingWindow(window);
                double changedTop = PreviewScrolling.ViewTop(FindReadingHeading(preview.Document, "在前面插入的内容。"));
                Check("变更导航定位到首处，预览高亮层具有可见区域", changedTop >= 0 && changedTop < 32 && !window.ReviewBoundsForTest(false).IsEmpty);
                window.ReviewBackForTest(); preview = LayoutReadingWindow(window);
                Check("同篇历史回退恢复精确段落", Math.Abs(top - PreviewScrolling.ViewTop(FindReadingHeading(preview.Document, middle))) < 5);
                window.ReviewVisitForTest(other);
                LayoutReadingWindow(window);
                revised = "又插入一段。\n\n" + revised;
                File.WriteAllText(path, revised);
                window.ReviewBackForTest(); preview = LayoutReadingWindow(window);
                Check("跨篇历史回退按内容恢复位置", window.CurrentPath == path && Math.Abs(top - PreviewScrolling.ViewTop(FindReadingHeading(preview.Document, middle))) < 5);
                window.OpenStartupTab(other);
                LayoutReadingWindow(window);
                revised = "后台插入一段。\n\n" + revised;
                File.WriteAllText(path, revised);
                window.CheckDiskStateForTest();
                LayoutReadingWindow(window);
                window.OpenStartupTab(path);
                preview = LayoutReadingWindow(window);
                Check("后台标签收到自动刷新，切回后恢复原段落", Math.Abs(top - PreviewScrolling.ViewTop(FindReadingHeading(preview.Document, middle))) < 5);
                string coldPath = WriteText(folder, "cold.md", original);
                new ReadingPosition { Paragraph = new LineReferenceIndex(original, null).Capture(132), ParagraphTop = 16 }.Save(coldPath);
                window.OpenStartupTab(coldPath);
                window.OpenStartupTab(path);
                LayoutReadingWindow(window);
                window.OpenStartupTab(coldPath);
                LayoutReadingWindow(window);
                double restored = PreviewScrolling.ViewTop(FindReadingHeading(window.ActiveTabForTest.PreviewDocumentForTest, middle));
                Check("批量打开后，未曾布局的隐藏标签也能在首次显示时恢复原段落", Math.Abs(restored - 16) < 5);
                window.OpenStartupTab(path);
                LayoutReadingWindow(window);
                window.FreezeForTest();
                File.WriteAllText(path, revised + "末尾 1\n\n");
                window.CheckDiskStateForTest();
                Check("冻结挡住磁盘更新，保留当前版本并可对比", !window.SourceBoxForTest.Text.Contains("末尾 1") &&
                    window.InfoBarVisibleForTest && window.ReviewInfoForTest("并排对比", false));
                window.ReloadForTest(); LayoutReadingWindow(window);
                File.WriteAllText(path, revised + "末尾 2\n\n");
                window.CheckDiskStateForTest();
                Check("冻结期间可以手动刷新一次，后续外部更新仍然冻结", window.SourceBoxForTest.Text.Contains("末尾 1"));
                window.TailForTest(); window.FreezeForTest(); preview = LayoutReadingWindow(window);
                scroll = MainWindow.FindVisualChild<ScrollViewer>(preview);
                Check("恢复自动刷新时按设置跟随文末", window.SourceBoxForTest.Text.Contains("末尾 2") && scroll.ScrollableHeight > 0 &&
                    Math.Abs(scroll.ScrollableHeight - scroll.VerticalOffset) < 3);
                window.TailForTest();
                window.SourceBoxForTest.AppendText("本地未保存");
                File.WriteAllText(path, "磁盘另一个版本");
                window.CheckDiskStateForTest();
                Check("两版都改时可以对比和另存，未覆盖编辑区", window.ReviewInfoForTest("并排对比", false) &&
                    window.ReviewInfoForTest("另存为…", false) && window.SourceBoxForTest.Text.Contains("本地未保存"));
                window.ReviewInfoForTest("保留我的版本", true);
                ThemedDialog.TestLog.Clear();
                Check("保留本地版本后，保存前仍要求确认覆盖", !window.SaveForTest() && ThemedDialog.TestLog.Contains("磁盘上的文件已被修改") &&
                    File.ReadAllText(path) == "磁盘另一个版本");
                CloseQuietly(window); window = null;

                ReaderApp.Settings.View = ViewMode.Source;
                string editorPath = WriteText(folder, "editor.md", original);
                window = new MainWindow(editorPath, null, false);
                LayoutReadingWindow(window);
                TextBox editor = window.SourceBoxForTest;
                int selectionStart = editor.Text.IndexOf("66 的文字", StringComparison.Ordinal);
                editor.Select(selectionStart, 2);
                bool added = window.ReviewNoteForTest("独立批注");
                window.ReviewBookmarkForTest();
                Check("源码选区批注与书签独立保存，Markdown 不变", added && window.ReviewMarksForTest.Count == 2 &&
                    window.ReviewMarksForTest.Exists(m => m.Quote == "66") && !window.IsDirtyForTest && File.ReadAllText(editorPath) == original);
                window.ReviewNextMarkForTest();
                LayoutReadingWindow(window);
                // WPF's line-index API can drift when the editor has an explicit LineHeight.
                // Check the physical location of the text a reader actually sees.
                editor.Select(selectionStart, 2);
                LayoutReadingWindow(window);
                double before = editor.GetRectFromCharacterIndex(selectionStart).Top;
                Check("标记跳转后选区高亮在独立源码覆盖层中显示", before >= 0 && before < editor.ActualHeight && !window.ReviewBoundsForTest(true).IsEmpty);
                File.WriteAllText(editorPath, "一\n\n二\n\n" + original);
                window.CheckDiskStateForTest(); LayoutReadingWindow(window);
                Check("源码自动刷新同步迁移滚动位置、光标选区和独立标记", Math.Abs(editor.GetRectFromCharacterIndex(editor.SelectionStart).Top - before) < 3 &&
                    editor.SelectedText == "66" && window.ReviewMarksForTest.TrueForAll(m => m.Line == 136));
                window.LoadFileForTest(other); LayoutReadingWindow(window);
                Check("切换文件会清理上篇变更与标记", window.ReviewMarksForTest.Count == 0 && window.ReviewDiffForTest == null);
                window.LoadFileForTest(editorPath); LayoutReadingWindow(window);
                Check("重新打开按原段落内容重新定位书签和批注", window.ReviewMarksForTest.Count == 2 && window.ReviewMarksForTest.TrueForAll(m => m.Line == 136));
                window.SetViewMode(ViewMode.Preview);
                LayoutReadingWindow(window);
                window.ReviewNextMarkForTest();
                LayoutReadingWindow(window);
                Check("源码添加的批注在预览模式也能跳转和高亮", !window.ReviewBoundsForTest(false).IsEmpty);
                CloseQuietly(window); window = null;
                string marksPath = ReviewMarks.StorePath(editorPath);
                string previous = File.ReadAllText(marksPath);
                AppSettings.PrivateSession = true;
                ReaderApp.Settings.View = ViewMode.Source;
                window = new MainWindow(editorPath, null, false);
                LayoutReadingWindow(window);
                Check("临时会话不读取常规书签、批注和阅读记录", window.ReviewMarksForTest.Count == 0 && ReadingPosition.Load(editorPath) == null);
                window.ReviewBookmarkForTest();
                File.WriteAllText(editorPath, "新段落\n\n" + File.ReadAllText(editorPath));
                window.CheckDiskStateForTest(); LayoutReadingWindow(window);
                Check("临时书签在同文档刷新后仍在内存且不写入批注库", window.ReviewMarksForTest.Count == 1 &&
                    window.ReviewMarksForTest[0].Line == 2 && File.ReadAllText(marksPath) == previous);
            }
            finally
            {
                CloseQuietly(window);
                AppSettings.PrivateSession = ephemeral;
                ReaderApp.Settings.View = originalView;
                ThemedDialog.TestResponder = responder;
            }
        }
    }
}
