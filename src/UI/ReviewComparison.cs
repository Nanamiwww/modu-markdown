using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    internal class ReviewWindow : Window
    {
        internal readonly DockPanel Layout = new DockPanel();
        internal readonly StackPanel Actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

        internal ReviewWindow(Window owner, string title, double width, double height)
        {
            if (owner != null && owner.IsVisible) Owner = owner;
            WindowStartupLocation = Owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            Width = Math.Min(width, DesktopLayout.WorkArea(Owner).Width);
            Height = Math.Min(height, DesktopLayout.WorkArea(Owner).Height);
            MinWidth = Math.Min(710, Width);
            MinHeight = Math.Min(390, Height);
            Title = title;
            ShowInTaskbar = Owner == null;
            FontFamily = ReaderTypography.Interface;
            Language = ReaderTypography.Language;
            FontSize = 13;
            UseLayoutRounding = true;
            SetResourceReference(BackgroundProperty, "Surface");
            SetResourceReference(ForegroundProperty, "Text");
            Content = Layout;
            Layout.Margin = new Thickness(18);
            Actions.Margin = new Thickness(0, 12, 0, 0);
            DockPanel.SetDock(Actions, Dock.Bottom);
            Layout.Children.Add(Actions);
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            };
        }

        internal static Button ActionButton(string title, Action action, bool primary)
        {
            Button button = new Button { Content = title, Margin = new Thickness(5, 0, 0, 0), Padding = new Thickness(12, 0, 12, 0) };
            button.SetResourceReference(StyleProperty, primary ? "PrimaryButton" : "TextButton");
            button.Click += delegate { action(); };
            return button;
        }

        internal static TextBlock LabelText(string content, string color)
        {
            TextBlock label = new TextBlock { Text = content, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            label.SetResourceReference(TextBlock.ForegroundProperty, color);
            return label;
        }

        internal void DockHeader(UIElement control)
        {
            DockPanel.SetDock(control, Dock.Top);
            Layout.Children.Add(control);
        }
    }

    // A single virtualized list aligns both versions, including wrapped lines and gaps.
    internal sealed class ReviewComparison : ReviewWindow
    {
        internal sealed class Row
        {
            internal int Left, Right, Change;
            internal ReviewKind Kind;
        }

        private readonly ReviewDiff diff;
        private readonly List<Row> rows = new List<Row>();
        private readonly ListBox table;
        private readonly TextBlock indicator;
        private int current = -1;
        internal int TargetLine = -1, TargetChange = -1;

        internal ReviewComparison(Window owner, ReviewDiff diff, string left, string right, int selected)
            : this(owner, diff, left, right, selected, true) { }

        internal ReviewComparison(Window owner, ReviewDiff diff, string left, string right, int selected, bool canJump)
            : base(owner, "并排对比  ·  墨读 Markdown", 1120, 740)
        {
            this.diff = diff;
            int before = 0, after = 0;
            for (int i = 0; i < diff.Changes.Count; i++)
            {
                ReviewChange h = diff.Changes[i];
                while (before < h.Left) rows.Add(new Row { Left = before++, Right = after++, Change = -1 });
                for (int j = 0; j < Math.Max(h.LeftCount, h.RightCount); j++)
                {
                    int a = j < h.LeftCount ? before++ : -1, b = j < h.RightCount ? after++ : -1;
                    rows.Add(new Row { Left = a, Right = b, Change = i, Kind = a < 0 ? ReviewKind.Added : b < 0 ? ReviewKind.Removed : ReviewKind.Changed });
                }
            }
            while (before < diff.Left.Length) rows.Add(new Row { Left = before++, Right = after++, Change = -1 });

            var summary = LabelText(diff.Summary, "Text");
            summary.FontSize = 16;
            summary.FontWeight = FontWeights.SemiBold;
            summary.Margin = new Thickness(0, 0, 0, 8);
            DockHeader(summary);
            indicator = LabelText("只读对比  ·  以文本行为单位，忽略换行符类型和编码差异", "Muted");
            indicator.Margin = new Thickness(0, 0, 0, 14);
            DockHeader(indicator);
            Grid title = Columns();
            title.Margin = new Thickness(0, 0, SystemParameters.VerticalScrollBarWidth, 0);
            title.SetResourceReference(Panel.BackgroundProperty, "Surface2");
            TextBlock aLabel = LabelText(left, "Text"), bLabel = LabelText(right, "Text");
            aLabel.ToolTip = left; bLabel.ToolTip = right;
            aLabel.Margin = bLabel.Margin = new Thickness(10, 9, 6, 9);
            Grid.SetColumn(bLabel, 1);
            title.Children.Add(aLabel); title.Children.Add(bLabel);
            DockHeader(title);

            table = new ComparisonList(diff);
            table.ItemsSource = rows;
            AutomationProperties.SetName(table, "左右版本、行号和变更内容");
            table.SelectionChanged += delegate
            {
                Row row = table.SelectedItem as Row;
                if (row == null || row.Change < 0) return;
                current = row.Change;
                indicator.Text = (current + 1) + " / " + diff.Changes.Count + "  ·  " + diff.Changes[current].Label +
                    "  ·  F7 下一处，Shift+F7 上一处" + (canJump ? "，双击定位到当前文档" : "  ·  两个历史版本");
            };
            table.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs e)
            {
                if (canJump && MainWindow.FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) != null) Jump();
            };
            Layout.Children.Add(table);
            var prev = ActionButton("上一处", delegate { Step(-1); }, false);
            var next = ActionButton("下一处", delegate { Step(1); }, false);
            prev.IsEnabled = next.IsEnabled = diff.Changes.Count > 0;
            Actions.Children.Add(prev); Actions.Children.Add(next);
            if (canJump) Actions.Children.Add(ActionButton("定位到正文", Jump, true));
            Actions.Children.Add(ActionButton("关闭", Close, false));
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.F7) { Step(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1); e.Handled = true; }
                if (canJump && e.Key == Key.Enter && table.IsKeyboardFocusWithin) { Jump(); e.Handled = true; }
            };
            Loaded += delegate
            {
                if (diff.Changes.Count > 0) SelectChange(Math.Max(0, Math.Min(selected, diff.Changes.Count - 1)));
                else if (rows.Count > 0) table.SelectedIndex = 0;
                table.Focus();
            };
        }

        private static Grid Columns()
        {
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            return grid;
        }

        private void SelectChange(int index)
        {
            current = index;
            table.SelectedIndex = diff.Changes[index].Row;
            table.ScrollIntoView(table.SelectedItem);
        }

        private void Step(int direction)
        {
            int count = diff.Changes.Count;
            if (count != 0) SelectChange((current + direction + count) % count);
        }

        private void Jump()
        {
            Row row = table.SelectedItem as Row;
            if (row == null) return;
            TargetChange = row.Change;
            TargetLine = row.Right >= 0 ? row.Right : diff.Changes[row.Change].Right + diff.Changes[row.Change].RightCount;
            Close();
        }

        private sealed class ComparisonList : ListBox
        {
            private readonly ReviewDiff diff;

            internal ComparisonList(ReviewDiff diff)
            {
                this.diff = diff;
                HorizontalContentAlignment = HorizontalAlignment.Stretch;
                SetResourceReference(BackgroundProperty, "Surface");
                SetResourceReference(BorderBrushProperty, "Border");
                SetResourceReference(ItemContainerStyleProperty, "SidebarItem");
                ScrollViewer.SetHorizontalScrollBarVisibility(this, ScrollBarVisibility.Disabled);
                ScrollViewer.SetVerticalScrollBarVisibility(this, ScrollBarVisibility.Visible);
                VirtualizingPanel.SetIsVirtualizing(this, true);
                VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
                VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
            }

            protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
            {
                base.PrepareContainerForItemOverride(element, item);
                Row row = (Row)item;
                Grid grid = Columns();
                var old = Cell(row.Left, row.Left < 0 ? "" : diff.Left[row.Left], row.Kind, false);
                var now = Cell(row.Right, row.Right < 0 ? "" : diff.Right[row.Right], row.Kind, true);
                Grid.SetColumn(now, 1);
                grid.Children.Add(old); grid.Children.Add(now);
                ((ListBoxItem)element).Content = grid;
            }

            private static Border Cell(int index, string value, ReviewKind kind, bool right)
            {
                string color = kind == ReviewKind.Added ? "AlertTip" : kind == ReviewKind.Removed ? "AlertCaution" :
                    kind == ReviewKind.Changed ? "AlertNote" : "Border";
                Border cell = new Border { BorderThickness = new Thickness(kind == ReviewKind.Same ? 1 : 3, 0, 0, 0), Padding = new Thickness(5, 3, 6, 3) };
                cell.SetResourceReference(Border.BorderBrushProperty, color);
                if (kind != ReviewKind.Same && index >= 0)
                {
                    Palette palette = ReaderApp.Palette ?? Palette.Create(false);
                    Color bg = palette.ColorOf(color);
                    cell.Background = new SolidColorBrush(Color.FromArgb(30, bg.R, bg.G, bg.B));
                }
                if (index < 0) return cell;
                DockPanel panel = new DockPanel();
                string sign = kind == ReviewKind.Added ? "+ " : kind == ReviewKind.Removed ? "− " : kind == ReviewKind.Changed ? "~ " : "";
                TextBlock number = LabelText(sign + (index + 1), kind == ReviewKind.Same ? "Muted" : color);
                number.FontFamily = ReaderTypography.Code;
                number.Width = 65;
                number.TextAlignment = TextAlignment.Right;
                number.VerticalAlignment = VerticalAlignment.Top;
                number.Margin = new Thickness(0, 0, 10, 0);
                DockPanel.SetDock(number, Dock.Left);
                panel.Children.Add(number);
                var content = LabelText(value.Length == 0 ? " " : value, "Text");
                content.TextWrapping = TextWrapping.Wrap;
                content.TextTrimming = TextTrimming.None;
                content.FontFamily = ReaderTypography.Code;
                content.VerticalAlignment = VerticalAlignment.Top;
                if (!right && kind == ReviewKind.Removed) content.TextDecorations = TextDecorations.Strikethrough;
                panel.Children.Add(content);
                cell.Child = panel;
                return cell;
            }
        }
    }
}
