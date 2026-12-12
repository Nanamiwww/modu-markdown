using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Platform;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Window231(string temp)
        {
            // These cover the length query (no executable supplied) as well as the path lookup.
            string exe = @"C:\Reader\ModuMarkdown.exe";
            Check("旧版程序已移走时恢复默认应用提醒",
                DefaultAppIntegration.ClassifyAssociation(unchecked((int)0x800401F5), null, null) == DefaultAssociationState.NotDefault);
            Check("未关联、文件或路径不存在时提示", new uint[] { 0x80070483, 0x80070002, 0x80070003 }
                .All(code => DefaultAppIntegration.ClassifyAssociation(unchecked((int)code), "", exe) == DefaultAssociationState.NotDefault));
            Check("默认已指向这一份墨读时不提示", DefaultAppIntegration.ClassifyAssociation(0, exe.ToLowerInvariant(), exe) == DefaultAssociationState.Default);
            Check("其他版本的同名应用仍需确认", DefaultAppIntegration.ClassifyAssociation(0, @"C:\Old\ModuMarkdown.exe", exe) == DefaultAssociationState.NotDefault);
            Check("不把访问被拒绝或空结果误认为未关联",
                DefaultAppIntegration.ClassifyAssociation(unchecked((int)0x80070005), null, null) == DefaultAssociationState.Unknown &&
                DefaultAppIntegration.ClassifyAssociation(0, "", exe) == DefaultAssociationState.Unknown);

            var settings = ReaderApp.Settings;
            ViewMode view = settings.View;
            int width = settings.ReadingWidth, zoom = settings.Zoom;
            bool sidebar = settings.SidebarVisible;
            MainWindow window = null;
            try
            {
                settings.View = ViewMode.Preview;
                settings.ReadingWidth = 860;
                settings.Zoom = 100;
                settings.SidebarVisible = false;
                string path = WriteText(temp, "window-231.md", "# Notes\n\n" + String.Concat(Enumerable.Repeat("Text on a line.\n\n", 100)));
                window = new MainWindow(path, null, false);
                FrameworkElement root = (FrameworkElement)window.Content;
                Action<int,int> layout = delegate(int x, int y)
                {
                    var size = new Size(x,y);
                    root.Measure(size);
                    root.Arrange(new Rect(size));
                    root.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                    root.UpdateLayout();
                };
                layout(1100,700);
                var preview = MainWindow.FindVisualChild<FlowDocumentScrollViewer>(root);
                var scroll = MainWindow.FindVisualChild<ScrollViewer>(preview);
                var host = MainWindow.FindVisualChild<ScrollContentPresenter>(scroll);
                var panel = (Grid)preview.Parent;
                Check("预览可用键盘访问且没有覆盖整页的焦点边框", preview.Focusable && preview.IsTabStop &&
                    !panel.Children.OfType<Border>().Any(b => !b.IsHitTestVisible && b.BorderThickness.Left > 0));
                var document = preview.Document;
                double oldWidth = host.ActualWidth;
                double left = host.TranslatePoint(new Point(), preview).X;
                Thickness padding = document.PagePadding;
                scroll.ScrollToVerticalOffset(320);
                layout(1100,700);
                double before = scroll.VerticalOffset;
                window.DeferPreviewReflowForTest();
                layout(1710,980);
                Check("窗口变宽时保持阅读列宽，只移动居中位置",
                    oldWidth > 0 && Math.Abs(oldWidth - host.ActualWidth) < 1 && host.TranslatePoint(new Point(), preview).X > left + 280 &&
                    document.PagePadding == padding && Object.ReferenceEquals(document,preview.Document));
                Check("切换窗口大小后保留阅读位置并解除临时宽度", before > 0 && Math.Abs(scroll.VerticalOffset - before) < 1 && Double.IsNaN(host.Width));
                settings.Zoom = 125;
                window.ApplySharedSettings();
                layout(1710,980);
                Check("预览列宽随缩放调整", Math.Abs(host.ActualWidth - oldWidth * 1.25) <= 1);
                window.DeferPreviewReflowForTest();
                layout(810,680);
                Check("还原到窄窗口后正文仍会换行", host.ActualWidth < 810 && host.ActualWidth > 700 && Double.IsNaN(host.Width));
                settings.ReadingWidth = 0;
                window.ApplySharedSettings();
                layout(1710,980);
                Check("铺满窗口时解除阅读宽度上限", host.ActualWidth > 1600 && Double.IsPositiveInfinity(host.MaxWidth));
            }
            finally
            {
                if (window != null) window.Close();
                settings.View = view;
                settings.ReadingWidth = width;
                settings.Zoom = zoom;
                settings.SidebarVisible = sidebar;
            }
        }
    }
}
