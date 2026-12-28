using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private void ShowLibraryExplorer()
        {
            var index = Library.Index;
            if (index == null) { ShowLibrary(); return; }
            reviewModalDepth++;
            try
            {
                var content = new DockPanel { Margin = new Thickness(16) };
                var dialog = IndexWindow("资料库检索与关系图  ·  " + index.Tree.Name, 1080, 710, content);
                dialog.MinWidth = Math.Min(dialog.Width, 760);
                dialog.MinHeight = Math.Min(dialog.Height, 480);
                LibraryDocument selected = null;
                int line = -1;
                using (var panel = new LibraryExplorer(this, index, content, delegate(LibraryDocument doc, int at)
                {
                    selected = doc;
                    line = at;
                    dialog.Close();
                }))
                {
                    dialog.Loaded += delegate { panel.Query.Focus(); panel.Query.SelectAll(); };
                    dialog.ShowDialog();
                }
                if (windowClosed || selected == null) return;
                if (Library.Index != index)
                {
                    SetStatus("资料库已更新，请重新检索并核对目标。", true);
                    return;
                }
                OpenLibraryDocument(selected.FullPath, null, line);
            }
            catch (Exception ex) { ThemedDialog.Inform(Host, "无法显示资料库", ex.Message, DialogIcon.Warning); }
            finally { reviewModalDepth--; ResumeExternalCheck(); }
        }

        private sealed partial class LibraryExplorer : IDisposable
        {
            private readonly MainWindow owner;
            private readonly LibraryIndex index;
            private readonly Action<LibraryDocument,int> open;
            private readonly Palette colors = ReaderApp.Palette ?? Palette.Create(false);
            internal readonly TextBox Query, Relative, Property;
            internal readonly ComboBox Scope, Kind, Tag;
            internal readonly CheckBox MatchCase, Favorite, Recent;
            internal readonly ListBox Results;
            internal readonly Button Jump;
            private readonly TextBlock status, queryLabel;
            private CancellationTokenSource job;
            private bool updating;
            internal bool Pending { get { return job != null; } }

            internal LibraryExplorer(MainWindow page, LibraryIndex snapshot, DockPanel content,
                Action<LibraryDocument,int> activate)
            {
                owner = page;
                index = snapshot;
                open = activate;
                content.LastChildFill = true;
                var top = new StackPanel();
                DockPanel.SetDock(top, Dock.Top);
                content.Children.Add(top);
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                top.Children.Add(row);
                queryLabel = Label("全文检索");
                row.Children.Add(queryLabel);
                Scope = Choice("搜索范围", 128, new[] { "全部", "文件名与标题", "正文" });
                Scope.SelectedIndex = (int)owner.Library.Scope;
                DockPanel.SetDock(Scope, Dock.Right);
                row.Children.Add(Scope);
                Query = Field("检索已保存的 Markdown 文档", "ExplorerQuery", Double.NaN);
                Query.Text = page.Library.Query;
                Query.MaxLength = 256;
                row.Children.Add(Query);

                var filters = new WrapPanel();
                top.Children.Add(filters);
                Kind = Choice("链接状态", 104, new[] { "所有文档", "孤立文档", "失效链接", "含入链", "含出链", "部分索引" });
                AutomationProperties.SetAutomationId(Kind, "ExplorerKind");
                filters.Children.Add(Kind);
                var labels = new List<string> { "全部标签" };
                labels.AddRange(index.AllTags);
                Tag = Choice("按标签筛选", 125, labels);
                AutomationProperties.SetAutomationId(Tag, "ExplorerTag");
                filters.Children.Add(Tag);
                Relative = Field("文件夹或相对路径的一部分", "ExplorerPath", 140);
                Property = Field("输入属性名，或输入 属性名=值 进行精确匹配", "ExplorerProperty", 150);
                var keys = new List<string>();
                foreach (string key in index.PropertyKeys)
                {
                    if (keys.Count == 10) { keys.Add("…"); break; }
                    keys.Add(key);
                }
                if (keys.Count > 0) Property.ToolTip += "\n已有属性包括 " + String.Join("、", keys);
                filters.Children.Add(Labeled("路径", Relative));
                filters.Children.Add(Labeled("属性", Property));
                var reset = TabAction("清除筛选", Reset);
                reset.VerticalAlignment = VerticalAlignment.Center;
                filters.Children.Add(reset);

                var options = new WrapPanel { Margin = new Thickness(0, 6, 0, 8) };
                MatchCase = Flag("区分大小写");
                Favorite = Flag("仅收藏");
                Recent = Flag("最近修改优先");
                Recent.IsChecked = page.Library.RecentFirst;
                options.Children.Add(MatchCase);
                options.Children.Add(Favorite);
                options.Children.Add(Recent);
                var help = Label("属性支持 键=值  ·  标签来自文首属性与正文 #标签");
                help.FontSize = 12;
                help.ToolTip = "读取文首 YAML 顶层标量、简单列表和 tags、tag、标签 字段。正文跳过代码、公式和链接。";
                options.Children.Add(help);
                top.Children.Add(options);

                var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
                DockPanel.SetDock(bottom, Dock.Bottom);
                content.Children.Add(bottom);
                Jump = TabAction("打开并定位", OpenSelected);
                Jump.SetResourceReference(StyleProperty, "PrimaryButton");
                AutomationProperties.SetAutomationId(Jump, "ExplorerOpen");
                DockPanel.SetDock(Jump, Dock.Right);
                bottom.Children.Add(Jump);
                status = Label("");
                status.TextWrapping = TextWrapping.Wrap;
                status.FontSize = 12;
                bottom.Children.Add(status);
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(47, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(53, GridUnitType.Star) });
                content.Children.Add(grid);
                Results = new ListBox { Background = colors["Surface"], Foreground = colors["Text"],
                    BorderBrush = colors["Border"], HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(LibraryRowView)) } };
                Results.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "SidebarItem");
                ScrollViewer.SetHorizontalScrollBarVisibility(Results, ScrollBarVisibility.Disabled);
                VirtualizingPanel.SetIsVirtualizing(Results, true);
                VirtualizingPanel.SetVirtualizationMode(Results, VirtualizationMode.Recycling);
                AutomationProperties.SetName(Results, "资料库检索结果");
                AutomationProperties.SetAutomationId(Results, "ExplorerResults");
                grid.Children.Add(Results);
                FrameworkElement detail = BuildGraph();
                Grid.SetColumn(detail, 1);
                grid.Children.Add(detail);
                Results.SelectionChanged += delegate
                {
                    var hit = Results.SelectedItem as LibraryRow;
                    SetGraphRoot(hit == null ? null : hit.Document, hit == null ? -1 : hit.Line);
                };
                Results.PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
                {
                    if (ItemsControl.ContainerFromElement(Results, e.OriginalSource as DependencyObject) == null) return;
                    var hit = Results.SelectedItem as LibraryRow;
                    if (hit != null && (hit.Document != Center || hit.Line != SourceLine)) SetGraphRoot(hit.Document, hit.Line);
                };
                Results.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs e)
                {
                    var item = ItemsControl.ContainerFromElement(Results, e.OriginalSource as DependencyObject) as ListBoxItem;
                    if (item != null) OpenResult(item.DataContext as LibraryRow);
                };
                foreach (var box in new[] { Query, Property, Relative }) box.TextChanged += delegate { Search(); };
                foreach (var combo in new[] { Tag, Kind, Scope }) combo.SelectionChanged += delegate { Search(); };
                foreach (var check in new[] { MatchCase, Favorite, Recent }) check.Click += delegate { Search(); };
                content.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter && (Query.IsKeyboardFocusWithin || Results.IsKeyboardFocusWithin ||
                        Property.IsKeyboardFocusWithin || Relative.IsKeyboardFocusWithin))
                    { e.Handled = true; OpenResult(Results.SelectedItem as LibraryRow); }
                };
                Search();
            }

            private TextBlock Label(string value)
            {
                return new TextBlock { Text = value, Foreground = colors["Muted"], VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0) };
            }

            private FrameworkElement Labeled(string label, Control field)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(Label(label));
                row.Children.Add(field);
                return row;
            }

            private static TextBox Field(string help, string id, double width)
            {
                TextBox text = IndexSearch(help);
                text.Margin = new Thickness(0, 0, 9, 0);
                text.Width = width;
                text.MaxLength = 600;
                AutomationProperties.SetAutomationId(text, id);
                return text;
            }

            private static ComboBox Choice(string title, double width, System.Collections.IEnumerable choices)
            {
                var combo = new ComboBox { ItemsSource = choices, SelectedIndex = 0, Height = 31, Width = width,
                    ToolTip = title, Foreground = SystemColors.ControlTextBrush, VerticalContentAlignment = VerticalAlignment.Center,
                    ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel))),
                    Margin = new Thickness(0, 0, 9, 0) };
                VirtualizingPanel.SetIsVirtualizing(combo, true);
                ScrollViewer.SetCanContentScroll(combo, true);
                AutomationProperties.SetName(combo, title);
                return combo;
            }

            private CheckBox Flag(string title)
            {
                return new CheckBox { Content = title, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = colors["Text"], Margin = new Thickness(0, 2, 15, 2) };
            }

            private void Reset()
            {
                updating = true;
                Query.Clear(); Relative.Clear(); Property.Clear();
                Tag.SelectedIndex = Kind.SelectedIndex = Scope.SelectedIndex = 0;
                Favorite.IsChecked = MatchCase.IsChecked = Recent.IsChecked = false;
                updating = false;
                Search();
                Query.Focus();
            }

            public void Dispose() { CancelLibraryWork(ref job); }

            // The graph can be centred on a neighbour while the original search hit remains
            // selected in the list. A list gesture always opens the actual row and source line.
            internal void OpenResult(LibraryRow row)
            {
                if (row != null && job == null && Results.Items.Contains(row)) open(row.Document, row.Line);
            }

            private void Search()
            {
                if (updating) return;
                CancelLibraryWork(ref job);
                var request = job = new CancellationTokenSource();
                var token = request.Token;
                var dispatcher = owner.Dispatcher;
                string query = Query.Text.Trim();
                var filter = new LibraryFilter { Tag = Tag.SelectedIndex <= 0 ? "" : (string)Tag.SelectedItem,
                    Relative = Relative.Text.Trim(), Property = Property.Text.Trim(), Kind = (LibrarySelection)Kind.SelectedIndex,
                    CaseSensitive = MatchCase.IsChecked == true, Favorites = Favorite.IsChecked == true ?
                    new HashSet<string>(owner.Library.Preferences.Favorites, StringComparer.OrdinalIgnoreCase) : null };
                bool issues = filter.Kind == LibrarySelection.Problems;
                Scope.IsEnabled = !issues;
                queryLabel.Text = issues ? "来源或链接" : "全文检索";
                Query.ToolTip = issues ? "在来源路径、链接目标和问题类型中检索" : "检索已保存的文档，双击或回车定位原行";
                LibraryScope scope = (LibraryScope)Scope.SelectedIndex;
                bool recent = Recent.IsChecked == true;
                Results.ItemsSource = null;
                SetGraphRoot(null, -1);
                status.Text = "正在检索…";
                Task.Run(async delegate
                {
                    List<LibraryHit> hits = null;
                    try
                    {
                        await Task.Delay(140, token).ConfigureAwait(false);
                        hits = index.Search(query, scope, recent, token, filter);
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception) { }
                    if (dispatcher.HasShutdownStarted) { request.Dispose(); return; }
                    await dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                    {
                        request.Dispose();
                        if (job != request || owner.windowClosed) return;
                        job = null;
                        SetGraphRoot(null, -1);
                        if (hits == null || owner.Library.Index != index)
                        { status.Text = "检索未完成或资料库已更新，请刷新后重试。"; return; }
                        var rows = new List<LibraryRow>();
                        foreach (var hit in hits)
                        {
                            if (rows.Count == LibraryIndex.MaxHits) break;
                            rows.Add(owner.LibraryResultRow(hit, query));
                        }
                        Results.ItemsSource = rows;
                        if (rows.Count > 0)
                        {
                            int current = query.Length == 0 && filter.Kind == LibrarySelection.All ?
                                rows.FindIndex(r => String.Equals(r.Document.FullPath, owner.currentPath, StringComparison.OrdinalIgnoreCase)) : -1;
                            Results.SelectedIndex = Math.Max(0, current);
                            Results.ScrollIntoView(Results.SelectedItem);
                        }
                        status.Text = (hits.Count > rows.Count ? "显示前 " + rows.Count + " 项" : rows.Count + " 项") +
                            "  ·  " + index.Files.Count + " 个文件" + (index.Truncated ? "  ·  已达扫描上限" : "") +
                            (index.Partial > 0 ? "  ·  " + index.Partial + " 个部分索引" : "") +
                            (index.Skipped > 0 ? "  ·  " + index.Skipped + " 个未读取" : "") +
                            (issues ? "\n只核对库内文档链接与标题，网络、附件、库外及动态锚点不检查。" :
                             filter.Kind == LibrarySelection.Isolated ? "\n孤立指本次索引内没有连向其他文档的入链和出链。" :
                             "\n按上次扫描的磁盘内容检索，大于 2 MiB 的文件只收录文件名。");
                    }));
                });
            }
        }
    }
}
