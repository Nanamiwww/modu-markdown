using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;
using Forms = System.Windows.Forms;
using MdInline = CodexMarkdownReader.Markdown.Inline;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private enum LibraryPage { Files, Favorites, Backlinks }

        // One index per outer window. Tabs share its controls' state, not WPF visual elements.
        private sealed class LibrarySession
        {
            internal readonly LibraryPreferences Preferences = new LibraryPreferences();
            internal readonly HashSet<string> Expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal readonly HashSet<string> Changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal LibraryIndex Index;
            internal CancellationTokenSource Scan;
            internal string Query = "", Scanning;
            internal LibraryPage Page;
            internal LibraryScope Scope;
            internal bool RecentFirst;
            internal int HistoryRevision;
            internal LibrarySession() { Preferences.Load(); }
        }

        private LibrarySession sharedLibrary;
        private LibrarySession Library
        {
            get { return Host.sharedLibrary ?? (Host.sharedLibrary = new LibrarySession()); }
        }

        private TextBlock libraryTitle, libraryStatus, libraryHint, libraryPlaceholder;
        private Button libraryOpen, libraryRefresh, libraryFilter, libraryOrder;
        private RadioButton[] libraryPages;
        private TextBox libraryQuery;
        private ListBox libraryRows;
        private FrameworkElement libraryControls;
        private CancellationTokenSource librarySearch, libraryHover;
        private bool updatingLibrary;
        private string libraryVisiblePath;
        private Func<string> chooseLibraryFolder;

        private sealed class FolderOwner : Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            internal FolderOwner(Window owner) { Handle = new WindowInteropHelper(owner).Handle; }
        }

        private void OpenLibraryFolder()
        {
            string folder = chooseLibraryFolder();
            if (!String.IsNullOrWhiteSpace(folder)) StartLibrary(folder);
        }

        private string PickLibraryFolder()
        {
            using (var choose = new Forms.FolderBrowserDialog())
            {
                choose.Description = "选择本机文件夹作为资料库。墨读只在内存中建立索引。";
                choose.ShowNewFolderButton = false;
                if (Library.Index != null) choose.SelectedPath = Library.Index.Root;
                else if (LibraryFiles.Local(currentPath)) choose.SelectedPath = Path.GetDirectoryName(currentPath);
                return choose.ShowDialog(new FolderOwner(Host)) == Forms.DialogResult.OK ? choose.SelectedPath : null;
            }
        }

        private void ShowLibrary()
        {
            bool visible = libraryRows.IsVisible;
            SelectLibraryPane();
            if (visible || !libraryRows.IsVisible) RefreshLibraryPanel();
        }

        private void FocusLibrarySearch()
        {
            ShowLibrary();
            if (Library.Index == null) { libraryOpen.Focus(); return; }
            libraryQuery.Focus();
            libraryQuery.SelectAll();
        }

        private MenuItem LibraryMenu()
        {
            var state = Library;
            state.Preferences.Load();
            var menu = Item("资料库", null, null);
            menu.Icon = MenuIcon(Icons.Folder);
            menu.Items.Add(Item("打开文件夹…", "Ctrl+Alt+O", OpenLibraryFolder));
            menu.Items.Add(Item("搜索资料库", "Ctrl+Shift+F", FocusLibrarySearch));
            var recent = Item("最近的资料库", null, null);
            foreach (string path in state.Preferences.Recent)
            {
                string folder = path;
                var item = Item(LibraryFiles.DisplayName(folder).Replace("_", "__"), null, delegate { StartLibrary(folder); });
                item.ToolTip = folder;
                recent.Items.Add(item);
            }
            if (recent.Items.Count > 0)
            {
                recent.Items.Add(new Separator());
                recent.Items.Add(Item("清空最近资料库列表", null, delegate
                {
                    ClearLibraryHistory();
                }));
            }
            else recent.IsEnabled = false;
            menu.Items.Add(recent);
            if (state.Preferences.LastError != null || state.Preferences.Pending)
            {
                menu.Items.Add(Item("重试读取和保存资料库记录", null, delegate
                {
                    if (!state.Preferences.Retry()) LibraryPreferenceWarning();
                    else SetStatus("资料库记录已更新。", true);
                    RefreshLibraryPanel();
                }));
                if (state.Preferences.Damaged) menu.Items.Add(Item("备份并重建资料库记录…", null, delegate
                {
                    if (ThemedDialog.Show(Host, "重建资料库记录？", "原记录无法读取，将先备份原文件，再用本次待保存的更改重建。\n原文件中的收藏和最近资料库不会自动恢复。",
                        DialogIcon.Warning, new[] { "备份并重建", "取消" }, 1, 1) != 0) return;
                    string backup;
                    bool ok = state.Preferences.BackupAndRebuild(out backup);
                    ThemedDialog.Inform(Host, ok ? "已更新资料库记录" : "未能重建资料库记录",
                        (ok ? "已读取最新记录。" : state.Preferences.LastError) + (backup == null ? "" : "\n原文件备份位于 " + backup),
                        ok ? DialogIcon.Info : DialogIcon.Warning);
                    RefreshLibraryPanel();
                }));
            }
            if (state.Index != null)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(Item("检索与关系图…", null, ShowLibraryExplorer));
                menu.Items.Add(Item("浏览文件", null, delegate { SwitchLibraryPage(LibraryPage.Files); }));
                menu.Items.Add(Item("查看收藏", null, delegate { SwitchLibraryPage(LibraryPage.Favorites); }));
                menu.Items.Add(Item("查看本文的反向引用", null, delegate { SwitchLibraryPage(LibraryPage.Backlinks); }));
                if (currentPath != null && state.Index.ByPath.ContainsKey(currentPath))
                    menu.Items.Add(StarLibraryItem(currentPath));
                menu.Items.Add(new Separator());
                menu.Items.Add(CheckItem("按最近修改排序", null, state.RecentFirst, ToggleLibraryOrder));
                menu.Items.Add(Item(state.Scan == null ? "刷新资料库" : "停止扫描", null, RefreshLibrary));
                menu.Items.Add(Item("关闭资料库", null, CloseLibraryFolder));
            }
            return menu;
        }

        private void LibraryPreferenceWarning()
        {
            SetStatus("资料库更改尚未保存，请从「资料库」菜单重试。" + Library.Preferences.LastError, true);
        }

        private bool ClearLibraryHistory()
        {
            Library.HistoryRevision++;
            bool saved = Library.Preferences.ClearRecent();
            if (!saved) LibraryPreferenceWarning();
            RefreshLibraryPanel();
            foreach (MainWindow window in ReaderApp.MainWindows)
            {
                if (window.Host == Host || window.sharedLibrary == null) continue;
                window.sharedLibrary.HistoryRevision++;
                window.sharedLibrary.Preferences.ForgetHistory();
                if (window.activeTab != null) window.activeTab.RefreshLibraryPanel();
            }
            return saved;
        }

        private bool ConfirmLibraryStorage()
        {
            var prefs = Library.Preferences;
            if (!prefs.Pending || prefs.Retry()) return true;
            int answer = ThemedDialog.Show(Host, "资料库更改尚未保存", prefs.LastError +
                "\n收藏和最近资料库仍有未写入的更改。放弃后这些更改将丢失。",
                DialogIcon.Warning, new[] { "重试", "放弃更改", "取消退出" }, 2, 2);
            if (answer == 0 && !prefs.Retry()) { LibraryPreferenceWarning(); return false; }
            return answer == 0 || answer == 1;
        }

        private MenuItem StarLibraryItem(string path)
        {
            bool remove = Library.Preferences.Favorites.Contains(path);
            return Item(remove ? "取消收藏" : "收藏此文件", null, delegate
            {
                if (!Library.Preferences.Star(path, !remove)) LibraryPreferenceWarning();
                else if (!AppSettings.PrivateSession)
                {
                    foreach (MainWindow window in ReaderApp.MainWindows)
                    {
                        if (window.Host == Host || window.sharedLibrary == null) continue;
                        window.sharedLibrary.Preferences.Load();
                        window.RefreshActiveLibrary();
                    }
                }
                RefreshLibraryPanel();
            });
        }

        private void SwitchLibraryPage(LibraryPage page)
        {
            if (page == LibraryPage.Favorites) Library.Preferences.Load();
            Library.Page = page;
            Library.Query = "";
            ShowLibrary();
        }

        private void ToggleLibraryOrder()
        {
            Library.RecentFirst = !Library.RecentFirst;
            RefreshLibraryPanel();
        }

        private static void CancelLibraryWork(ref CancellationTokenSource job)
        {
            if (job == null) return;
            job.Cancel();
            job = null;
        }

        private void CloseLibraryFolder()
        {
            var state = Library;
            CancelLibraryWork(ref state.Scan);
            state.Index = null;
            state.Changed.Clear();
            state.Expanded.Clear();
            state.Scanning = null;
            state.Query = "";
            state.Page = LibraryPage.Files;
            RefreshLibraryPanel();
        }

        private void RefreshLibrary()
        {
            var state = Library;
            if (state.Scan != null)
            {
                CancelLibraryWork(ref state.Scan);
                state.Scanning = null;
                RefreshLibraryPanel();
                SetStatus("已停止扫描", true);
            }
            else if (state.Index != null) StartLibrary(state.Index.Root);
        }

        private void StartLibrary(string folder, bool incremental = false)
        {
            var state = Library;
            var host = Host;
            if (!incremental) SelectLibraryPane();
            CancelLibraryWork(ref state.Scan);
            var cts = state.Scan = new CancellationTokenSource();
            CancellationToken token = cts.Token;
            var previous = state.Index;
            int historyRevision = state.HistoryRevision;
            var changed = new HashSet<string>(state.Changed, StringComparer.OrdinalIgnoreCase);
            state.Changed.Clear();
            state.Scanning = "正在扫描文件夹…";
            host.RefreshActiveLibrary();
            Task.Run(delegate
            {
                LibraryIndex snapshot = null;
                string error = null;
                try
                {
                    snapshot = LibraryIndex.Build(folder, token, incremental ? previous : null, delegate(int count)
                    {
                        host.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                        {
                            if (host.windowClosed || state.Scan != cts) return;
                            state.Scanning = "正在索引 " + count + " 个文件…";
                            if (host.activeTab != null) host.activeTab.LibraryFooter(state.Scanning);
                        }));
                    }, changed);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { error = ex.Message; }
                host.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    cts.Dispose();
                    if (host.windowClosed || state.Scan != cts) return;
                    state.Scan = null;
                    state.Scanning = null;
                    if (snapshot != null)
                    {
                        state.Index = snapshot;
                        if (previous == null || !String.Equals(previous.Root, snapshot.Root, StringComparison.OrdinalIgnoreCase))
                        {
                            state.Page = LibraryPage.Files;
                            state.Query = "";
                            state.Expanded.Clear();
                        }
                        if (!incremental && historyRevision == state.HistoryRevision &&
                            !state.Preferences.Remember(snapshot.Root) && host.activeTab != null)
                            host.activeTab.LibraryPreferenceWarning();
                        state.Changed.RemoveWhere(path => !LibraryFiles.Inside(snapshot.Root, path));
                        if (state.Changed.Count != 0 && host.activeTab != null)
                        {
                            host.activeTab.StartLibrary(snapshot.Root, true);
                            return;
                        }
                    }
                    else if (error != null)
                    {
                        state.Changed.UnionWith(changed);
                        if (host.activeTab != null) host.activeTab.SetStatus("资料库扫描失败，" + error, true);
                    }
                    host.RefreshActiveLibrary();
                }));
            });
        }

        private void RefreshActiveLibrary()
        {
            if (activeTab != null && !activeTab.windowClosed) activeTab.RefreshLibraryPanel();
        }

        private void LibraryDocumentChanged(bool force = false)
        {
            var state = Host.sharedLibrary;
            if (state == null || libraryRows == null) return;
            var index = state.Index;
            if (force && currentPath != null && LinkPolicy.IsMarkdownPath(currentPath) &&
                (state.Scan != null || index != null && LibraryFiles.Inside(index.Root, currentPath)))
            {
                state.Changed.Add(currentPath);
                if (state.Scan == null) StartLibrary(index.Root, true);
                return;
            }
            if (index != null && state.Scan == null && LibraryFiles.Inside(index.Root, currentPath) &&
                LibraryFiles.CanOpen(currentPath, index.Root))
            {
                try
                {
                    LibraryDocument saved;
                    var meta = new FileInfo(currentPath);
                    if (meta.Exists && (!index.ByPath.TryGetValue(currentPath, out saved) ||
                        saved.Modified != meta.LastWriteTimeUtc || saved.Bytes != meta.Length))
                    {
                        StartLibrary(index.Root, true);
                        return;
                    }
                }
                catch (Exception) { }
            }
            if (libraryRows.IsVisible && !String.Equals(libraryVisiblePath, currentPath, StringComparison.OrdinalIgnoreCase))
                RefreshLibraryPanel();
        }

        private void LibraryClosed()
        {
            CancelLibraryWork(ref librarySearch);
            CancelLibraryWork(ref libraryHover);
            if (this == Host && sharedLibrary != null)
            {
                CancelLibraryWork(ref sharedLibrary.Scan);
                sharedLibrary.Index = null;
            }
        }

        private FrameworkElement BuildLibraryPane()
        {
            chooseLibraryFolder = PickLibraryFolder;
            var pane = new Grid { Focusable = true };
            AutomationProperties.SetName(pane, "本地资料库");
            AutomationProperties.SetAutomationId(pane, "LibraryPane");
            pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            pane.RowDefinitions.Add(new RowDefinition());
            pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new DockPanel { Margin = new Thickness(8, 1, 8, 2) };
            var more = MakeIconButton(Icons.More, "资料库选项与最近的资料库", "LibraryMore", delegate { ShowActions(LibraryMenu()); });
            DockPanel.SetDock(more, Dock.Right);
            header.Children.Add(more);
            libraryRefresh = MakeIconButton(Icons.Reload, "刷新资料库", "LibraryRefresh", delegate { RefreshLibrary(); });
            libraryRefresh.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(libraryRefresh, Dock.Right);
            header.Children.Add(libraryRefresh);
            libraryTitle = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(6,0,0,0), Text = "打开文件夹…" };
            var heading = new DockPanel();
            heading.Children.Add(Icons.Create(Icons.Folder, 14));
            heading.Children.Add(libraryTitle);
            libraryOpen = new Button { Content = heading, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Height = 29, Padding = new Thickness(6,0,4,0), ToolTip = "打开文件夹（Ctrl+Alt+O）" };
            libraryOpen.SetResourceReference(StyleProperty, "GhostButton");
            AutomationProperties.SetAutomationId(libraryOpen, "OpenLibraryFolder");
            AutomationProperties.SetName(libraryOpen, "打开文件夹");
            libraryOpen.Click += delegate { OpenLibraryFolder(); };
            header.Children.Add(libraryOpen);
            pane.Children.Add(header);

            var controls = new StackPanel { Margin = new Thickness(10, 3, 9, 0) };
            libraryControls = controls;
            libraryControls.Visibility = Visibility.Collapsed;
            var search = new Grid();
            libraryQuery = new TextBox { MaxLength = 256, Padding = new Thickness(8,0,54,0),
                ToolTip = "搜索整个资料库（Ctrl+Shift+F）\nEnter 打开第一项，Esc 清空" };
            libraryQuery.SetResourceReference(StyleProperty, "InputBox");
            AutomationProperties.SetAutomationId(libraryQuery, "LibrarySearch");
            AutomationProperties.SetName(libraryQuery, "搜索资料库");
            search.Children.Add(libraryQuery);
            libraryPlaceholder = new TextBlock { Text = "搜索资料库", IsHitTestVisible = false, FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9,0,54,0), TextTrimming = TextTrimming.CharacterEllipsis };
            libraryPlaceholder.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            search.Children.Add(libraryPlaceholder);
            libraryFilter = TabAction("全部 ▾", LibraryScopeMenu);
            libraryFilter.FontSize = 12;
            libraryFilter.Padding = new Thickness(6, 0, 6, 0);
            libraryFilter.ToolTip = "选择搜索范围";
            libraryFilter.HorizontalAlignment = HorizontalAlignment.Right;
            AutomationProperties.SetName(libraryFilter, "选择搜索范围");
            search.Children.Add(libraryFilter);
            controls.Children.Add(search);
            var modes = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
            libraryOrder = MakeIconButton(Icons.Clock, "按修改时间排序", "LibrarySort", delegate { ToggleLibraryOrder(); });
            libraryOrder.Width = 25;
            DockPanel.SetDock(libraryOrder, Dock.Right);
            modes.Children.Add(libraryOrder);
            var tabsGrid = new UniformGrid { Columns = 3 };
            libraryPages = new RadioButton[3];
            string[] names = { "文件", "收藏", "反链" };
            for (int n = 0; n < names.Length; n++)
            {
                var page = (LibraryPage)n;
                var tab = new RadioButton { Content = names[n], Padding = new Thickness(1, 0, 1, 0),
                    GroupName = "LibraryViews" + GetHashCode(), FontSize = 12 };
                tab.SetResourceReference(StyleProperty, "SegmentButton");
                tab.Click += delegate { SwitchLibraryPage(page); };
                AutomationProperties.SetName(tab, n == 2 ? "反向引用" : names[n]);
                if (n == 2) tab.ToolTip = "查看引用本文的位置";
                if (n == 1) tab.ToolTip = "右键文件可加入收藏";
                libraryPages[n] = tab;
                tabsGrid.Children.Add(tab);
            }
            modes.Children.Add(tabsGrid);
            controls.Children.Add(modes);
            var explorer = TabAction("检索与关系图…", ShowLibraryExplorer);
            explorer.HorizontalAlignment = HorizontalAlignment.Stretch;
            explorer.Margin = new Thickness(0, 4, 0, 0);
            explorer.ToolTip = "组合筛选正文、标签和属性，查看孤立文档与失效链接";
            AutomationProperties.SetAutomationId(explorer, "LibraryExplorer");
            controls.Children.Add(explorer);
            Grid.SetRow(controls, 1);
            pane.Children.Add(controls);

            libraryRows = new ListBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Padding = new Thickness(0, 4, 0, 4), IsTextSearchEnabled = false,
                ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(LibraryRowView)) } };
            libraryRows.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "SidebarItem");
            ScrollViewer.SetHorizontalScrollBarVisibility(libraryRows, ScrollBarVisibility.Disabled);
            ScrollViewer.SetCanContentScroll(libraryRows, true);
            VirtualizingPanel.SetIsVirtualizing(libraryRows, true);
            VirtualizingPanel.SetVirtualizationMode(libraryRows, VirtualizationMode.Recycling);
            VirtualizingPanel.SetScrollUnit(libraryRows, ScrollUnit.Pixel);
            AutomationProperties.SetAutomationId(libraryRows, "LibraryItems");
            AutomationProperties.SetName(libraryRows, "资料库文件与搜索结果");
            Grid.SetRow(libraryRows, 2);
            pane.Children.Add(libraryRows);
            libraryHint = MakeSidebarEmpty("");
            libraryHint.IsHitTestVisible = false;
            Grid.SetRow(libraryHint, 2);
            pane.Children.Add(libraryHint);
            libraryStatus = new TextBlock { Margin = new Thickness(13, 5, 10, 10), FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis };
            libraryStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            Grid.SetRow(libraryStatus, 3);
            pane.Children.Add(libraryStatus);

            libraryRows.PreviewMouseLeftButtonUp += LibraryClick;
            libraryRows.PreviewMouseRightButtonUp += LibraryContext;
            libraryRows.KeyDown += LibraryListKey;
            libraryQuery.TextChanged += delegate
            {
                if (updatingLibrary) return;
                Library.Query = libraryQuery.Text;
                RefreshLibraryPanel();
            };
            libraryQuery.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { libraryQuery.Clear(); e.Handled = true; }
                else if ((e.Key == Key.Enter || e.Key == Key.Down) && libraryRows.Items.Count > 0)
                {
                    e.Handled = true;
                    if (e.Key == Key.Enter) ActivateLibraryRow((LibraryRow)libraryRows.Items[0]);
                    else { libraryRows.SelectedIndex = 0; libraryRows.Focus(); }
                }
            };
            pane.IsVisibleChanged += delegate
            {
                if (pane.IsVisible) RefreshLibraryPanel();
                else { CancelLibraryWork(ref librarySearch); libraryRows.ItemsSource = null; }
            };
            root.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && RealKey(e) == Key.F)
                { e.Handled = true; FocusLibrarySearch(); }
                else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt) && RealKey(e) == Key.O)
                { e.Handled = true; OpenLibraryFolder(); }
            };
            return pane;
        }

        private void LibraryScopeMenu()
        {
            var menu = new ContextMenu();
            string[] names = { "全部", "文件名与标题", "正文" };
            for (int i = 0; i < names.Length; i++)
            {
                var scope = (LibraryScope)i;
                menu.Items.Add(CheckItem(names[i], null, Library.Scope == scope, delegate
                {
                    Library.Scope = scope;
                    RefreshLibraryPanel();
                    libraryQuery.Focus();
                }));
            }
            ShowMenu(menu, libraryFilter, PlacementMode.Bottom);
        }

        private void RefreshLibraryPanel()
        {
            if (windowClosed || libraryRows == null) return;
            var state = Library;
            var index = state.Index;
            CancelLibraryWork(ref librarySearch);
            if (libraryPane != null && libraryPane.Visibility == Visibility.Collapsed) return;
            libraryVisiblePath = currentPath;
            bool scanning = state.Scan != null;
            libraryTitle.Text = index == null ? "打开文件夹…" : index.Tree.Name;
            libraryOpen.ToolTip = index == null ? "打开文件夹（Ctrl+Alt+O）" : index.Root + "\n单击可切换资料库";
            libraryRefresh.Visibility = scanning || index != null ? Visibility.Visible : Visibility.Collapsed;
            libraryRefresh.Content = Icons.Create(scanning ? Icons.Close : Icons.Reload, 15);
            libraryRefresh.ToolTip = scanning ? "停止扫描" : "刷新资料库";
            AutomationProperties.SetName(libraryRefresh, (string)libraryRefresh.ToolTip);
            libraryControls.Visibility = index == null ? Visibility.Collapsed : Visibility.Visible;
            var rows = new List<LibraryRow>();
            if (index == null)
            {
                foreach (string folder in state.Preferences.Recent)
                    rows.Add(new LibraryRow { Recent = folder, Label = LibraryFiles.DisplayName(folder), Detail = folder });
                ShowLibraryRows(rows, scanning ? "正在建立资料库索引…" : "打开本机文件夹，浏览、搜索和收藏其中的 Markdown 文档。");
                LibraryFooter(rows.Count > 0 ? "最近的资料库" : "在本机建立临时索引");
                return;
            }
            updatingLibrary = true;
            try
            {
                if (libraryQuery.Text != state.Query) libraryQuery.Text = state.Query;
                libraryFilter.Content = (state.Scope == LibraryScope.All ? "全部" : state.Scope == LibraryScope.Body ? "正文" : "标题") + " ▾";
                libraryPlaceholder.Visibility = state.Query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                for (int i = 0; i < libraryPages.Length; i++)
                    libraryPages[i].IsChecked = state.Query.Trim().Length == 0 && (int)state.Page == i;
                libraryOrder.Content = Icons.Create(state.RecentFirst ? Icons.Outline : Icons.Clock, 14);
                libraryOrder.ToolTip = state.RecentFirst ? "返回按名称排列的文件夹树" : "按最近修改排序";
                AutomationProperties.SetName(libraryOrder, (string)libraryOrder.ToolTip);
            }
            finally { updatingLibrary = false; }

            if (state.Query.Trim().Length > 0) { SearchLibrary(index, state.Query.Trim()); return; }
            if (state.Page == LibraryPage.Backlinks)
            {
                List<LibraryHit> links;
                bool included = currentPath != null && index.ByPath.ContainsKey(currentPath);
                if (included && index.Incoming.TryGetValue(currentPath, out links))
                {
                    if (state.RecentFirst)
                    {
                        links = new List<LibraryHit>(links);
                        links.Sort(LibraryIndex.CompareRecent);
                    }
                    foreach (var hit in links) rows.Add(LibraryResultRow(hit, null));
                }
                ShowLibraryRows(rows, included ? "还没有其他文档链接到本文。" : "打开资料库中的文件即可查看反向引用。");
                LibraryFooter(rows.Count + " 处反向引用");
            }
            else
            {
                bool favorites = state.Page == LibraryPage.Favorites;
                if (favorites || state.RecentFirst)
                {
                    foreach (var file in state.RecentFirst ? index.ByTime : index.Files)
                    {
                        bool starred = state.Preferences.Favorites.Contains(file.FullPath);
                        if (!favorites || starred) rows.Add(new LibraryRow { Document = file, Label = file.Name, Starred = starred,
                            Detail = (state.RecentFirst ? file.Modified.ToLocalTime().ToString("MM-dd HH:mm") + " · " : "") + file.Relative });
                    }
                }
                else AddLibraryFolder(index.Tree, rows, 0, state);
                ShowLibraryRows(rows, favorites ? "右键单击文件，选择“收藏此文件”。" : "此文件夹没有可浏览的 Markdown 或文本文件。", true);
                LibraryFooter(favorites ? rows.Count + " 个收藏" : index.Files.Count + " 个文件" +
                    (state.RecentFirst ? " · 最近修改" : ""));
            }
        }

        private void LibraryFooter(string text)
        {
            var state = Library;
            var index = state.Index;
            if (index != null)
            {
                if (index.Truncated) text += " · 已达扫描上限";
                if (index.Partial > 0) text += " · " + index.Partial + " 个索引不完整";
                if (index.Skipped > 0) text += " · " + index.Skipped + " 个未读取";
            }
            libraryStatus.Text = state.Scanning ?? text;
            if (state.Preferences.LastError != null) libraryStatus.Text += " · 资料库记录异常，可在菜单中重试";
            libraryStatus.ToolTip = libraryStatus.Text + "\n索引仅保留在内存中。大于 2 MiB 的文件仅按名称检索。";
        }

        private void ShowLibraryRows(List<LibraryRow> rows, string hint, bool selectCurrent = false)
        {
            libraryRows.ItemsSource = rows;
            libraryHint.Text = hint;
            libraryHint.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (selectCurrent && currentPath != null)
            {
                var current = rows.Find(row => row.Document != null &&
                    String.Equals(row.Document.FullPath, currentPath, StringComparison.OrdinalIgnoreCase));
                if (current != null) { libraryRows.SelectedItem = current; libraryRows.ScrollIntoView(current); }
            }
        }

        private static void AddLibraryFolder(LibraryFolder folder, List<LibraryRow> rows, int depth, LibrarySession state)
        {
            foreach (var branch in folder.Folders)
            {
                bool expanded = state.Expanded.Contains(branch.FullPath);
                rows.Add(new LibraryRow { Folder = branch, Label = branch.Name, Depth = depth, Expanded = expanded });
                if (expanded) AddLibraryFolder(branch, rows, depth + 1, state);
            }
            foreach (var file in folder.Files)
                rows.Add(new LibraryRow { Document = file, Label = file.Name, Depth = depth,
                    Starred = state.Preferences.Favorites.Contains(file.FullPath) });
        }

        private LibraryRow LibraryResultRow(LibraryHit hit, string query)
        {
            return new LibraryRow { Document = hit.Document, Label = hit.Document.Name, Query = query,
                Detail = hit.Kind + (hit.Line < 0 ? "" : " · 第 " + (hit.Line + 1) + " 行") +
                    (hit.Document.Relative == hit.Document.Name ? "" : " · " + Path.GetDirectoryName(hit.Document.Relative)),
                Starred = Library.Preferences.Favorites.Contains(hit.Document.FullPath), Context = hit.Context, Line = hit.Line };
        }

        private void SearchLibrary(LibraryIndex index, string text)
        {
            var cts = librarySearch = new CancellationTokenSource();
            var token = cts.Token;
            LibraryScope scope = Library.Scope;
            bool recentFirst = Library.RecentFirst;
            libraryRows.ItemsSource = null;
            libraryHint.Visibility = Visibility.Collapsed;
            LibraryFooter("正在搜索…");
            Task.Run(async delegate
            {
                List<LibraryHit> hits = null;
                try
                {
                    await Task.Delay(index.HasUncachedText && scope != LibraryScope.Headings ? 350 : 190, token).ConfigureAwait(false);
                    hits = index.Search(text, scope, recentFirst, token);
                }
                catch (OperationCanceledException) { }
                catch (Exception) { }
                await Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    cts.Dispose();
                    if (windowClosed || librarySearch != cts) return;
                    librarySearch = null;
                    if (hits == null) { LibraryFooter("无法搜索，请刷新资料库"); return; }
                    var rows = new List<LibraryRow>();
                    foreach (var hit in hits)
                    {
                        if (rows.Count == LibraryIndex.MaxHits) break;
                        rows.Add(LibraryResultRow(hit, text));
                    }
                    ShowLibraryRows(rows, "没有匹配项。试试其他关键词或扩大搜索范围。");
                    LibraryFooter(hits.Count > rows.Count ? "显示前 " + rows.Count + " 项" : rows.Count + " 个结果");
                }));
            });
        }

        private LibraryRow LibraryRowAt(MouseButtonEventArgs e)
        {
            var origin = e.OriginalSource as DependencyObject;
            var item = origin == null ? null : ItemsControl.ContainerFromElement(libraryRows, origin) as ListBoxItem;
            return item == null ? null : item.DataContext as LibraryRow;
        }

        private void LibraryClick(object sender, MouseButtonEventArgs e)
        {
            var row = LibraryRowAt(e);
            if (row == null) return;
            e.Handled = true;
            ActivateLibraryRow(row);
        }

        private void LibraryContext(object sender, MouseButtonEventArgs e)
        {
            var row = LibraryRowAt(e);
            if (row == null || row.Document == null) return;
            e.Handled = true;
            libraryRows.SelectedItem = row;
            ShowLibraryContext(row);
        }

        private void ShowLibraryContext(LibraryRow row)
        {
            var menu = new ContextMenu();
            menu.Items.Add(Item("打开", "Enter", delegate { ActivateLibraryRow(row); }));
            menu.Items.Add(StarLibraryItem(row.Document.FullPath));
            menu.Items.Add(Item("查看反向引用", null, delegate
            {
                if (OpenLibraryDocument(row.Document.FullPath, null, row.Line))
                    Host.activeTab.SwitchLibraryPage(LibraryPage.Backlinks);
            }));
            ShowMenu(menu, libraryRows, PlacementMode.MousePoint);
        }

        private void LibraryListKey(object sender, KeyEventArgs e)
        {
            var row = libraryRows.SelectedItem as LibraryRow;
            if (row == null) return;
            if (e.Key == Key.Enter || e.Key == Key.Space ||
                (row.Folder != null && ((e.Key == Key.Right && !row.Expanded) || (e.Key == Key.Left && row.Expanded))))
            {
                e.Handled = true;
                ActivateLibraryRow(row);
            }
            else if (row.Document != null && (e.Key == Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
            {
                e.Handled = true;
                ShowLibraryContext(row);
            }
        }

        private void ActivateLibraryRow(LibraryRow row)
        {
            if (row.Recent != null) { StartLibrary(row.Recent); return; }
            if (row.Folder != null)
            {
                if (!Library.Expanded.Add(row.Folder.FullPath)) Library.Expanded.Remove(row.Folder.FullPath);
                RefreshLibraryPanel();
                foreach (LibraryRow candidate in libraryRows.Items)
                    if (candidate.Folder == row.Folder)
                    {
                        libraryRows.SelectedItem = candidate;
                        libraryRows.ScrollIntoView(candidate);
                        libraryRows.Focus();
                        break;
                    }
                return;
            }
            OpenLibraryDocument(row.Document.FullPath, null, row.Line);
        }

        private bool CanOpenLibraryDocument(string path)
        {
            var index = Library.Index;
            string root = index != null && LibraryFiles.Inside(index.Root, path) ? index.Root :
                String.IsNullOrEmpty(currentPath) ? null : Path.GetDirectoryName(currentPath);
            return root != null && LibraryFiles.CanOpen(path, root);
        }

        private bool OpenLibraryDocument(string path, string fragment, int line)
        {
            if (!CanOpenLibraryDocument(path))
            {
                SetStatus("文件已移动、不可用或不符合本地链接安全规则，请刷新资料库。", true);
                return false;
            }
            return OpenDocumentTab(path, fragment, line);
        }

        private void ConfigureWikiLink(Hyperlink link, MdInline inline)
        {
            string target = inline.WikiTarget;
            AutomationProperties.SetName(link, MdInline.PlainText(inline.Children));
            AutomationProperties.SetHelpText(link, "打开双向链接 " + target);
            link.ToolTip = target;
            ToolTipService.SetShowDuration(link, 15000);
            link.MouseEnter += delegate { link.TextDecorations = TextDecorations.Underline; };
            link.MouseLeave += delegate { link.TextDecorations = null; CancelLibraryWork(ref libraryHover); };
            link.ToolTipOpening += delegate
            {
                var text = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 330, Text = target };
                link.ToolTip = text;
                WikiPreview(target, text);
            };
            link.Click += delegate
            {
                if (target.StartsWith("#", StringComparison.Ordinal))
                {
                    PushHistory();
                    ScrollToAnchor(target.Substring(1).Trim());
                    return;
                }
                string fragment;
                bool ambiguous;
                var index = Host.sharedLibrary == null ? null : Host.sharedLibrary.Index;
                string path;
                if (index != null && LibraryFiles.Inside(index.Root, currentPath))
                {
                    var doc = index.Resolve(currentPath, target, out fragment, out ambiguous);
                    if (ambiguous) { SetStatus("有多个同名文件，请在双向链接中补充文件夹或扩展名。", true); return; }
                    path = doc == null ? null : doc.FullPath;
                }
                else path = LibraryFiles.Beside(currentPath, target, out fragment);
                if (path == null) { SetStatus("找不到双向链接目标。请检查路径，或打开并刷新对应的资料库。", true); return; }
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && CanOpenLibraryDocument(path))
                    ReaderApp.OpenInNewWindow(path, null, fragment);
                else OpenLibraryDocument(path, fragment, -1);
            };
        }

        private void WikiPreview(string target, TextBlock text)
        {
            CancelLibraryWork(ref libraryHover);
            var index = Host.sharedLibrary == null ? null : Host.sharedLibrary.Index;
            if (index != null && LibraryFiles.Inside(index.Root, currentPath))
            {
                string fragment;
                bool ambiguous;
                var doc = index.Resolve(currentPath, target, out fragment, out ambiguous);
                text.Text = doc == null ? (ambiguous ? "存在同名文档，请补充路径。" : "资料库中找不到 " + target) :
                    doc.Describe(fragment) + "\n\n单击打开 · Ctrl + 单击在新窗口打开";
                return;
            }
            if (target.StartsWith("#", StringComparison.Ordinal))
            {
                text.Text = "跳转到本文 " + target;
                return;
            }
            string sourcePath = currentPath;
            var cts = libraryHover = new CancellationTokenSource();
            var token = cts.Token;
            Task.Run(delegate
            {
                string previewText = "找不到目标，请打开对应的资料库。";
                try
                {
                    string fragment;
                    string file = LibraryFiles.Beside(sourcePath, target, out fragment);
                    if (file != null)
                    {
                        string content = LibraryFiles.ReadText(file, token, Path.GetDirectoryName(sourcePath));
                        previewText = Path.GetFileName(file) + "\n\n" + LibraryDocument.Excerpt(content, 0, 240);
                    }
                }
                catch (Exception) { }
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    cts.Dispose();
                    if (libraryHover != cts) return;
                    libraryHover = null;
                    if (!windowClosed && currentPath == sourcePath) text.Text = previewText;
                }));
            });
        }
    }
}
