using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal void ShellLayout(double width, double height)
        {
            var ui = (FrameworkElement)Host.Content;
            for (int i = 0; i < 3; i++)
            {
                ui.Measure(new Size(width, height));
                ui.Arrange(new Rect(0, 0, width, height));
                ui.UpdateLayout();
                Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
            }
        }

        internal bool ShellHome()
        {
            return startPage.Visibility == Visibility.Visible && !contentGrid.IsEnabled &&
                startOpen.ActualWidth > 100 && startUpdates.ActualWidth > 40 &&
                startUpdates.TranslatePoint(new Point(0, startUpdates.ActualHeight), root).Y < root.ActualHeight - 24 &&
                AutomationProperties.GetAutomationId(startUpdates) == "StartUpdates" &&
                startRecentList.Children.Count == 1 && startRecentList.Children[0] is Button;
        }

        internal void ShellOpenRecent()
        {
            ((Button)startRecentList.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        internal bool ShellAccess()
        {
            bool history = false;
            PresentHistoryForTest = delegate(VersionHistoryWindow dialog) { history = true; dialog.Close(); };
            try
            {
                var item = toolButtons.Single(button => AutomationProperties.GetAutomationId(button) == "HistoryButton");
                item.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally { PresentHistoryForTest = null; }
            return history && contentGrid.IsEnabled && startPage.Visibility == Visibility.Collapsed &&
                toolButtons.Any(button => AutomationProperties.GetAutomationId(button) == "ParallelButton");
        }

        internal bool ShellFits(bool compact)
        {
            var close = windowControls[windowControls.Count - 1];
            return dirtyDot.Visibility == Visibility.Visible && fileNameText.ActualWidth > 25 &&
                dirtyDot.TranslatePoint(new Point(dirtyDot.ActualWidth, 0), fileNameButton).X < fileNameButton.ActualWidth - 10 &&
                close.TranslatePoint(new Point(close.ActualWidth, 0), root).X <= root.ActualWidth + 1 &&
                toolButtons.All(button => button.ActualWidth >= 28 && button.TranslatePoint(new Point(button.ActualWidth, 0), root).X < root.ActualWidth) &&
                toolSymbols.All(icon => icon.Visibility == (compact ? Visibility.Collapsed : Visibility.Visible)) &&
                sidebarColumn.ActualWidth <= SidebarLimit() + 1 && previewColumn.ActualWidth > 200 &&
                viewSplitButton.IsChecked == true;
        }

        internal bool ShellActiveVisible()
        {
            double x = activeTabBox.TranslatePoint(new Point(), tabStrip).X - tabScroller.HorizontalOffset;
            return activeTabBox.Visibility == Visibility.Visible && x >= -2 && x + activeTabBox.ActualWidth <= tabScroller.ViewportWidth + 2 &&
                tabCount.Text == Host.tabs.Count.ToString() && currentTabButton != null;
        }

        internal bool ShellShortcut(Key key, ModifierKeys modifiers)
        {
            return settings.Shortcuts.Map(ref key, ref modifiers) && HandleTabCommand(key,
                (modifiers & ModifierKeys.Control) != 0, (modifiers & ModifierKeys.Shift) != 0, (modifiers & ModifierKeys.Alt) != 0);
        }

        internal bool ShellHint()
        {
            return AutomationProperties.GetAcceleratorKey(startOpen) == "Ctrl+F8" &&
                ((MenuItem)TabMenu().Items[0]).InputGestureText == "Ctrl+F9";
        }
    }

    internal sealed partial class PersonalizationWindow
    {
        internal bool ShellDraft()
        {
            shortcuts.IsChecked = true;
            Assign("Ctrl+T", "Ctrl+S");
            if (!error.Text.Contains("保存") || pending.Display("Ctrl+T") != "Ctrl+T") return false;
            Assign("Ctrl+O", "Ctrl+F8");
            Assign("Ctrl+T", "Ctrl+F9");
            appearance.IsChecked = true;
            mode.SelectedIndex = (int)ThemeMode.Dark;
            accent.Text = "#BAD";
            Apply();
            if (Accepted || !error.Text.Contains("强调色")) return false;
            accent.Text = "8844cc";
            body.SelectedIndex = 2;
            source.SelectedIndex = Math.Max(0, sourceNames.IndexOf("Consolas"));
            size.Text = "18";
            codeSize.Text = "16";
            leading.Text = "185";
            inset.Text = "28";
            gap.Text = "16";
            width.Text = "120";
            Apply();
            return !Accepted && error.Text.Contains("阅读宽度") && settings.Leading != 185 &&
                settings.AccentColor == "" && settings.ShortcutBindings == "";
        }

        internal void ShellSubmit()
        {
            width.Text = "760";
            ((Button)Actions.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        internal void ShellReset()
        {
            ResetPage();
            shortcuts.IsChecked = true;
            ResetPage();
            ((Button)Actions.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Shell312(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, "shell312")).FullName;
            string profile = AppSettings.TestDataDirectory;
            var previous = ReaderApp.Settings;
            var responder = ThemedDialog.TestResponder;
            bool ephemeral = AppSettings.PrivateSession, background = AppSettings.BackgroundWrites;
            MainWindow host = null;
            PersonalizationWindow dialog = null;
            try
            {
                AppSettings.TestDataDirectory = Directory.CreateDirectory(Path.Combine(folder, "profile")).FullName;
                AppSettings.PrivateSession = AppSettings.BackgroundWrites = false;
                ThemedDialog.TestResponder = AuditResponder;
                ShellPaletteAndBindingChecks();
                File.WriteAllLines(AppSettings.SettingsPath, new[] { "Theme=Light", "View=Split", "ReadingTypeface=1", "SidebarWidth=286" });
                var settings = AppSettings.Load();
                ReaderApp.InitializeForTests(settings);
                Check("旧版排版设置保留，新版字体、主题色与快捷键使用默认值",
                    settings.ReadingTypeface == 1 && settings.SourceFontSize == 14 && settings.ReadingFontSize == 15.5 &&
                    settings.AccentColor == "" && settings.Shortcuts.Display("Ctrl+T") == "Ctrl+T");
                string path = WriteText(folder, "实验记录_光谱仪测试数据与计算方法_第三组复测_长文件名_检查窗口标题栏.md", "# 标题\r\n\r\n测试说明。");
                settings.AddRecent(path);
                host = new MainWindow(null, null, false);
                host.Resources.MergedDictionaries.Add(StyleResources.Load());
                ThemeManager.ApplyTo(host.Resources, Palette.Create(false));
                host.ShellLayout(760, 520);
                Check("最小启动页可见打开与检查更新入口，键盘不会进入被遮住的编辑器", host.ShellHome());
                host.ShellOpenRecent();
                host.ShellLayout(760, 520);
                Check("最近文件实际打开原稿，并排和历史入口可用，单击历史进入版本窗口",
                    host.CurrentPath == path && host.ShellAccess());
                host.SourceBoxForTest.AppendText("变化");
                host.ShellLayout(760, 520);
                Check("窄窗长文件名保留未保存标记、下拉、窗口按钮和完整工具栏", host.ShellFits(true));
                ThemeManager.ApplyTo(host.Resources, Palette.Create(true));
                host.ShellLayout(1280, 720);
                Check("放宽后恢复图标与侧栏，深色切换保留未保存正文和用户侧栏偏好",
                    host.ShellFits(false) && settings.SidebarWidth == 286 && host.SourceBoxForTest.Text.EndsWith("变化"));
                host.SourceBoxForTest.Undo();
                for (int i = 0; i < 5; i++)
                    host.OpenStartupTab(WriteText(folder, "文章_" + i + "_核对标签页的可见区域.md", "# 文稿 " + i));
                var active = host.ActiveTabForTest;
                host.ShellLayout(760, 520);
                Check("标签溢出和缩窗后完整显示当前标签", active.ShellActiveVisible());
                bool switched = active.ShellShortcut(Key.PageUp, ModifierKeys.Control) && host.ActiveTabForTest != active &&
                    host.ActiveTabForTest.ShellShortcut(Key.PageDown, ModifierKeys.Control) && host.ActiveTabForTest == active;
                Check("Ctrl+PageUp 与 Ctrl+PageDown 往返切换标签", switched);
                dialog = new PersonalizationWindow(host, settings);
                Check("快捷键冲突提示指出原命令，无效色值与宽度均阻止部分应用", dialog.ShellDraft());
                dialog.Close();
                Check("取消个性化后所有草拟设置不生效", settings.Theme == ThemeMode.Light && settings.ShortcutBindings == "" && settings.ReadingTypeface == 1);
                dialog = new PersonalizationWindow(host, settings);
                dialog.ShellDraft();
                dialog.ShellSubmit();
                Check("应用按钮接受合法配置并关闭设置页", dialog.Accepted && dialog.Restyle);
                dialog = null;
                settings.Save();
                host.Close();
                host = null;
                settings = AppSettings.Load();
                Check("重载设置保留字号、强调色、阅读宽度、行距和快捷键",
                    settings.Theme == ThemeMode.Dark && settings.AccentColor == "#8844CC" && settings.ReadingTypeface == 2 &&
                    settings.ReadingFontSize == 18 && settings.SourceFontSize == 16 && settings.Leading == 185 && settings.ParagraphGap == 16 &&
                    settings.PageInset == 28 && settings.ReadingWidth == 760 && settings.Shortcuts.Display("Ctrl+O") == "Ctrl+F8");
                ReaderApp.InitializeForTests(settings);
                string html = new Rendering.HtmlExporter(null, null).Export(Markdown.MarkdownParser.Parse("# 配色\n\n[链接](#a)"), "配色");
                Check("导出网页内置两套品牌配色，不携带个人强调色",
                    html.Contains("--accent:#394b5d") && html.Contains("--link:#425d77") && html.Contains("--accent:#c1cdd8") &&
                    html.Contains("--link:#adc3d9") && html.IndexOf(settings.AccentColor, StringComparison.OrdinalIgnoreCase) < 0);
                host = new MainWindow(path, null, false);
                Check("重新打开文档后正文和源码字号生效，启动页及菜单显示新快捷键",
                    host.PreviewDocumentForTest.FontSize == 18 && host.SourceBoxForTest.FontSize == 16 && host.ShellHint());
                Check("改绑的新建标签页命令通过现有入口执行，旧组合不再触发",
                    !host.ShellShortcut(Key.T, ModifierKeys.Control) && host.ShellShortcut(Key.F9, ModifierKeys.Control) && host.TabCountForTest == 2);
                dialog = new PersonalizationWindow(host, settings);
                dialog.ShellReset();
                dialog = null;
                Check("两个设置页可单独还原，保留原来的文件、侧栏与阅读视图",
                    settings.AccentColor == "" && settings.ShortcutBindings == "" && settings.ReadingFontSize == 15.5 &&
                    settings.SidebarWidth == 286 && settings.View == ViewMode.Split && settings.RecentFiles.Contains(path));
            }
            finally
            {
                if (dialog != null) dialog.Close();
                if (host != null) host.Close();
                AppSettings.TestDataDirectory = profile;
                AppSettings.PrivateSession = ephemeral;
                AppSettings.BackgroundWrites = background;
                ThemedDialog.TestResponder = responder;
                ReaderApp.InitializeForTests(previous);
            }
        }

        private static void ShellPaletteAndBindingChecks()
        {
            foreach (bool dark in new[] { false, true })
            {
                bool readable = true;
                foreach (string color in new[] { "", "#FFFFFF", "#000000", "#C8B845", "#FF00FF", "#1144CC" })
                {
                    var p = Palette.Create(dark, color);
                    foreach (string pair in new[] { "Faint TitleBar", "Muted Sidebar", "Text PreviewBg", "ActiveText AccentSoft",
                        "Accent SegmentSelected", "AccentText Accent", "AccentText AccentHover", "Link PreviewBg", "Modified TitleBar" })
                    {
                        string[] roles = pair.Split(' ');
                        readable &= Palette.Contrast(p.ColorOf(roles[0]), p.ColorOf(roles[1])) >= 4.5;
                    }
                }
                Check((dark ? "深色" : "浅色") + "主题与极端自定义强调色均保持文字对比度", readable);
            }
            Check("无效色值和非本机字体引用回退到默认样式",
                Palette.Create(false, "#invalid").ColorOf("Accent") == Palette.Create(false).ColorOf("Accent") &&
                ReaderTypography.InstalledFamily("file://invalid/#font", ReaderTypography.Body) == ReaderTypography.Body);
            var map = new ShortcutSet("");
            string error;
            Check("保护编辑、输入法、补全与审阅组合键",
                !map.Assign("Ctrl+T", "Ctrl+C", out error) && !map.Assign("Ctrl+T", "Ctrl+J", out error) &&
                !map.Assign("Ctrl+T", "Ctrl+Shift+M", out error) && !map.Assign("Ctrl+T", "Ctrl+Shift+F", out error) &&
                !map.Assign("Ctrl+T", "Ctrl+Alt+O", out error) && !map.Assign("Ctrl+T", "Ctrl+1", out error));
            Check("异常或冲突的快捷键设置安全回退",
                new ShortcutSet("Ctrl+O=Ctrl+S").Serialize() == "" && new ShortcutSet("Ctrl+S=Ctrl+Z").Serialize() == "");
            bool valid = true;
            foreach (var command in ShortcutSet.Commands)
            {
                map = new ShortcutSet("");
                valid &= map.Assign(command.Default, "Ctrl+F8", out error);
                var saved = new ShortcutSet(map.Serialize());
                Key key = Key.F8;
                ModifierKeys mods = ModifierKeys.Control;
                valid &= saved.Map(ref key, ref mods) && key == command.Key && mods == command.Modifiers && !saved.Map(ref key, ref mods);
            }
            Check("所有可改绑命令落盘往返映射到正确动作，并停用原组合键", valid);
        }
    }
}
