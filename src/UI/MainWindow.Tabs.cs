using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        // Only the outer window has a native handle. Each tab contributes a content tree and
        // owns its original document state, undo stack, watcher, navigation and draft lease.
        private readonly MainWindow tabHost;
        private MainWindow Host { get { return tabHost ?? this; } }
        private readonly List<MainWindow> tabs = new List<MainWindow>();
        private MainWindow activeTab;
        private Grid tabDeck;
        private Border tabBar;
        private StackPanel tabStrip;
        private ScrollViewer tabScroller;
        private Button tabChooser, currentTabButton;
        private TextBlock tabCount;
        private Border activeTabBox;
        private readonly List<TextBlock> tabCaptions = new List<TextBlock>();
        private bool pinned;
        private bool sessionRestorePending;
        private readonly List<KeyValuePair<int, string>> unavailableSessionTabs = new List<KeyValuePair<int, string>>();
        private int historyEpoch = -1;
        private bool RememberTab { get { return !String.IsNullOrEmpty(currentPath) && historyEpoch == settings.HistoryEpoch; } }
        private string tabLabel, tabTitle, tabPath;
        private RadioButton libraryTab;
        private FrameworkElement libraryPane;

        private void SelectLibraryPane()
        {
            if (immersive) ToggleImmersion();
            if (startPage.Visibility == Visibility.Visible) ShowStartPage(false);
            ShowSidebarTab(SidebarTab.Library);
        }

        private static Button TabAction(string label, Action action)
        {
            var b = new Button { Content = label, FontSize = 12.5, Height = 28, Padding = new Thickness(9, 0, 9, 0), Margin = new Thickness(1,0,1,0) };
            b.SetResourceReference(StyleProperty, "GhostButton");
            AutomationProperties.SetName(b, label);
            b.Click += delegate { action(); };
            return b;
        }

        private Border BuildTabBar()
        {
            var row = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            actions.Children.Add(VerticalRule());
            actions.Children.Add(TabTool("资料库", "Library", Icons.Folder, "打开资料库侧栏", ShowLibrary));
            actions.Children.Add(TabTool("并排", "Parallel", "M1.5,3 H6.5 V13 H1.5 Z M9.5,3 H14.5 V13 H9.5 Z",
                "左右并排阅读两份文档", ShowParallelReading, "Ctrl+Alt+D"));
            actions.Children.Add(TabTool("审阅", "Review", "M2,3 H14 V11 H7 L4,14 V11 H2 Z M5,6 H11 M5,8.5 H8",
                "书签、高亮、批注与版本对比", null, null, ReviewMenu));
            actions.Children.Add(TabTool("图表", "ResearchIndex", "M2,13 H14 M4,10 V6 M8,10 V2 M12,10 V4",
                "插图、表格与公式索引", ShowResearchIndex, "Ctrl+Alt+I"));
            actions.Children.Add(TabTool("科研", "Science", "M12,3 H4 L9,8 L4,13 H12",
                "公式、引用与文献", null, null, ScienceMenu));
            actions.Children.Add(TabTool("阅读", "Reading", "M8,4 Q5,2 1.5,3 V12 Q5,11 8,13 Q11,11 14.5,12 V3 Q11,2 8,4 V13",
                "阅读、排版与导出", null, null, ReadingMenu));
            actions.Children.Add(TabTool("历史", "History", Icons.Clock, "版本历史与备份", ShowVersionHistory, "Ctrl+Alt+V"));
            DockPanel.SetDock(actions, Dock.Right);
            row.Children.Add(actions);
            tabStrip = new StackPanel { Orientation = Orientation.Horizontal };
            var scroll = tabScroller = new ScrollViewer { Content = tabStrip, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
            scroll.ScrollChanged += delegate(object sender, ScrollChangedEventArgs e)
            {
                if (e.ViewportWidthChange != 0) FitTabCaptions();
                if (e.ViewportWidthChange != 0 || e.ExtentWidthChange != 0) RevealActiveTab();
                HideTabFragments();
            };
            scroll.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e)
            {
                if (Keyboard.Modifiers != ModifierKeys.None) return;
                scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta);
                e.Handled = true;
            };
            var add = TabAction("新建标签页", NewTab);
            add.Content = Icons.Create("M3,8 H13 M8,3 V13", 16);
            add.Width = 30;
            add.Padding = new Thickness(0);
            AutomationProperties.SetAutomationId(add, "NewTabButton");
            Hint(add, "新建标签页", "Ctrl+T");
            DockPanel.SetDock(add, Dock.Left);
            row.Children.Add(add);
            tabChooser = TabAction("所有标签页与会话", delegate { ShowActions(TabMenu(), tabChooser); });
            var countRow = new StackPanel { Orientation = Orientation.Horizontal };
            tabCount = new TextBlock { Margin = new Thickness(0,0,4,0), VerticalAlignment = VerticalAlignment.Center };
            countRow.Children.Add(tabCount);
            countRow.Children.Add(Icons.Create(Icons.ChevronDown, 14));
            tabChooser.Content = countRow;
            tabChooser.ToolTip = "所有标签页与会话（Ctrl+Tab 切换）";
            tabChooser.Padding = new Thickness(6,0,6,0);
            AutomationProperties.SetAutomationId(tabChooser, "TabListButton");
            DockPanel.SetDock(tabChooser, Dock.Right);
            row.Children.Add(tabChooser);
            row.Children.Add(scroll);
            var bar = new Border { Padding = new Thickness(8,4,10,4), BorderThickness = new Thickness(0,0,0,1), Child = row };
            bar.SetResourceReference(Border.BackgroundProperty, "TitleBar");
            bar.SetResourceReference(Border.BorderBrushProperty, "Border");
            return bar;
        }

        private Button TabTool(string label, string id, string path, string hint, Action action, string gesture = null, Func<MenuItem> menu = null)
        {
            var button = new Button { Height = 28, FontSize = 12.5, Margin = new Thickness(1, 0, 1, 0) };
            button.SetResourceReference(StyleProperty, "GhostButton");
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var symbol = Icons.Create(path, 15);
            symbol.Margin = new Thickness(0, 0, 5, 0);
            row.Children.Add(symbol);
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            button.Content = row;
            toolSymbols.Add(symbol);
            toolButtons.Add(button);
            AutomationProperties.SetName(button, label);
            AutomationProperties.SetAutomationId(button, id + "Button");
            Hint(button, hint, gesture);
            button.Click += delegate
            {
                if (menu != null) ShowActions(menu(), button);
                else action();
            };
            return button;
        }

        private void ShowActions(MenuItem group, UIElement anchor = null)
        {
            if (!group.IsEnabled) { SetStatus("请先打开或新建文档", true); return; }
            var menu = new ContextMenu();
            while (group.Items.Count > 0)
            {
                object child = group.Items[0];
                group.Items.RemoveAt(0);
                menu.Items.Add(child);
            }
            if (anchor == null) { menu.Placement = PlacementMode.MousePoint; menu.IsOpen = true; }
            else ShowMenu(menu, anchor, PlacementMode.Bottom);
        }

        private void UpdateTabTitle(string name, bool dirty)
        {
            string label = (dirty ? "●  " : "") + name;
            if (Host.activeTab == this) Host.Title = tabTitle;
            if (label == tabLabel && currentPath == tabPath) return;
            tabPath = currentPath;
            fileNameButton.ToolTip = String.IsNullOrEmpty(currentPath) ? "文件操作" : currentPath + "\n单击查看文件操作";
            tabLabel = label;
            if (constructed && Host.tabs.Contains(this)) Host.activeTab.RebuildTabs();
        }

        private MenuItem TabMenu()
        {
            MenuItem menu = Item("标签页", null, null);
            menu.Items.Add(Item("新建标签页", "Ctrl+T", NewTab));
            menu.Items.Add(Item(pinned ? "取消固定" : "固定标签页", null, TogglePin));
            var close = Item(pinned ? "请先取消固定再关闭" : "关闭当前标签页", "Ctrl+W", CloseTab);
            close.IsEnabled = !pinned;
            menu.Items.Add(close);
            menu.Items.Add(CheckItem("启动时恢复上次标签页", null, settings.ReopenTabs, delegate
            {
                settings.ReopenTabs = !settings.ReopenTabs;
                if (!settings.ReopenTabs) settings.SessionTabs = "";
                settings.Save();
            }));
            menu.Items.Add(new Separator());
            foreach (var page in Host.tabs)
            {
                var target = page;
                var item = CheckItem(((page.pinned ? "◆  " : "") + page.tabLabel).Replace("_","__"), null, this == page,
                    delegate { Host.ActivateTab(target); });
                item.ToolTip = page.currentPath ?? "未命名文档";
                menu.Items.Add(item);
            }
            return menu;
        }

        private void TogglePin()
        {
            pinned = !pinned;
            Host.tabs.Remove(this);
            int end = Host.tabs.FindIndex(t => !t.pinned);
            Host.tabs.Insert(end < 0 ? Host.tabs.Count : end, this);
            Host.activeTab.RebuildTabs();
        }

        private void RebuildTabs()
        {
            if (tabStrip == null) return;
            tabStrip.Children.Clear();
            tabCaptions.Clear();
            tabCount.Text = Host.tabs.Count.ToString();
            currentTabButton = null;
            activeTabBox = null;
            foreach (var page in Host.tabs)
            {
                var other = page;
                var title = new TextBlock { Text = (page.pinned ? "◆  " : "") + page.tabLabel, MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis };
                tabCaptions.Add(title);
                if (page == this) title.FontWeight = FontWeights.SemiBold;
                var select = TabAction(page.tabLabel ?? "", delegate { Host.ActivateTab(other); });
                select.SetResourceReference(Control.ForegroundProperty, this == page ? "ActiveText" : "Muted");
                AutomationProperties.SetName(select, (page == this ? "当前标签，" : "") + (page.pinned ? "已固定，" : "") + page.tabLabel);
                select.Content = title;
                select.ToolTip = page.currentPath ?? "未命名文档";
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(select);
                if (!page.pinned)
                {
                    var close = TabAction("关闭标签页 " + page.tabLabel, other.CloseTab);
                    close.Content = Icons.Create(Icons.Close, 13);
                    close.SetResourceReference(Control.ForegroundProperty, this == page ? "ActiveText" : "Muted");
                    close.Padding = new Thickness(4,0,4,0);
                    close.ToolTip = "关闭标签页";
                    line.Children.Add(close);
                }
                var box = new Border { Child = line, Margin = new Thickness(2,0,2,0), CornerRadius = new CornerRadius(4),
                    Background = Brushes.Transparent };
                if (page == this)
                {
                    currentTabButton = select;
                    activeTabBox = box;
                    box.SetResourceReference(Border.BackgroundProperty, "SegmentSelected");
                    box.BorderThickness = new Thickness(1);
                    box.SetResourceReference(Border.BorderBrushProperty, "BorderStrong");
                }
                var context = new ContextMenu();
                context.Items.Add(Item(page.pinned ? "取消固定" : "固定标签页", null, other.TogglePin));
                if (page.currentPath != null)
                    context.Items.Add(Item("在新窗口打开磁盘版本", null, delegate { ReaderApp.OpenInNewWindow(other.currentPath, null); }));
                if (!page.pinned) context.Items.Add(Item("关闭标签页", null, other.CloseTab));
                box.ContextMenu = context;
                box.PreviewMouseDown += delegate(object s, MouseButtonEventArgs e)
                {
                    if (e.ChangedButton == MouseButton.Middle && !other.pinned) { e.Handled = true; other.CloseTab(); }
                };
                Point? origin = null;
                select.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { origin = e.GetPosition(tabStrip); };
                select.PreviewMouseLeftButtonUp += delegate { origin = null; };
                select.PreviewMouseMove += delegate(object s, MouseEventArgs e)
                {
                    if (!origin.HasValue || e.LeftButton != MouseButtonState.Pressed || !select.IsMouseCaptured) return;
                    Point p = e.GetPosition(tabStrip);
                    if (Math.Abs(p.X - origin.Value.X) < SystemParameters.MinimumHorizontalDragDistance) return;
                    for (int i = 0; i < tabStrip.Children.Count; i++)
                    {
                        var cell = (FrameworkElement)tabStrip.Children[i];
                        double x = cell.TranslatePoint(new Point(),tabStrip).X;
                        if (p.X < x || p.X > x+cell.ActualWidth || Host.tabs[i] == other || Host.tabs[i].pinned != other.pinned) continue;
                        origin = null;
                        select.ReleaseMouseCapture();
                        Host.tabs.Remove(other);
                        Host.tabs.Insert(i,other);
                        RebuildTabs();
                        break;
                    }
                };
                tabStrip.Children.Add(box);
            }
            FitTabCaptions();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(RevealActiveTab));
        }

        private void FitTabCaptions()
        {
            if (tabCaptions.Count == 0 || tabScroller.ViewportWidth <= 0) return;
            int count = Math.Max(1, Math.Min(tabCaptions.Count, (int)(tabScroller.ViewportWidth / 112)));
            double width = Math.Max(56, Math.Min(170, Math.Floor(tabScroller.ViewportWidth / count) - 54));
            foreach (var text in tabCaptions) text.MaxWidth = width;
        }

        private void RevealActiveTab()
        {
            if (windowClosed || Host.activeTab != this || activeTabBox == null || activeTabBox.Parent != tabStrip ||
                tabScroller.ViewportWidth <= 0 || !activeTabBox.IsArrangeValid) return;
            double x = activeTabBox.TranslatePoint(new Point(), tabStrip).X;
            double right = x + activeTabBox.ActualWidth - tabScroller.ViewportWidth;
            if (x < tabScroller.HorizontalOffset) tabScroller.ScrollToHorizontalOffset(x);
            else if (right > tabScroller.HorizontalOffset) tabScroller.ScrollToHorizontalOffset(Math.Min(x, right));
        }

        private void HideTabFragments()
        {
            // A clipped tab must not leave a lone close button beside the New button.
            // Hidden preserves its scroll extent. The tab list remains available.
            double left = tabScroller.HorizontalOffset, right = left + tabScroller.ViewportWidth;
            foreach (FrameworkElement cell in tabStrip.Children)
            {
                double x = cell.TranslatePoint(new Point(), tabStrip).X;
                double end = x + cell.ActualWidth;
                bool fragment = x < left && end > left && end - left < 56 ||
                    x < right && end > right && right - x < 34;
                cell.Visibility = fragment ? Visibility.Hidden : Visibility.Visible;
            }
        }

        private void ActivateTab(MainWindow next)
        {
            if (activeTab == next || next == null || !tabs.Contains(next)) return;
            if (activeTab.immersive) activeTab.ToggleImmersion();
            activeTab.SaveReadingPosition();
            activeTab.windowFrame.Visibility = Visibility.Collapsed;
            activeTab.tabStrip.Children.Clear();
            activeTab.tabCaptions.Clear();
            activeTab.currentTabButton = null;
            activeTab.activeTabBox = null;
            activeTab = next;
            next.windowFrame.Visibility = Visibility.Visible;
            next.UpdateTabFrame();
            Title = next.tabTitle;
            next.RebuildTabs();
            if (settings.Sidebar == SidebarTab.Library && settings.SidebarVisible) next.LibraryDocumentChanged();
            if (next.hiddenStyleDirty) next.RefreshReadingStyle();
            next.ReviewActivated();
            next.CheckExternalChangeOnActivate();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate {
                if (activeTab == next && !windowClosed)
                {
                    next.EnsureScrollViewers();
                    next.UpdatePreviewPadding();
                    next.FocusPrimaryPane();
                }
            }));
        }

        internal void OpenStartupTab(string path) { OpenDocumentTab(path); }

        private MainWindow FindOpenTab(string path)
        {
            if (String.IsNullOrEmpty(path)) return null;
            try { path = Path.GetFullPath(path); }
            catch (Exception) { return null; }
            return Host.tabs.Find(t => !t.windowClosed && String.Equals(t.currentPath, path, StringComparison.OrdinalIgnoreCase));
        }

        private bool OpenDocumentTab(string path, string fragment = null, int line = -1)
        {
            return OpenTab(path, fragment, line, true, String.IsNullOrEmpty(fragment) && line < 0);
        }

        private bool OpenTab(string path, string fragment, int line, bool rememberFile, bool resumePosition)
        {
            MainWindow page = null;
            if (path != null)
            {
                try { path = Path.GetFullPath(path); }
                catch (Exception) { SetStatus("文件路径无效",true); return false; }
                page = FindOpenTab(path);
            }
            if (page == null)
            {
                bool reuse = Host.activeTab.currentPath == null && !Host.activeTab.IsDirty && !Host.activeTab.ReviewNeedsSave &&
                    !Host.activeTab.pinned && (Host.activeTab.startPage.Visibility == Visibility.Visible ||
                    (path != null && Host.activeTab.source.Text.Length == 0));
                page = reuse ? Host.activeTab : new MainWindow(null,null,false,null,Host);
                if (path != null && !page.LoadDocument(path, 0, null, null, rememberFile, resumePosition, false))
                {
                    if (!reuse) { page.allowClose = true; page.Close(); }
                    return false;
                }
                if (!reuse)
                {
                    Host.tabDeck.Children.Add(page.windowFrame);
                    Host.tabs.Add(page);
                }
                if (path == null) page.NewDocument();
                else if (reuse && page.root.IsLoaded) page.FocusPrimaryPane();
            }
            if (!resumePosition) page.CancelPendingLocation();
            Host.ActivateTab(page);
            if (!String.IsNullOrEmpty(fragment)) page.ScrollToAnchorWhenReady(fragment);
            else if (line >= 0)
            {
                int generation = page.documentGeneration;
                int request = page.CancelPendingLocation();
                page.WhenFlowReady(delegate
                {
                    if (!page.windowClosed && generation == page.documentGeneration && request == page.locationRequest && Host.activeTab == page)
                        page.OpenAtLine(line);
                });
            }
            return true;
        }

        private void OpenAtLine(int line)
        {
            suppressScrollSync = true;
            try
            {
                if (viewMode != ViewMode.Preview) ScrollSourceToLine(line,viewMode==ViewMode.Source);
                if (viewMode != ViewMode.Source && lastRender != null)
                {
                    int best = -1;
                    System.Windows.Documents.TextElement element = null;
                    foreach (var pair in lastRender.SourceLines)
                        if (pair.Value <= line && pair.Value > best) { best = pair.Value; element = pair.Key; }
                    if (element != null) ScrollPreviewToElement(element);
                }
            }
            finally { Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate { suppressScrollSync = false; })); }
        }

        private void NewTab() { OpenDocumentTab(null); }

        private void CloseTab()
        {
            var group = Host;
            if (pinned) { SetStatus("标签页已固定，请先取消固定再关闭", true); return; }
            if (group.tabs.Count <= 1) { group.Close(); return; }
            if (IsDirty || ReviewNeedsSave) group.ActivateTab(this);
            if (!ConfirmDiscardOrSave()) return;
            SaveReadingPosition();
            int i = group.tabs.IndexOf(this);
            if (i < 0) return;
            if (group.activeTab == this) group.ActivateTab(group.tabs[i == 0 ? 1 : i-1]);
            group.tabs.Remove(this);
            if (this != group)
            {
                group.tabDeck.Children.Remove(windowFrame);
                allowClose = true;
                Close();
            }
            else
            {
                // Keep the host handle alive, but release its first document and watcher.
                ResetDocument("",null,TextFormat.Default(),"",null);
                draftSession.Delete();
                ReleaseRecoveredDraft(true);
                ShowStartPage(true);
            }
            group.activeTab.RebuildTabs();
        }

        private bool ConfirmTabGroup()
        {
            if (!ConfirmLibraryStorage()) return false;
            var before = activeTab;
            var discard = new List<MainWindow>();
            foreach (var page in tabs)
            {
                if (page.IsDirty || page.ReviewNeedsSave)
                {
                    ActivateTab(page);
                    if (!page.ConfirmDiscardOrSave(true)) return false;
                    if (page.IsDirty) discard.Add(page);
                }
                page.SaveReadingPosition();
            }
            ActivateTab(before);
            foreach (var page in discard) page.discardedOnClose = true;
            return true;
        }

        private void CloseTabGroup()
        {
            if (isPrimaryWindow && !sessionRestorePending && settings.ReopenTabs && !AppSettings.PrivateSession)
            {
                var saved = new List<string>();
                foreach (var page in tabs)
                    if (page.RememberTab && saved.Count < 30)
                        saved.Add((page.pinned ? "+" : "-") + AppSettings.Encode(page.currentPath));
                // Keep temporarily unavailable entries in their original positions.
                // Explicitly clearing history or removing an entry must still take effect.
                var retained = new HashSet<string>(settings.SessionTabs.Split('\n'), StringComparer.Ordinal);
                foreach (var missing in unavailableSessionTabs)
                {
                    if (saved.Count >= 30) break;
                    string row = missing.Value;
                    string path = AppSettings.Decode(row.Substring(1));
                    if (!retained.Contains(row) || tabs.Exists(t => String.Equals(t.currentPath, path, StringComparison.OrdinalIgnoreCase))) continue;
                    int position = Math.Min(missing.Key, saved.Count);
                    int pinnedCount = saved.FindAll(r => r[0] == '+').Count;
                    position = row[0] == '+' ? Math.Min(position, pinnedCount) : Math.Max(position, pinnedCount);
                    saved.Insert(position, row);
                }
                settings.SessionTabs = String.Join("\n", saved.ToArray());
            }
            foreach (var page in tabs) if (page != this && !page.windowClosed)
            {
                page.allowClose = true;
                page.Close();
            }
        }

        private void RestoreTabs()
        {
            if (!settings.ReopenTabs || loadedExplicitFile || AppSettings.PrivateSession || !settings.OpenLastFileOnStartup) return;
            sessionRestorePending = true;
            unavailableSessionTabs.Clear();
            var original = activeTab;
            var order = new List<MainWindow>();
            bool interrupted = false;
            foreach (string row in settings.SessionTabs.Split('\n'))
            {
                if (windowClosed) return;
                int slot = order.Count + unavailableSessionTabs.Count;
                if (row.Length < 2 || row[0] != '+' && row[0] != '-' || slot >= 30) continue;
                string path = AppSettings.Decode(row.Substring(1));
                if (!SafeExists(path))
                {
                    if (!String.IsNullOrEmpty(path) && path.Length >= 3 && path[1] == ':' && (path[2] == '\\' || path[2] == '/'))
                        unavailableSessionTabs.Add(new KeyValuePair<int, string>(slot, row));
                    continue;
                }
                if (!OpenTab(path, null, -1, false, true)) { interrupted = true; continue; }
                activeTab.pinned = row[0]=='+';
                if (!order.Contains(activeTab)) order.Add(activeTab);
            }
            tabs.RemoveAll(t => order.Contains(t));
            tabs.InsertRange(0,order);
            ActivateTab(original);
            activeTab.RebuildTabs();
            sessionRestorePending = interrupted;
        }

        private void RestoreDraftTab(DraftInfo draft)
        {
            MainWindow page = LinkPolicy.IsOrdinaryPath(draft.DocumentPath) ? FindOpenTab(draft.DocumentPath) : null;
            if (page != null && (page.IsDirty || page.ReviewNeedsSave))
            {
                // Two crash drafts may refer to the same file. Keep their edits independent.
                ReaderApp.OpenInNewWindow(null, draft);
                return;
            }
            if (page == null && activeTab.startPage.Visibility == Visibility.Visible &&
                !activeTab.IsDirty && !activeTab.ReviewNeedsSave && !activeTab.pinned) page = activeTab;
            if (page == null)
            {
                page = new MainWindow(null, draft, false, null, this);
                tabDeck.Children.Add(page.windowFrame);
                tabs.Add(page);
            }
            else page.RestoreDraft(draft);
            ActivateTab(page);
        }

        private bool HandleTabCommand(Key key,bool ctrl,bool shift,bool alt)
        {
            if (alt) return false;
            if (immersive && ctrl && (key == Key.D1 || key == Key.D2 || key == Key.NumPad1 || key == Key.NumPad2 ||
                key == Key.O || key == Key.F && shift || key == Key.H || key==Key.N)) ToggleImmersion();
            if (ctrl && (key == Key.Tab || !shift && (key == Key.PageUp || key == Key.PageDown)))
            {
                int count = Host.tabs.Count;
                Host.ActivateTab(Host.tabs[(Host.tabs.IndexOf(this) + (shift || key == Key.PageUp ? count-1 : 1)) % count]);
                return true;
            }
            if (ctrl && !shift && key == Key.T) { NewTab(); return true; }
            if (ctrl && shift && key == Key.P) { if (startPage.Visibility != Visibility.Visible) ExportPdf(); return true; }
            if (!ctrl && !shift && (key == Key.F11 || (immersive && key == Key.Escape && findBar.Visibility != Visibility.Visible))) { ToggleImmersion(); return true; }
            return false;
        }
    }
}
