using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        // One independent, non-modal reader per tab group. An owned WPF window would
        // stay in front of the editor, making it awkward to edit and refresh a snapshot.
        private ParallelReader parallelReader;

        private void ShowParallelReading()
        {
            var host = Host;
            if (host.parallelReader == null)
            {
                var reader = new ParallelReader(host);
                host.parallelReader = reader;
                reader.Show();
            }
            else
            {
                if (host.parallelReader.WindowState == WindowState.Minimized) host.parallelReader.WindowState = WindowState.Normal;
                host.parallelReader.Activate();
            }
        }

        internal sealed class ParallelReader : Window
        {
            internal readonly MainWindow HostWindow;
            internal readonly CheckBox Sync = new CheckBox { Content = "按比例同步滚动", VerticalAlignment = VerticalAlignment.Center };
            internal ParallelPane First, Second;
            private ParallelPane active;
            private readonly Grid columns = new Grid();
            private bool closed;

            internal ParallelReader(MainWindow host)
            {
                HostWindow = host;
                Rect area = DesktopLayout.WorkArea(host);
                Width = Math.Min(1440, area.Width * .95);
                Height = Math.Min(920, area.Height * .93);
                MinWidth = Math.Min(Width, 700);
                MinHeight = Math.Min(Height, 380);
                Left = area.Left + (area.Width - Width) / 2;
                Top = area.Top + (area.Height - Height) / 2;
                Title = "左右并排阅读 — 墨读 Markdown";
                Language = ReaderTypography.Language;
                FontFamily = ReaderTypography.Interface;
                FontSize = 13;
                UseLayoutRounding = true;
                SetResourceReference(BackgroundProperty, "WindowBg");
                SetResourceReference(ForegroundProperty, "Text");
                AutomationProperties.SetAutomationId(this, "ParallelReader");

                var tools = new WrapPanel { Margin = new Thickness(14, 7, 12, 7) };
                var label = new TextBlock { Text = "只读快照", Margin = new Thickness(0,0,18,0),
                    VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
                label.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                tools.Children.Add(label);
                Sync.Margin = new Thickness(0,0,12,0);
                Sync.ToolTip = "以最近操作的一侧为准，另一侧跟随相同的阅读进度";
                Sync.Checked += delegate { Align(active); };
                tools.Children.Add(Sync);
                tools.Children.Add(TabAction("交换左右", Swap));
                tools.Children.Add(TabAction("均分宽度", Equalize));
                var refresh = TabAction("刷新两侧", RefreshBoth);
                refresh.ToolTip = "从原标签或磁盘重新读取，保留各侧阅读进度  F5";
                tools.Children.Add(refresh);
                tools.Children.Add(TabAction("返回主窗口", delegate
                {
                    if (host.WindowState == WindowState.Minimized) host.WindowState = WindowState.Normal;
                    host.Activate();
                }));
                var root = new DockPanel();
                root.SetResourceReference(DockPanel.BackgroundProperty, "WindowBg");
                DockPanel.SetDock(tools, Dock.Top);
                root.Children.Add(tools);
                root.Children.Add(columns);
                Content = root;

                double minPane = Math.Max(0, Math.Min(300, (MinWidth - 42) / 2));
                columns.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = minPane });
                columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                columns.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = minPane });
                var divider = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch,
                    ResizeBehavior = GridResizeBehavior.PreviousAndNext, ResizeDirection = GridResizeDirection.Columns,
                    ToolTip = "拖动调整宽度，双击恢复均分", KeyboardIncrement = 16 };
                divider.SetResourceReference(BackgroundProperty, "Splitter");
                divider.MouseEnter += delegate { divider.SetResourceReference(BackgroundProperty, "Accent"); };
                divider.MouseLeave += delegate { divider.SetResourceReference(BackgroundProperty, "Splitter"); };
                divider.MouseDoubleClick += delegate { Equalize(); };
                AutomationProperties.SetName(divider, "调整左右阅读区宽度");
                Grid.SetColumn(divider, 1);
                columns.Children.Add(divider);
                First = active = new ParallelPane(this);
                Second = new ParallelPane(this);
                columns.Children.Add(First.Panel);
                columns.Children.Add(Second.Panel);
                PlacePanes();

                PreviewKeyDown += ReaderKey;
                Activated += delegate { First.CheckSource(); Second.CheckSource(); };
                host.Closed += EditorClosed;
                Closed += delegate
                {
                    closed = true;
                    host.Closed -= EditorClosed;
                    if (host.parallelReader == this) host.parallelReader = null;
                    First.Stop();
                    Second.Stop();
                };

                var tabs = AvailableTabs();
                var left = tabs.Contains(host.activeTab) ? host.activeTab : tabs.Find(t => t.Host == host);
                if (left != null) First.ReadTab(left, false);
                var right = tabs.FindLast(t => t != left && t.Host == host);
                if (right != null) Second.ReadTab(right, false);
            }

            private void EditorClosed(object sender, EventArgs args) { if (!closed) Close(); }

            internal List<MainWindow> AvailableTabs()
            {
                var list = new List<MainWindow>();
                Predicate<MainWindow> valid = t => !t.windowClosed && t.startPage.Visibility != Visibility.Visible;
                list.AddRange(HostWindow.tabs.FindAll(valid));
                foreach (var window in ReaderApp.MainWindows)
                    if (window != HostWindow && window.tabHost == null && !window.windowClosed)
                        list.AddRange(window.tabs.FindAll(valid));
                return list;
            }

            internal void Restyle()
            {
                First.Restyle();
                Second.Restyle();
            }

            private void RefreshBoth() { First.Refresh(); Second.Refresh(); }
            private void Equalize() { columns.ColumnDefinitions[0].Width = columns.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star); }

            private void PlacePanes()
            {
                Grid.SetColumn(First.Panel, 0);
                Grid.SetColumn(Second.Panel, 2);
                First.SetSide("左");
                Second.SetSide("右");
            }

            internal void Swap()
            {
                // Move the existing viewers. Selections, zoom, pending reads and positions
                // belong to the document, including when columns have different widths.
                var other = Second;
                Second = First;
                First = other;
                var width = columns.ColumnDefinitions[0].Width;
                columns.ColumnDefinitions[0].Width = columns.ColumnDefinitions[2].Width;
                columns.ColumnDefinitions[2].Width = width;
                PlacePanes();
            }

            private ParallelPane Other(ParallelPane pane) { return pane == First ? Second : First; }

            internal void TakeFocus(ParallelPane pane) { active = pane; }

            internal void Align(ParallelPane from)
            {
                if (closed || Sync.IsChecked != true || from == null) return;
                var target = Other(from);
                if (target != null && from.CanScroll && target.CanScroll) target.Follow(from.Ratio);
            }

            internal void LayoutChanged() { Align(active); }

            private void ReaderKey(object sender, KeyEventArgs e)
            {
                var modifiers = Keyboard.Modifiers;
                var key = RealKey(e);
                if (OwnsComposition(e.Key, modifiers)) return;
                if (modifiers == ModifierKeys.None)
                {
                    if (key == Key.F5) RefreshBoth();
                    else if (key == Key.F6) Other(active).Viewer.Focus();
                    else if (key == Key.Escape) Close();
                    else return;
                }
                else if (modifiers == ModifierKeys.Control)
                {
                    if (key == Key.O) active.ChooseFile();
                    else if (key == Key.Add || key == Key.OemPlus) active.ZoomBy(10);
                    else if (key == Key.Subtract || key == Key.OemMinus) active.ZoomBy(-10);
                    else if (key == Key.D0 || key == Key.NumPad0) active.ZoomBy(0);
                    else if (key == Key.W) Close();
                    else return;
                }
                else return;
                e.Handled = true;
            }

            // Both pickers use a virtualized list. A long outline should not allocate
            // a WPF MenuItem per heading or disappear below the bottom of the screen.
            internal void Pick(Button anchor, string hint, IList<string> names, Action<int> accept)
            {
                var panel = new DockPanel { Margin = new Thickness(8) };
                var label = new TextBlock { Text = hint, Margin = new Thickness(2,0,0,6) };
                label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                DockPanel.SetDock(label, Dock.Top);
                panel.Children.Add(label);
                var input = new TextBox { Margin = new Thickness(0,0,0,6), ToolTip = hint };
                input.SetResourceReference(StyleProperty, "InputBox");
                AutomationProperties.SetName(input, hint);
                DockPanel.SetDock(input, Dock.Top);
                panel.Children.Add(input);
                var list = new ListBox { MaxHeight = Math.Min(310, ActualHeight * .48), MinHeight = 36 };
                list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "SidebarItem");
                list.SetResourceReference(BackgroundProperty, "Surface");
                list.BorderThickness = new Thickness(0);
                ScrollViewer.SetCanContentScroll(list, true);
                ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
                VirtualizingStackPanel.SetIsVirtualizing(list, true);
                VirtualizingStackPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
                AutomationProperties.SetName(list, hint);
                panel.Children.Add(list);
                var frame = new Border { Child = panel, Width = Math.Min(530, ActualWidth * .56),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7) };
                frame.SetResourceReference(Border.BackgroundProperty, "Surface");
                frame.SetResourceReference(Border.BorderBrushProperty, "BorderStrong");
                var popup = new Popup { Child = frame, PlacementTarget = anchor, Placement = PlacementMode.Bottom,
                    StaysOpen = false, AllowsTransparency = true };
                var mapping = new List<int>();
                Action filter = delegate
                {
                    mapping.Clear();
                    var rows = new List<string>();
                    string query = input.Text.Trim();
                    for (int i = 0; i < names.Count; ++i)
                        if (names[i].IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                        { mapping.Add(i); rows.Add(names[i]); }
                    list.ItemsSource = rows;
                    label.Text = rows.Count == 0 ? "未找到匹配项" : hint + "    " + rows.Count + " / " + names.Count;
                    if (rows.Count > 0) { list.SelectedIndex = 0; list.ScrollIntoView(rows[0]); }
                };
                Action choose = delegate
                {
                    if (list.SelectedIndex < 0 || !popup.IsOpen) return;
                    int index = mapping[list.SelectedIndex];
                    popup.IsOpen = false;
                    accept(index);
                };
                input.TextChanged += delegate { filter(); };
                list.PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
                {
                    var source = e.OriginalSource as DependencyObject;
                    if (source != null && ItemsControl.ContainerFromElement(list, source) is ListBoxItem) choose();
                };
                panel.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Escape) popup.IsOpen = false;
                    else if (e.Key == Key.Enter) choose();
                    else if (e.Key == Key.Down && input.IsKeyboardFocusWithin) list.Focus();
                    else return;
                    e.Handled = true;
                };
                popup.Opened += delegate { filter(); input.Focus(); };
                popup.Closed += delegate { if (!closed) anchor.Focus(); };
                popup.IsOpen = true;
            }
        }
    }
}
