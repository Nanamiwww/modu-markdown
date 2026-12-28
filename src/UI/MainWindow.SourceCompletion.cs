using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.UI
{
    internal sealed class SourceSuggestion
    {
        internal readonly string Label, Hint, Insert;
        internal readonly int Cursor;

        private SourceSuggestion(string label, string hint, string insert)
        {
            Label = label;
            Hint = hint;
            int mark = insert.IndexOf('¦');
            Cursor = mark < 0 ? insert.Length : mark;
            Insert = mark < 0 ? insert : insert.Remove(mark, 1);
        }

        private static readonly SourceSuggestion[] MarkdownItems = {
            new SourceSuggestion("/math", "独立公式", "$$\r\n¦\r\n$$"),
            new SourceSuggestion("/inline", "行内公式", "$¦$"),
            new SourceSuggestion("/link", "链接", "[¦](https://)"),
            new SourceSuggestion("/image", "图片", "![¦]()"),
            new SourceSuggestion("/table", "两列表格", "| ¦项目 | 数值 |\r\n| --- | ---: |\r\n|  |  |"),
            new SourceSuggestion("/code", "代码块", "\u0060\u0060\u0060¦\r\n\r\n\u0060\u0060\u0060"),
            new SourceSuggestion("/task", "待办事项", "- [ ] ¦"),
            new SourceSuggestion("/quote", "引用段落", "> ¦"),
            new SourceSuggestion("/footnote", "脚注", "[^¦1]\r\n\r\n[^1]: "),
            new SourceSuggestion("/mermaid", "流程图", "\u0060\u0060\u0060mermaid\r\nflowchart LR\r\n    A[¦开始] --> B[结束]\r\n\u0060\u0060\u0060")
        };

        private static readonly SourceSuggestion[] MathItems = {
            new SourceSuggestion(@"\frac", "分数", @"\frac{¦}{}"),
            new SourceSuggestion(@"\sqrt", "平方根", @"\sqrt{¦}"),
            new SourceSuggestion(@"\sum", "求和", @"\sum_{¦i=1}^{n}"),
            new SourceSuggestion(@"\int", "积分", @"\int_{¦a}^{b}"),
            new SourceSuggestion(@"\ce", "化学式", @"\ce{¦}"),
            new SourceSuggestion(@"\pu", "物理单位", @"\pu{¦}"),
            new SourceSuggestion(@"\qty", "数值与单位", @"\qty{¦}{}"),
            new SourceSuggestion(@"\mathrm", "正体", @"\mathrm{¦}"),
            new SourceSuggestion(@"\mathbf", "粗体", @"\mathbf{¦}"),
            new SourceSuggestion(@"\text", "公式内文字", @"\text{¦}"),
            new SourceSuggestion(@"\alpha", "α", @"\alpha"),
            new SourceSuggestion(@"\beta", "β", @"\beta"),
            new SourceSuggestion(@"\gamma", "γ", @"\gamma"),
            new SourceSuggestion(@"\lambda", "λ", @"\lambda"),
            new SourceSuggestion(@"\delta", "δ", @"\delta"),
            new SourceSuggestion(@"\Delta", "Δ", @"\Delta"),
            new SourceSuggestion(@"\theta", "θ", @"\theta"),
            new SourceSuggestion(@"\sigma", "σ", @"\sigma"),
            new SourceSuggestion(@"\tau", "τ", @"\tau"),
            new SourceSuggestion(@"\times", "×", @"\times"),
            new SourceSuggestion(@"\rightarrow", "→", @"\rightarrow"),
            new SourceSuggestion(@"\left", "可伸缩括号", @"\left(¦\right)"),
            new SourceSuggestion(@"\begin", "多行对齐", "\\begin{aligned}\r\n¦\r\n\\end{aligned}"),
            new SourceSuggestion(@"\label", "公式标签", @"\label{¦}"),
            new SourceSuggestion(@"\eqref", "引用公式", @"\eqref{¦}"),
            new SourceSuggestion(@"\tag", "公式编号", @"\tag{¦}")
        };

        // Look only at the current prefix. Never open files, enumerate folders or
        // query a network service on a keystroke, even when the input resembles a path.
        internal static List<SourceSuggestion> Find(string text, int caret, bool manual, Bibliography library, out int from)
        {
            var result = new List<SourceSuggestion>();
            from = caret;
            if (caret < 0 || caret > text.Length) return result;
            int p = caret;
            while (p > 0 && caret - p < 200 && (Char.IsLetterOrDigit(text[p - 1]) ||
                "_:.+/-".IndexOf(text[p - 1]) >= 0)) p--;
            if (p >= 2 && text[p - 2] == '[' && text[p - 1] == '@')
            {
                if (library == null || p >= 3 && text[p - 3] == '\\') return result;
                if (caret < text.Length && (Char.IsLetterOrDigit(text[caret]) || "_:.+/-".IndexOf(text[caret]) >= 0))
                    return result;
                from = p - 2;
                string key = text.Substring(p, caret - p);
                foreach (var entry in library.Entries)
                {
                    if (!entry.Key.StartsWith(key, StringComparison.OrdinalIgnoreCase)) continue;
                    result.Add(new SourceSuggestion(entry.Citation, entry.Title ?? entry.Year ?? "", entry.Citation));
                    if (result.Count == 8) break;
                }
                return result;
            }

            p = caret;
            while (p > 0 && caret - p < 32 && ((text[p - 1] >= 'a' && text[p - 1] <= 'z') ||
                (text[p - 1] >= 'A' && text[p - 1] <= 'Z'))) p--;
            bool latex = p > 0 && text[p - 1] == '\\' && (p < 2 || "\\:".IndexOf(text[p - 2]) < 0);
            bool slash = p > 0 && text[p - 1] == '/' && (p < 2 || Char.IsWhiteSpace(text[p - 2]));
            if (latex && !manual)
            {
                // A TeX-like final component of a drive, UNC or relative path must
                // never consume Enter. Explicit completion remains available.
                for(int i=p-2; i>=0 && i>=p-260; i--)
                {
                    if (Char.IsWhiteSpace(text[i]) || "$({[=+,".IndexOf(text[i])>=0) break;
                    if (text[i]=='\\' || text[i]=='/' || text[i]==':') return result;
                }
            }
            if (!latex && !slash && !manual) return result;
            if (latex || slash) from = p - 1;
            if (from < caret && caret < text.Length && Char.IsLetterOrDigit(text[caret])) return result;
            if (latex && !manual && p == caret) return result;
            string prefix = text.Substring(from, caret - from);
            foreach (var item in latex ? MathItems : MarkdownItems)
            {
                if (!item.Label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                bool hasArguments = latex && caret < text.Length && (text[caret] == '{' || text[caret] == '[');
                result.Add(hasArguments ? new SourceSuggestion(item.Label, item.Hint, item.Label) : item);
                if (result.Count == 8) break;
            }
            return result;
        }
    }

    public sealed partial class MainWindow
    {
        private List<SourceSuggestion> suggestions;
        private int suggestionStart, suggestionCaret, suggestionIndex;
        private Canvas suggestionLayer;
        private StackPanel suggestionRows;
        private string suggestionText;
        private Bibliography suggestionLibrary;

        private void ShowSourceSuggestions(bool manual)
        {
            DismissSourceSuggestions();
            if (source.IsReadOnly || source.SelectionLength > 0 || sourcePanel.Visibility != Visibility.Visible) return;
            int caret = source.CaretIndex, start;
            string text = source.Text;
            var items = SourceSuggestion.Find(text, caret, manual, CurrentBibliography, out start);
            if (items.Count == 0)
            {
                if (manual) SetStatus("没有匹配的补全建议。引用键需先在“科研”中载入文献库。", true);
                return;
            }
            if (sourcePanel.ActualWidth < 140 || sourcePanel.ActualHeight < 94) return;
            Rect rect;
            try { rect = source.GetRectFromCharacterIndex(caret); }
            catch (InvalidOperationException) { return; }
            if (rect.IsEmpty || rect.Bottom < 0 || rect.Top > sourcePanel.ActualHeight) return;
            suggestions = items;
            suggestionText = text;
            suggestionLibrary = CurrentBibliography;
            suggestionStart = start;
            suggestionCaret = caret;
            suggestionIndex = 0;
            suggestionLayer = new Canvas { ClipToBounds = true };
            Panel.SetZIndex(suggestionLayer, 8);
            suggestionRows = new StackPanel();
            double width = Math.Min(330, sourcePanel.ActualWidth - 14);
            double room = Math.Max(rect.Top, sourcePanel.ActualHeight - rect.Bottom) - 12;
            int capacity = Math.Min(6, (int)(Math.Min(room, sourcePanel.ActualHeight * .43) - 32) / 28);
            int visible = Math.Max(1, Math.Min(suggestions.Count, capacity));
            var list = new ScrollViewer { Focusable = false, Height = visible * 28, Content = suggestionRows,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            for (int i = 0; i < suggestions.Count; i++)
            {
                int chosen = i;
                var item = suggestions[i];
                var row = new DockPanel();
                var label = new TextBlock { Text = item.Label, FontFamily = source.FontFamily,
                    Width = Math.Min(130, width * .42), VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis };
                var hint = new TextBlock { Text = item.Hint, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center };
                hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                row.Children.Add(label);
                row.Children.Add(hint);
                var button = new Button { Content = row, Height = 28, Focusable = false, IsTabStop = false,
                    Padding = new Thickness(8, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
                button.SetResourceReference(StyleProperty, "GhostButton");
                AutomationProperties.SetName(button, item.Label + "  " + item.Hint);
                button.Click += delegate { AcceptSourceSuggestion(chosen); };
                suggestionRows.Children.Add(button);
            }
            var body = new StackPanel();
            body.Children.Add(list);
            var footer = new TextBlock { Text = width < 240 ? "Tab 确认   Esc 关闭" : "↑ ↓ 选择     Tab 或 Enter 插入     Esc 关闭",
                FontSize = 11.5, Margin = new Thickness(8, 4, 4, 2), TextTrimming = TextTrimming.CharacterEllipsis };
            footer.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            body.Children.Add(footer);
            var panel = new Border { Width = width, Padding = new Thickness(4), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Child = body };
            panel.SetResourceReference(Border.BackgroundProperty, "MenuBg");
            panel.SetResourceReference(Border.BorderBrushProperty, "MenuBorder");
            AutomationProperties.SetAutomationId(panel, "SourceCompletion");
            suggestionLayer.Children.Add(panel);
            panel.Measure(new Size(width, Double.PositiveInfinity));
            double left = rect.Left + source.Margin.Left;
            double height = panel.DesiredSize.Height;
            double top = rect.Bottom + height + 6 <= sourcePanel.ActualHeight ? rect.Bottom + 3 : rect.Top - height - 3;
            Canvas.SetLeft(panel, Math.Max(4, Math.Min(left, sourcePanel.ActualWidth - width - 6)));
            Canvas.SetTop(panel, Math.Max(1, Math.Min(top, sourcePanel.ActualHeight - height)));
            sourcePanel.Children.Add(suggestionLayer);
            SelectSourceSuggestion(0);
        }

        private void SelectSourceSuggestion(int step)
        {
            suggestionIndex = (suggestionIndex + step + suggestions.Count) % suggestions.Count;
            for (int i = 0; i < suggestions.Count; i++)
            {
                var row = (Button)suggestionRows.Children[i];
                if (i == suggestionIndex)
                {
                    row.SetResourceReference(Control.BackgroundProperty, "AccentSoft");
                    row.SetResourceReference(Control.ForegroundProperty, "Accent");
                    if (step != 0) row.BringIntoView();
                }
                else
                {
                    row.Background = Brushes.Transparent;
                    row.SetResourceReference(Control.ForegroundProperty, "Text");
                }
            }
        }

        private bool AcceptSourceSuggestion(int index)
        {
            if (suggestions == null || index < 0 || index >= suggestions.Count || source.IsReadOnly ||
                source.SelectionLength != 0 || suggestionCaret != source.CaretIndex ||
                source.Text != suggestionText || suggestionLibrary != CurrentBibliography)
            {
                DismissSourceSuggestions();
                return false;
            }
            var item = suggestions[index];
            int at = suggestionStart, count = suggestionCaret - at;
            // The matching ] can already be present from bracket pairing. Replace the
            // original token as one undoable edit, without duplicating a closing mark.
            if (item.Insert.StartsWith("[@", StringComparison.Ordinal) && suggestionCaret < suggestionText.Length &&
                suggestionText[suggestionCaret] == ']') count++;
            DismissSourceSuggestions();
            ChangeRange(at, count, item.Insert, false);
            source.Select(at + item.Cursor, 0);
            source.Focus();
            return true;
        }

        private void DismissSourceSuggestions()
        {
            if (suggestionLayer != null) sourcePanel.Children.Remove(suggestionLayer);
            suggestions = null;
            suggestionLayer = null;
            suggestionRows = null;
            suggestionText = null;
            suggestionLibrary = null;
        }
    }
}
