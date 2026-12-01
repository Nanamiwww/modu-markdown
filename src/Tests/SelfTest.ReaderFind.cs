using System;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void ReaderFindChecks(string temp)
        {
            StringBuilder text = new StringBuilder("[label](hidden-target.md)\n\n`inline code` and **cross**ing\n\n");
            for (int i = 0; i < 5100; i++) text.Append("x ");
            string file = WriteText(temp, "reader-find.md", text.ToString());
            ViewMode original = ReaderApp.Settings.View;
            MainWindow window = null;
            try
            {
                ReaderApp.Settings.View = ViewMode.Source;
                window = new MainWindow(file, null, false);
                window.ShowFindForTest("hidden-target");
                Check("源码查找能定位链接目标", window.FindCountForTest == "1 / 1");
                window.SetViewMode(ViewMode.Preview);
                Check("查找条打开时切换到预览，立即更新查找范围", window.FindCountForTest == "无结果");
                FlowDocument document = window.PreviewDocumentForTest;
                Paragraph paragraph = (Paragraph)document.Blocks.FirstBlock.NextBlock;
                Run code = (Run)paragraph.Inlines.FirstInline;
                object background = code.ReadLocalValue(TextElement.BackgroundProperty);
                window.SetFindTextForTest("inline");
                window.SetFindTextForTest("inline code");
                FrameworkElement root = (FrameworkElement)window.Content;
                Size viewport = new Size(1024, 620);
                root.Measure(viewport);
                root.Arrange(new Rect(viewport));
                root.UpdateLayout();
                Rect bounds = window.FindHighlightDrawingForTest().Bounds;
                Rect expected = Rect.Union(code.ContentStart.GetCharacterRect(LogicalDirection.Forward),
                    code.ContentEnd.GetCharacterRect(LogicalDirection.Backward));
                Check("预览查找在匹配文字上方绘制实际高亮", !bounds.IsEmpty && bounds.Width > 0 &&
                    Math.Abs(bounds.Left - expected.Left) < 1 && Math.Abs(bounds.Width - expected.Width) < 1);
                window.CloseFindForTest();
                Check("更新和关闭预览查找保留文档、原始代码 Run 和背景",
                    Object.ReferenceEquals(document, window.PreviewDocumentForTest) &&
                    Object.ReferenceEquals(paragraph.Inlines.FirstInline, code) &&
                    Object.ReferenceEquals(code.ReadLocalValue(TextElement.BackgroundProperty), background) &&
                    window.FindHighlightDrawingForTest().Bounds.IsEmpty);
                window.ShowFindForTest("crossing");
                Check("跨越粗体边界的预览文字可查找", window.FindCountForTest == "1 / 1");
                window.SetFindTextForTest("x");
                // Go to the end from a fresh document whose first occurrence is in the visible portion.
                window.StepFindForTest(-1);
                Check("预览向前循环可到第 5100 个匹配", window.FindCountForTest == "5100 / 5100");
                window.RenderForTest();
                window.StepFindForTest(1);
                Check("重新渲染同一文档后保留当前匹配序号", window.FindCountForTest == "1 / 5100");
                window.SetViewMode(ViewMode.Source);
                window.SourceBoxForTest.Select(0, 0);
                window.SetFindTextForTest("");
                window.SetFindTextForTest("x");
                window.StepFindForTest(-1);
                Check("源码向前循环选中第 5100 个匹配",
                    window.FindCountForTest == "5100 / 5100" &&
                    window.SourceBoxForTest.SelectionStart == window.SourceBoxForTest.Text.LastIndexOf('x'));
                window.StepFindForTest(1);
                Check("从文末继续查找回到首个匹配", window.FindCountForTest == "1 / 5100");
                string next = WriteText(temp, "reader-find-next.md", "new content");
                window.SetViewMode(ViewMode.Preview);
                window.LoadFileForTest(next);
                window.StepFindForTest(1);
                Check("重新打开文档时不保留旧预览索引与命中", window.FindCountForTest == "无结果");
                window.SetFindTextForTest("new content");
                Check("新文档的预览可以立即定位", window.FindCountForTest == "1 / 1");
                window.SetViewMode(ViewMode.Source);
                window.SetFindTextForTest("needle");
                string needles = WriteText(temp, "reader-find-two.md", "a needle, another needle.");
                window.LoadFileForTest(needles);
                DispatcherFrame frame = new DispatcherFrame();
                DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle);
                timer.Interval = TimeSpan.FromMilliseconds(350);
                timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
                timer.Start();
                Dispatcher.PushFrame(frame);
                Check("切换文档后异步统计与源码实际选区一致", window.FindCountForTest == "1 / 2" &&
                    window.SourceBoxForTest.SelectedText == "needle" && window.SourceBoxForTest.SelectionStart == 2);
                window.StepFindForTest(1);
                Check("选中首个匹配后 F3 定位下一个", window.FindCountForTest == "2 / 2" &&
                    window.SourceBoxForTest.SelectionStart == window.SourceBoxForTest.Text.LastIndexOf("needle", StringComparison.Ordinal));
                window.LoadFileForTest(needles);
                window.StepFindForTest(1);
                Check("异步刷新前立即按 F3 仍能定位首个匹配", window.FindCountForTest == "1 / 2" &&
                    window.SourceBoxForTest.SelectionStart == 2);
                CheckFindInTallRow(window, temp);
            }
            finally
            {
                CloseQuietly(window);
                ReaderApp.Settings.View = original;
            }
        }

        private static void CheckFindInTallRow(MainWindow window, string temp)
        {
            StringBuilder markdown = new StringBuilder("| Left | Right |\n| --- | --- |\n| ");
            for (int i = 0; i < 500; i++) markdown.Append("word ");
            markdown.Append("**find** | **find** |\n\nEnd.");
            window.LoadFileForTest(WriteText(temp, "reader-tall-row.md", markdown.ToString()));
            window.SetViewMode(ViewMode.Preview);
            FlowDocumentScrollViewer preview = LayoutReadingWindow(window);
            ScrollViewer scroll = MainWindow.FindVisualChild<ScrollViewer>(preview);
            scroll.ScrollToTop();
            preview.UpdateLayout();
            window.SetFindTextForTest("find");
            preview.UpdateLayout();
            Table table = (Table)preview.Document.Blocks.FirstBlock;
            TableRow row = table.RowGroups[0].Rows[1];
            Inline left = ((Paragraph)row.Cells[0].Blocks.FirstBlock).Inlines.LastInline;
            Inline right = ((Paragraph)row.Cells[1].Blocks.FirstBlock).Inlines.LastInline;
            Rect rightStart = right.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            Rect bounds = window.FindHighlightDrawingForTest().Bounds;
            Check("表格左格末尾在屏幕下方时，可见的右格顶部仍高亮并优先选中",
                left.ContentStart.GetCharacterRect(LogicalDirection.Forward).Top > preview.ActualHeight &&
                window.FindCountForTest == "2 / 2" && !bounds.IsEmpty && Math.Abs(bounds.Left - rightStart.Left) < 1);
            scroll.ScrollToBottom();
            preview.UpdateLayout();
            Rect leftStart = left.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            bounds = window.FindHighlightDrawingForTest().Bounds;
            Check("滚到同一行底部时，可见的左格末尾仍然高亮",
                right.ContentStart.GetCharacterRect(LogicalDirection.Forward).Bottom < 0 &&
                !bounds.IsEmpty && Math.Abs(bounds.Left - leftStart.Left) < 1);
        }
    }
}
