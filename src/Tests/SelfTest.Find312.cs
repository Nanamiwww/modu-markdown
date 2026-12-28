using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal void FindButton312(string id)
        {
            var firstRow = (StackPanel)((StackPanel)findBar.Child).Children[0];
            foreach (UIElement control in firstRow.Children)
                if (AutomationProperties.GetAutomationId(control) == id)
                {
                    control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return;
                }
            throw new InvalidOperationException(id);
        }

        internal void WaitFind312()
        {
            Func<bool> complete = () => !searching && (findTimer == null || !findTimer.IsEnabled) &&
                !(findInPreview && previewStale && previewFailure == null && findBox.Text.Length > 0 && findBar.Visibility == Visibility.Visible);
            WaitLibraryForTest(complete);
            if (!complete()) throw new TimeoutException("等待查找结果超时");
        }

        internal bool FindBusy312 { get { return searching && findMatches.Count == 0; } }
        internal bool FindClear312 { get { return findMatches.Count == 0 && sourceMatches.Count == 0 && matchedText == null; } }
        internal void ReplacePending312()
        {
            OpenReplace();
            regexMode.IsChecked = true;
            findBox.Text = "(x)";
            replacement.Text = "z";
            StepFind(1);
            ReplaceSource(true);
        }
    }
}

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Find312(string temp)
        {
            var previous = ReaderApp.Settings;
            var responder = ThemedDialog.TestResponder;
            MainWindow page = null;
            try
            {
                ReaderApp.InitializeForTests(new AppSettings { View = ViewMode.Source, SidebarVisible = false });
                ThemedDialog.TestResponder = AuditResponder;
                string body = new string('x', 32767) + "needle" + new string('x', 180000) + " NEEDLE";
                string file = WriteText(temp, "dense-find.md", body);
                page = new MainWindow(file, null, false);
                page.ShowFindForTest("n");
                page.SetFindTextForTest("nee");
                page.SetFindTextForTest("needle");
                var watch = Stopwatch.StartNew();
                page.FindButton312("FindNext");
                double returned = watch.Elapsed.TotalMilliseconds;
                bool pending = page.FindBusy312;
                page.WaitFind312();
                Check("连续输入并立即点击下一个，后台查找保留分块边界和大小写",
                    pending && page.FindCountForTest == "1 / 2" && page.SourceBoxForTest.SelectionStart == 32767);
                Report.Add(String.Format("  计时  长文查找按钮返回 {0:F2} ms，首项定位 {1:F2} ms", returned, watch.Elapsed.TotalMilliseconds));
                page.SourceBoxForTest.Select(0, 0);
                page.SetFindTextForTest("x");
                Check("改词后立即清除上一次结果", page.FindClear312 && page.FindCountForTest == "查找中…");
                page.FindButton312("FindNext");
                page.FindButton312("FindPrevious");
                page.WaitFind312();
                Check("超过二十万处命中且后台检索期间的反向循环仍到达文末",
                    page.FindCountForTest == "212767 / 212767" && page.SourceBoxForTest.SelectionStart == body.LastIndexOf('x'));
                page.SetFindTextForTest("needle");
                page.FindButton312("FindNext");
                page.SetFindTextForTest("不存在");
                page.WaitFind312();
                Check("搜索和防抖重叠时只显示最终查询", page.FindCountForTest == "无结果" && page.FindClear312);
                page.ReplaceForTest("x", "z", false, false);
                Check("替换超过保护上限时保留全文且不发布部分命中", page.FindClear312 &&
                    page.SourceBoxForTest.Text == body && page.FindCountForTest == "请检查");
                page.ReplacePending312();
                bool guarded = page.SourceBoxForTest.Text == body && page.FindBusy312;
                string next = WriteText(temp, "next-find.md", "current x");
                page.LoadFileForTest(next);
                page.WaitFind312();
                Check("后台正则替换不接受未核对的旧结果，切换文件后只定位新文件",
                    guarded && File.ReadAllText(file) == body && page.FindCountForTest == "1 / 1" &&
                    page.SourceBoxForTest.Text == "current x" && page.SourceBoxForTest.SelectedText == "x");
                page.FindButton312("FindClose");
                var preview = new StringBuilder("**cr**oss H₂O $H_2O$ " + new string('a', 66000));
                page.LoadFileForTest(WriteText(temp, "preview-find.md", preview.ToString()));
                page.SetViewMode(ViewMode.Preview);
                page.ShowFindForTest("cross");
                page.FindButton312("FindNext");
                page.WaitFind312();
                Check("长预览保留跨格式命中", page.FindCountForTest == "1 / 1");
                page.SetFindTextForTest("H2O");
                page.WaitFind312();
                Check("后台预览按纯文本快照匹配正文下标与公式", page.FindCountForTest == "1 / 2");
                page.SetFindTextForTest("a");
                page.FindButton312("FindNext");
                page.FindButton312("FindClose");
                page.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                Check("关闭后丢弃已排队的长预览查找", page.FindClear312 && page.FindCountForTest.Length == 0);
                var article = new StringBuilder();
                for (int n = 0; n < 350; n++) article.AppendLine(new string('w', 195)).AppendLine();
                page.LoadFileForTest(WriteText(temp, "find-whole.md", article.Append("终点标记").ToString()));
                page.ShowFindForTest("终点标记");
                page.FindButton312("FindNext");
                page.WaitFind312();
                Check("长文打开后立即查找，完成布局前不以首页替代全文", page.FindCountForTest == "1 / 1");
                page.CloseFindForTest();
                page.LoadFileForTest(WriteText(temp, "find-prose.md", new string('x', 1024)));
                LayoutReadingWindow(page);
                page.ShowFindForTest("x");
                var prose = page.FindHighlightDrawingForTest();
                Check("普通段落密集高亮按相邻范围合并并跨可见行绘制", prose.Children.Count == 2 &&
                    prose.Bounds.Width > 200 && prose.Bounds.Height > 50 && page.FindCountForTest == "1 / 1024");
                page.CloseFindForTest();
                page.LoadFileForTest(WriteText(temp, "find-code.md", "~~~\n" + new string('x', 1024) + "\n~~~"));
                LayoutReadingWindow(page);
                page.ShowFindForTest("x");
                var highlight = page.FindHighlightDrawingForTest();
                Check("长代码行合并相邻高亮，保留全部命中及当前项",
                    page.FindCountForTest == "1 / 1024" && highlight.Bounds.Width > 100 && highlight.Children.Count == 2);
                page.FindButton312("FindPrevious");
                page.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                Check("长代码行水平滚动到最后一处仍有高亮",
                    page.FindCountForTest == "1024 / 1024" && !page.FindHighlightDrawingForTest().Bounds.IsEmpty);
                page.CloseFindForTest();
            }
            finally
            {
                CloseQuietly(page);
                ThemedDialog.TestResponder = responder;
                ReaderApp.InitializeForTests(previous);
            }
        }
    }
}
