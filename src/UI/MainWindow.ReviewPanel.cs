using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private ReviewPanel reviewPanel;

        private void ReviewManageMarks()
        {
            if (reviewPanel != null) { ReviewClosePanel(true); return; }
            ReviewSyncMarks();
            if (!ReviewEnsureReadable()) return;
            reviewPanel = new ReviewPanel(this);
            Grid.SetRow(reviewPanel, 2);
            Panel.SetZIndex(reviewPanel, 20);
            root.Children.Add(reviewPanel);
            root.SizeChanged += ReviewSizePanel;
            sidebarPanel.SizeChanged += ReviewSizePanel;
            ReviewSizePanel(null, null);
            reviewPanel.Refresh();
            reviewPanel.Search.Focus();
        }

        private void ReviewSizePanel(object sender, SizeChangedEventArgs e)
        {
            if (reviewPanel == null) return;
            double width = Math.Min(380, Math.Max(304, root.ActualWidth * .28));
            reviewPanel.Width = width;
            // Keep enough space for both reading panes. On compact windows the
            // panel floats over the page and dismisses itself when a reader jumps.
            bool dock = root.ActualWidth - sidebarColumn.ActualWidth - width >= 480;
            contentGrid.Margin = new Thickness(0, 0, dock ? width : 0, 0);
        }

        private void ReviewClosePanel(bool focus)
        {
            if (reviewPanel == null) return;
            root.SizeChanged -= ReviewSizePanel;
            sidebarPanel.SizeChanged -= ReviewSizePanel;
            root.Children.Remove(reviewPanel);
            reviewPanel = null;
            contentGrid.Margin = new Thickness();
            if (focus) FocusPrimaryPane();
        }

        private void ReviewMoveMark(ReviewMark old)
        {
            var moved = ReviewAtCursor(old.Bookmark);
            if (moved == null) { ThemedDialog.Inform(Host, "无法定位", "当前文档为空。", DialogIcon.Info); return; }
            if (moved.Bookmark && reviewMarks.Exists(m => m.Bookmark && m.Id != old.Id && m.Line == moved.Line))
            {
                ThemedDialog.Inform(Host, "此行已有书签", "请选择其他位置，或先移除原书签。", DialogIcon.Info);
                return;
            }
            moved.Id = old.Id;
            moved.Note = old.Note;
            moved.Hue = old.Hue;
            moved.Underline = old.Underline;
            string change = old.Quote.Length != 0 && moved.Quote.Length == 0 ? "\n原摘录将替换为段落标记。" : "";
            if (ThemedDialog.Show(Host, "移动标记？", "将此标记移到第 " + (moved.Line + 1) + " 行。\n" + ReviewSnippet(moved) + change,
                DialogIcon.Question, new[] { "移动", "取消" }, 1, 1) == 0) ReviewChangeMark(Host, old, moved);
        }

        private sealed class ReviewPanel : Border
        {
            private readonly MainWindow page;
            private readonly ReviewList list = new ReviewList();
            private readonly TextBlock count, empty;
            private readonly Button edit, move, remove, jump, kindButton, colorButton;
            private List<ReviewEntry> entries;
            internal readonly TextBox Search;
            internal ReviewFilter Kind;
            internal ReviewHue? Hue;

            internal ReviewPanel(MainWindow page)
            {
                this.page = page;
                HorizontalAlignment = HorizontalAlignment.Right;
                SetResourceReference(BackgroundProperty, "Sidebar");
                SetResourceReference(BorderBrushProperty, "Border");
                BorderThickness = new Thickness(1, 0, 0, 0);
                Padding = new Thickness(10, 9, 10, 6);
                AutomationProperties.SetName(this, "书签与批注面板");
                var content = new DockPanel();
                Child = content;
                var header = new DockPanel { Margin = new Thickness(3, 0, 0, 8) };
                var close = TabAction("关闭", delegate { page.ReviewClosePanel(true); });
                var refresh = TabAction("刷新", delegate { page.ReviewSyncMarks(); page.ReviewEnsureReadable(); });
                DockPanel.SetDock(close, Dock.Right);
                DockPanel.SetDock(refresh, Dock.Right);
                header.Children.Add(close);
                header.Children.Add(refresh);
                var title = ReviewWindow.LabelText("书签与批注", "Text");
                title.FontSize = 15;
                title.FontWeight = FontWeights.SemiBold;
                header.Children.Add(title);
                DockPanel.SetDock(header, Dock.Top);
                content.Children.Add(header);

                Search = ReviewTextBox("搜索类型、行号、摘录和批注");
                Search.MaxLength = 256;
                Search.ToolTip = "搜索类型、行号、摘录和批注";
                AutomationProperties.SetAutomationId(Search, "ReviewSearch");
                var placeholder = ReviewWindow.LabelText("搜索类型、行号、摘录和批注", "Muted");
                placeholder.IsHitTestVisible = false;
                placeholder.Margin = new Thickness(10, 0, 6, 0);
                var searchBox = new Grid();
                searchBox.Children.Add(Search);
                searchBox.Children.Add(placeholder);
                DockPanel.SetDock(searchBox, Dock.Top);
                content.Children.Add(searchBox);
                Search.TextChanged += delegate
                {
                    placeholder.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                    Filter();
                };
                var filters = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
                kindButton = TabAction("全部类型 ▾", delegate { ChooseFilter(false); });
                colorButton = TabAction("全部颜色 ▾", delegate { ChooseFilter(true); });
                var export = TabAction("导出…", delegate { page.ReviewExport(true); });
                export.ToolTip = "将筛选结果导出为独立的 Markdown 汇总，可勾选其他标签";
                DockPanel.SetDock(export, Dock.Right);
                filters.Children.Add(export);
                filters.Children.Add(kindButton);
                filters.Children.Add(colorButton);
                DockPanel.SetDock(filters, Dock.Top);
                content.Children.Add(filters);
                count = ReviewWindow.LabelText("", "Muted");
                count.Margin = new Thickness(4, 0, 4, 6);
                count.FontSize = 12;
                DockPanel.SetDock(count, Dock.Top);
                content.Children.Add(count);

                var actions = new UniformGrid { Rows = 1, Margin = new Thickness(0, 5, 0, 0) };
                edit = TabAction("编辑", delegate
                {
                    WithCurrent(delegate(ReviewMark mark)
                    {
                        var copy = ReviewMark.Read(mark.Serialize());
                        copy.Line = mark.Line;
                        page.ReviewEditMark(page.Host, copy, mark);
                    });
                });
                move = TabAction("重定位", delegate { WithCurrent(page.ReviewMoveMark); });
                move.ToolTip = "先在正文选好新位置，再将选中的标记移到当前位置";
                remove = TabAction("删除", delegate
                {
                    WithCurrent(delegate(ReviewMark mark)
                    {
                        if (ThemedDialog.Show(page.Host, "删除这条标记？", "删除后无法撤销，原文保持不变。",
                            DialogIcon.Warning, new[] { "删除", "取消" }, 1, 1) == 0) page.ReviewChangeMark(page.Host, mark, null);
                    });
                });
                jump = TabAction("跳转", Jump);
                foreach (Button b in new[] { edit, move, remove, jump })
                {
                    b.Padding = new Thickness(2, 0, 2, 0);
                    actions.Children.Add(b);
                }
                DockPanel.SetDock(actions, Dock.Bottom);
                content.Children.Add(actions);

                var area = new Grid();
                area.Children.Add(list);
                empty = ReviewWindow.LabelText("", "Muted");
                empty.TextWrapping = TextWrapping.Wrap;
                empty.TextAlignment = TextAlignment.Center;
                empty.IsHitTestVisible = false;
                empty.Margin = new Thickness(16);
                area.Children.Add(empty);
                content.Children.Add(area);
                list.SelectionChanged += delegate { UpdateActions(); };
                list.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs e)
                {
                    if (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) != null) Jump();
                };
                PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Escape)
                    {
                        if (Search.Text.Length > 0) Search.Clear();
                        else page.ReviewClosePanel(true);
                        e.Handled = true;
                    }
                    else if (e.Key == Key.Enter && (Search.IsKeyboardFocusWithin || list.IsKeyboardFocusWithin))
                    { Jump(); e.Handled = true; }
                };
            }

            private void ChooseFilter(bool colors)
            {
                Button button = colors ? colorButton : kindButton;
                var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
                int size = colors ? ReviewEntry.Hues.Length + 1 : ReviewEntry.Filters.Length;
                for (int i = 0; i < size; i++)
                {
                    int index = i;
                    string label = colors ? (i == 0 ? "全部颜色" : ReviewEntry.Hues[i - 1]) : ReviewEntry.Filters[i];
                    bool chosen = colors ? (Hue.HasValue ? (int)Hue.Value + 1 : 0) == i : (int)Kind == i;
                    var item = CheckItem(label, null, chosen, delegate
                    {
                        if (colors) Hue = index == 0 ? (ReviewHue?)null : (ReviewHue)(index - 1);
                        else Kind = (ReviewFilter)index;
                        button.Content = label + " ▾";
                        AutomationProperties.SetName(button, label);
                        Filter();
                    });
                    if (colors && i > 0 && !chosen) item.Icon = ReviewSwatch((ReviewHue)(i - 1));
                    menu.Items.Add(item);
                }
                menu.IsOpen = true;
            }

            private void WithCurrent(Action<ReviewMark> action)
            {
                var entry = list.SelectedItem as ReviewEntry;
                if (entry == null) return;
                page.reviewModalDepth++;
                try
                {
                    if (page.lastMarkdownText != page.source.Text) page.RenderNow(true);
                    var current = page.reviewMarks.Find(m => m.Id == entry.Mark.Id);
                    if (current != null && current.Serialize() == entry.Mark.Serialize()) action(current);
                    else page.SetStatus("标记已更新，请重新选择。", true);
                }
                finally { page.reviewModalDepth--; page.ResumeExternalCheck(); }
            }

            private void Jump()
            {
                WithCurrent(delegate(ReviewMark mark)
                {
                    if (mark.Line < 0) return;
                    if (page.contentGrid.Margin.Right == 0) page.ReviewClosePanel(true);
                    page.ReviewJumpMark(mark);
                });
            }

            private void UpdateActions()
            {
                var entry = list.SelectedItem as ReviewEntry;
                edit.IsEnabled = move.IsEnabled = remove.IsEnabled = entry != null;
                jump.IsEnabled = entry != null && entry.Mark.Line >= 0;
            }

            internal void Refresh()
            {
                entries = page.reviewMarks.ConvertAll(mark => new ReviewEntry(mark, page.ReviewSnippet(mark)));
                Filter();
            }

            internal void Filter()
            {
                if (entries == null) return;
                string query = Search.Text.Trim();
                var shown = entries.FindAll(entry => entry.Matches(Kind, Hue, query));
                list.ItemsSource = shown;
                count.Text = shown.Count + " / " + entries.Count + " 条  ·  " +
                    (page.ReviewTemporary ? "暂存于此标签" : "本机保存，原文不变");
                empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                empty.Text = page.reviewMarksProblem != null ? "标记读取失败，选择「刷新」重试。" :
                    entries.Count > 0 ? "没有匹配的标记，请调整搜索或筛选。" :
                    "选中文字后按 Ctrl+Alt+M\n添加高亮、下划线或批注。";
                if (shown.Count > 0)
                {
                    list.SelectedIndex = 0;
                    Select(page.reviewSelectedMark);
                }
                UpdateActions();
            }

            internal void Select(string id)
            {
                if (id == null) return;
                var items = list.ItemsSource as List<ReviewEntry>;
                if (items == null) return;
                var entry = items.Find(item => item.Mark.Id == id);
                if (entry == null) return;
                list.SelectedItem = entry;
                list.ScrollIntoView(entry);
            }
        }

        // Recycle rows so the number of WPF elements follows viewport height,
        // even for a document with many thousands of annotations.
        private sealed class ReviewList : ListBox
        {
            internal ReviewList()
            {
                SetResourceReference(BackgroundProperty, "Surface");
                SetResourceReference(BorderBrushProperty, "Border");
                SetResourceReference(ItemContainerStyleProperty, "SidebarItem");
                ScrollViewer.SetHorizontalScrollBarVisibility(this, ScrollBarVisibility.Disabled);
                ScrollViewer.SetCanContentScroll(this, true);
                VirtualizingPanel.SetIsVirtualizing(this, true);
                VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
                VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
                IsTextSearchEnabled = false;
                AutomationProperties.SetName(this, "当前文档标记列表");
            }

            protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
            {
                base.PrepareContainerForItemOverride(element, item);
                var entry = (ReviewEntry)item;
                var mark = entry.Mark;
                var stack = new StackPanel { Margin = new Thickness(2, 3, 2, 3) };
                var title = ReviewWindow.LabelText(entry.Heading, mark.Line < 0 ? "AlertWarning" : "Text");
                title.FontWeight = FontWeights.SemiBold;
                title.FontSize = 12;
                stack.Children.Add(title);
                if (mark.Note.Length > 0)
                {
                    var note = ReviewWindow.LabelText(LibraryDocument.Excerpt(mark.Note, 0, 150), "Text");
                    note.TextWrapping = TextWrapping.Wrap;
                    note.MaxHeight = 58;
                    note.Margin = new Thickness(0, 4, 0, 0);
                    stack.Children.Add(note);
                }
                var excerpt = ReviewWindow.LabelText(entry.Snippet, "Muted");
                excerpt.Margin = new Thickness(0, 3, 0, 0);
                stack.Children.Add(excerpt);
                var card = new Border { Child = stack, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(6, 0, 0, 0) };
                card.SetResourceReference(Border.BorderBrushProperty, mark.Bookmark ? "AlertImportant" : HueResources[(int)mark.Hue]);
                var container = (ListBoxItem)element;
                AutomationProperties.SetName(container, entry.Heading + " " + mark.Note + " " + entry.Snippet);
                container.Content = card;
            }
        }
    }
}
