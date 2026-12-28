using System;
using System.IO;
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
        private static void ReadingPositionChecks(string temp)
        {
            string folder = Path.Combine(temp, "positions-check");
            Directory.CreateDirectory(folder);
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < 12; i++)
            {
                text.Append("# Section ").Append(i).Append("\n\n");
                for (int j = 0; j < 16; j++) text.Append("A paragraph of the report.\n\n");
            }
            string path = WriteText(folder, "reading.md", text.ToString());
            string other = WriteText(folder, "other.md", "# Other");
            ViewMode original = ReaderApp.Settings.View;
            ReaderApp.Settings.View = ViewMode.Preview;
            MainWindow window = null;
            try
            {
                window = new MainWindow(path, null, false);
                FlowDocumentScrollViewer preview = LayoutReadingWindow(window);
                ScrollViewer scroll = MainWindow.FindVisualChild<ScrollViewer>(preview);
                var heading = FindReadingHeading(preview.Document, "Section 6");
                PreviewScrolling.ScrollToTop(scroll, heading, 18);
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + 95);
                preview.UpdateLayout();
                LayoutReadingWindow(window);
                double before = PreviewScrolling.ViewTop(heading);
                window.LoadFileForTest(other);
                ReadingPosition mark = ReadingPosition.Load(path);
                Check("离开文档时记录当前章节和节内位置", mark != null && mark.Heading == "section-6" && mark.SectionFraction > 0);

                File.WriteAllText(path, "# New opening\n\n" + new string('x', 300) + "\n\n" + text, Encoding.UTF8);
                window.LoadFileForTest(path);
                preview = LayoutReadingWindow(window);
                double after = PreviewScrolling.ViewTop(FindReadingHeading(preview.Document, "Section 6"));
                Check("前文新增标题后重新打开，恢复到原章节内部", Math.Abs(before - after) < 8);
                new ReadingPosition { Heading = "section-2", SectionFraction = 0.3, DocumentFraction = 0.2 }.Save(path);
                window.Close();
                Check("只恢复位置的旧窗口关闭时保留另一窗口的最新记录", ReadingPosition.Load(path).Heading == "section-2");
                window = new MainWindow(path, null, false, "section-9");
                preview = LayoutReadingWindow(window);
                double linked = PreviewScrolling.ViewTop(FindReadingHeading(preview.Document, "Section 9"));
                Check("新窗口的显式章节链接优先于磁盘记录", Math.Abs(linked - 18 * preview.Zoom / 100.0) < 8);

                ReadingPosition lost = new ReadingPosition { Heading = "renamed", SectionFraction = 0.2, DocumentFraction = 0.65 };
                lost.Save(path);
                window.LoadFileForTest(path);
                preview = LayoutReadingWindow(window);
                scroll = MainWindow.FindVisualChild<ScrollViewer>(preview);
                Check("原章节不存在时按全篇阅读比例恢复", Math.Abs(scroll.VerticalOffset / scroll.ScrollableHeight - 0.65) < 0.03);
                window.LoadFileForTest(path);
                window.LoadFileForTest(other);
                preview = LayoutReadingWindow(window);
                Check("快速切文档不会应用上一份文档的延迟跳转", window.CurrentPath == other && MainWindow.FindVisualChild<ScrollViewer>(preview).VerticalOffset == 0);
                window.Close();
                ReaderApp.Settings.View = ViewMode.Source;
                string sourcePath = WriteText(folder, "source-reading.md", text.ToString());
                window = new MainWindow(sourcePath, null, false);
                LayoutReadingWindow(window);
                TextBox editor = window.SourceBoxForTest;
                int sectionLine = editor.GetLineIndexFromCharacterIndex(editor.Text.IndexOf("# Section 6", StringComparison.Ordinal));
                editor.ScrollToLine(sectionLine + 6);
                LayoutReadingWindow(window);
                // ScrollToLine only guarantees visibility. Align the sample with the top explicitly.
                ScrollViewer editorScroll = MainWindow.FindVisualChild<ScrollViewer>(editor);
                editorScroll.ScrollToVerticalOffset(editorScroll.ScrollableHeight * 0.54);
                LayoutReadingWindow(window);
                // GetFirstVisibleLineIndex assumes the font's default line height. Use
                // the topmost visible character and compare its physical location.
                var visiblePoint = new Point(editor.Padding.Left + 2, editor.Padding.Top + 2);
                int first = editor.GetCharacterIndexFromPoint(visiblePoint, true);
                int oldLength = editor.Text.Length;
                Rect firstRect = first < 0 ? Rect.Empty : editor.GetRectFromCharacterIndex(first);
                window.LoadFileForTest(other);
                ReadingPosition sourceMark = ReadingPosition.Load(sourcePath);
                Check("源码模式记录当前章节", sourceMark != null && !String.IsNullOrEmpty(sourceMark.Heading));
                File.WriteAllText(sourcePath, "# Extra\n\nA new paragraph.\n\n" + text, Encoding.UTF8);
                window.LoadFileForTest(sourcePath);
                LayoutReadingWindow(window);
                int expected = first + editor.Text.Length - oldLength;
                Rect restored = expected < 0 ? Rect.Empty : editor.GetRectFromCharacterIndex(expected);
                Check("源码模式重开后定位到相同段落", first > 0 && expected > first &&
                    !firstRect.IsEmpty && !restored.IsEmpty && Math.Abs(firstRect.Top - restored.Top) <= 2 &&
                    Math.Abs(firstRect.Left - restored.Left) <= 2);
            }
            finally
            {
                if (window != null) window.Close();
                ReaderApp.Settings.View = original;
            }
        }

        private static FlowDocumentScrollViewer LayoutReadingWindow(MainWindow window)
        {
            FrameworkElement content = (FrameworkElement)window.Content;
            Size size = new Size(1024, 620);
            content.Measure(size);
            content.Arrange(new Rect(size));
            content.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            content.UpdateLayout();
            return MainWindow.FindVisualChild<FlowDocumentScrollViewer>(content);
        }

        private static Paragraph FindReadingHeading(FlowDocument doc, string title)
        {
            foreach (System.Windows.Documents.Block block in doc.Blocks)
            {
                Paragraph paragraph = block as Paragraph;
                if (paragraph != null && new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text.Trim() == title) return paragraph;
            }
            throw new InvalidOperationException("未找到标题 " + title);
        }
    }
}
