using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    // The flattened tree uses the same virtualized list as search and backlinks.
    internal sealed class LibraryRow
    {
        internal LibraryDocument Document;
        internal LibraryFolder Folder;
        internal string Recent, Label, Detail, Context, Query;
        internal int Depth, Line = -1;
        internal bool Expanded, Starred;
        public override string ToString() { return Label + " " + Detail + " " + Context; }
    }

    internal sealed class LibraryRowView : Grid
    {
        private readonly ContentControl icon = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock title = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock detail = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock excerpt = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 54, LineHeight = 18 };
        internal const string Star = "M8,1.4 L10,5.6 14.6,6.2 11.2,9.5 12.1,14 8,11.9 3.9,14 4.8,9.5 1.4,6.2 6,5.6 Z";

        public LibraryRowView()
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(19) });
            ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 3; ++i) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Children.Add(icon);
            SetColumn(title, 1);
            Children.Add(title);
            detail.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            SetRow(detail, 1);
            SetColumn(detail, 1);
            Children.Add(detail);
            excerpt.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            SetRow(excerpt, 2);
            SetColumnSpan(excerpt, 2);
            excerpt.Margin = new Thickness(0, 3, 0, 0);
            Children.Add(excerpt);
            DataContextChanged += delegate { UpdateRow(DataContext as LibraryRow); };
        }

        private void UpdateRow(LibraryRow row)
        {
            if (row == null) return;
            Margin = new Thickness(Math.Min(44, row.Depth * 12), 0, 0, 0);
            string glyph = row.Folder != null ? (row.Expanded ? Icons.ChevronDown : Icons.ChevronRight) :
                row.Recent != null ? Icons.Folder : row.Starred ? Star : Icons.Document;
            icon.Content = Icons.Create(glyph, 13);
            icon.SetResourceReference(Control.ForegroundProperty, row.Starred ? "Accent" : "Muted");
            title.FontWeight = row.Folder != null ? FontWeights.SemiBold : FontWeights.Normal;
            WriteMatch(title, row.Label, row.Query);
            detail.Text = row.Detail;
            detail.Visibility = String.IsNullOrEmpty(row.Detail) ? Visibility.Collapsed : Visibility.Visible;
            excerpt.Visibility = String.IsNullOrEmpty(row.Context) ? Visibility.Collapsed : Visibility.Visible;
            WriteMatch(excerpt, row.Context, row.Query);
            ToolTip = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 330,
                Text = row.Folder != null ? row.Folder.FullPath : row.Recent ??
                    row.Document.Describe(null) + (String.IsNullOrEmpty(row.Context) ? "" : "\n\n" + row.Context) };
            ToolTipService.SetShowDuration(this, 15000);
        }

        private static void WriteMatch(TextBlock target, string value, string query)
        {
            target.Inlines.Clear();
            value = value ?? "";
            int match = String.IsNullOrEmpty(query) ? -1 : value.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (match < 0) { target.Text = value; return; }
            if (match > 0) target.Inlines.Add(new Run(value.Substring(0, match)));
            var selected = new Run(value.Substring(match, query.Length)) { FontWeight = FontWeights.SemiBold };
            selected.SetResourceReference(TextElement.ForegroundProperty, "Accent");
            selected.SetResourceReference(TextElement.BackgroundProperty, "AccentSoft");
            target.Inlines.Add(selected);
            if (match + query.Length < value.Length) target.Inlines.Add(new Run(value.Substring(match + query.Length)));
        }
    }
}
