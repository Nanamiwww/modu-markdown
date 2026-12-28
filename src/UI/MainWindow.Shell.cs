using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private readonly List<FrameworkElement> viewSymbols = new List<FrameworkElement>();
        private readonly List<Button> windowControls = new List<Button>();
        private readonly List<Button> toolButtons = new List<Button>();
        private readonly List<FrameworkElement> toolSymbols = new List<FrameworkElement>();
        private Button startOpen, startUpdates, startShowAll;
        private readonly List<Action> refreshGestureLabels = new List<Action>();
        private int shellLayout = -1;

        private void Hint(Control control, string label, string gesture, TextBlock caption = null)
        {
            if (gesture == null) { control.ToolTip = label; return; }
            Action update = delegate
            {
                string current = settings.Shortcuts.Display(gesture);
                control.ToolTip = label + "（" + current + "）";
                AutomationProperties.SetAcceleratorKey(control, current);
                if (caption != null) caption.Text = current;
            };
            refreshGestureLabels.Add(update);
            update();
        }

        private void ApplyShellWidth(double width)
        {
            if (width <= 0) return;
            if (settings.SidebarVisible && !immersive)
                sidebarColumn.Width = new GridLength(Math.Min(settings.SidebarWidth, SidebarLimit()));
            int layout = width < 730 ? 0 : width < 900 ? 1 : width < 1050 ? 2 : 3;
            if (layout == shellLayout) return;
            shellLayout = layout;
            if (visualButton != null) visualButton.Visibility=layout < 2 ? Visibility.Collapsed : Visibility.Visible;
            bool narrow = layout < 2;
            bool small = layout == 0;
            foreach (var symbol in viewSymbols) symbol.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            foreach (var mode in new[] { viewSourceButton, viewSplitButton, viewPreviewButton })
                mode.Padding = new Thickness(small ? 4 : narrow ? 8 : 10, 0, small ? 4 : narrow ? 8 : 10, 0);
            foreach (var control in windowControls) control.Width = small ? 32 : narrow ? 40 : 46;
            foreach (var symbol in toolSymbols) symbol.Visibility = layout < 3 ? Visibility.Collapsed : Visibility.Visible;
            double pad = small ? 3 : narrow ? 5 : 8;
            foreach (var tool in toolButtons) tool.Padding = new Thickness(pad, 0, pad, 0);
        }

        private Border BuildStartPage()
        {
            var page = new Border { Visibility = Visibility.Collapsed, AllowDrop = true };
            page.SetResourceReference(Border.BackgroundProperty, "PreviewBg");
            AutomationProperties.SetAutomationId(page, "StartPage");
            var desk = new Grid { MaxWidth = 792, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(30, 22, 30, 22) };
            desk.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            desk.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            desk.ColumnDefinitions.Add(new ColumnDefinition());
            var actions = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 20) };
            brand.Children.Add(BrandIcon.Create(48));
            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            name.Children.Add(new TextBlock { Text = "墨读 Markdown", FontWeight = FontWeights.SemiBold, FontSize = 21 });
            var version = new TextBlock { Text = ReaderApp.Version, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
            version.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            name.Children.Add(version);
            brand.Children.Add(name);
            actions.Children.Add(brand);
            startOpen = StartAction("打开文件…", "StartOpen", Icons.Document, "Ctrl+O", OpenWithDialog, true);
            actions.Children.Add(startOpen);
            actions.Children.Add(StartAction("打开文件夹…", "StartFolder", Icons.Folder, "Ctrl+Alt+O", OpenLibraryFolder, false));
            actions.Children.Add(StartAction("新建文档", "StartNew", Icons.NewDocument, "Ctrl+N", NewTab, false));
            var links = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            links.Children.Add(StartLink("个性化", "StartPersonalization", ShowPersonalization));
            links.Children.Add(VerticalRule());
            links.Children.Add(StartLink("快捷键", "StartShortcuts", ShowShortcuts));
            links.Children.Add(VerticalRule());
            startUpdates = StartLink("检查更新…", "StartUpdates", ShowUpdates);
            links.Children.Add(startUpdates);
            actions.Children.Add(links);
            desk.Children.Add(actions);

            var rule = new Border { Width = 1, Margin = new Thickness(0, 3, 0, 3) };
            rule.SetResourceReference(Border.BackgroundProperty, "Border");
            Grid.SetColumn(rule, 1);
            desk.Children.Add(rule);
            var recent = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            startShowAll = StartLink("查看全部", "StartRecentAll", ShowStartRecent);
            DockPanel.SetDock(startShowAll, Dock.Right);
            header.Children.Add(startShowAll);
            header.Children.Add(new TextBlock { Text = "最近打开", FontSize = 16, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center });
            recent.Children.Add(header);
            startRecentList = new StackPanel();
            recent.Children.Add(startRecentList);
            var hint = new TextBlock { Text = "也可以将 Markdown 文件拖到窗口中打开", FontSize = 12, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 0) };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            recent.Children.Add(hint);
            Grid.SetColumn(recent, 2);
            desk.Children.Add(recent);
            page.Child = new ScrollViewer { Focusable = false, Content = desk, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            return page;
        }

        private Button StartAction(string label, string id, string icon, string gesture, Action action, bool primary)
        {
            var button = new Button { Height = 42, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(14, 0, 14, 0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch };
            button.SetResourceReference(StyleProperty, primary ? "PrimaryButton" : "TextButton");
            var row = new DockPanel();
            var symbol = Icons.Create(icon, 17);
            symbol.Margin = new Thickness(0, 0, 9, 0);
            row.Children.Add(symbol);
            var shortcut = new TextBlock { Text = gesture, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(shortcut, Dock.Right);
            row.Children.Add(shortcut);
            row.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            button.Content = row;
            AutomationProperties.SetAutomationId(button, id);
            AutomationProperties.SetName(button, label);
            Hint(button, label, gesture, shortcut);
            button.Click += delegate { action(); };
            return button;
        }

        private static Button StartLink(string label, string id, Action action)
        {
            var link = TabAction(label, action);
            link.Padding = new Thickness(4,0,4,0);
            link.SetResourceReference(Control.ForegroundProperty, "Link");
            AutomationProperties.SetAutomationId(link, id);
            return link;
        }

        private void ShowStartRecent()
        {
            ShowStartPage(false);
            ShowSidebarTab(Core.SidebarTab.Recent);
            recentList.Focus();
        }

        private Button BuildRecentStartButton(string path)
        {
            var row = new DockPanel();
            var icon = Icons.Create(Icons.Document, 18);
            icon.Margin = new Thickness(0, 0, 10, 0);
            icon.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Accent");
            row.Children.Add(icon);
            var labels = new StackPanel();
            string name = SafeFileName(path);
            labels.Children.Add(new TextBlock { Text = name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            var folder = new TextBlock { Text = SafeDirectory(path), FontSize = 11.5, Margin = new Thickness(0, 1, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis };
            folder.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            labels.Children.Add(folder);
            row.Children.Add(labels);
            var button = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, Height = 48,
                Content = row, ToolTip = path + "\nCtrl+单击在新窗口打开", Padding = new Thickness(8, 0, 8, 0),
                ContextMenu = BuildRecentItemMenu(path, true) };
            button.SetResourceReference(StyleProperty, "GhostButton");
            AutomationProperties.SetName(button, name);
            AutomationProperties.SetHelpText(button, path);
            button.Click += delegate { OpenRecent(path, (Keyboard.Modifiers & ModifierKeys.Control) != 0); };
            return button;
        }

        private Border BuildRecentEmpty()
        {
            var message = new TextBlock { Text = settings.RecentFiles.Count == 0
                ? "打开过的文档会列在这里" : "最近的文档暂时无法访问，可在全部记录中查看。",
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            message.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            var panel = new Border { Height = 146, Padding = new Thickness(18), CornerRadius = new CornerRadius(8), Child = message };
            panel.SetResourceReference(Border.BackgroundProperty, "Sidebar");
            return panel;
        }
    }
}
