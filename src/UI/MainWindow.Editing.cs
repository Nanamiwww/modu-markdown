using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private StackPanel replaceRow;
        private TextBox replacement;
        private CheckBox regexMode, wholeWord;
        private readonly List<Match> sourceMatches = new List<Match>();

        private void BuildReplaceRow(StackPanel host)
        {
            replaceRow = new StackPanel { Visibility = Visibility.Collapsed };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,5,0,0) };
            replacement = new TextBox { Width = 208, ToolTip = "替换为，留空即删除" };
            replacement.SetResourceReference(StyleProperty, "InputBox");
            AutomationProperties.SetName(replacement, "替换为");
            replacement.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { ReplaceSource(false); e.Handled = true; }
            };
            row.Children.Add(replacement);
            foreach (bool all in new bool[]{false,true})
            {
                bool every = all;
                var b = new Button { Content = all ? "全部替换" : "替换", Margin = new Thickness(4,0,0,0), Padding = new Thickness(7,0,7,0) };
                b.SetResourceReference(StyleProperty, "GhostButton");
                b.Click += delegate { ReplaceSource(every); };
                row.Children.Add(b);
            }
            replaceRow.Children.Add(row);
            var options = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(7,7,0,3) };
            regexMode = new CheckBox { Content = "正则表达式", ToolTip = "替换中可用 $1、$2 等捕获组" };
            wholeWord = new CheckBox { Content = "全词匹配" };
            foreach (var flag in new CheckBox[] { wholeWord, regexMode })
            {
                flag.Margin = new Thickness(0,0,16,0);
                flag.SetResourceReference(Control.ForegroundProperty, "Text");
                flag.Click += delegate { RecomputeFind(true); };
                options.Children.Add(flag);
            }
            replaceRow.Children.Add(options);
            host.Children.Add(replaceRow);
        }

        private void OpenReplace()
        {
            if (startPage.Visibility == Visibility.Visible) return;
            if (viewMode == Core.ViewMode.Preview) SetViewMode(Core.ViewMode.Split);
            source.Focus();
            OpenFindBar();
            findInPreview = false;
            replaceRow.Visibility = Visibility.Visible;
            UpdateFindScope();
            RecomputeFind(true);
            findBox.Focus();
            findBox.SelectAll();
        }

        private bool IsReplacing { get { return !findInPreview && replaceRow != null && replaceRow.Visibility == Visibility.Visible; } }

        private bool CollectSourceMatches(string query)
        {
            try
            {
                string pattern = regexMode.IsChecked == true ? query : Regex.Escape(query);
                if (wholeWord.IsChecked == true) pattern = @"(?<!\w)(?:" + pattern + @")(?!\w)";
                var options = RegexOptions.CultureInvariant | RegexOptions.Multiline;
                if (findCaseButton.IsChecked != true) options |= RegexOptions.IgnoreCase;
                var regex = new Regex(pattern, options, TimeSpan.FromMilliseconds(200));
                foreach (Match m in regex.Matches(source.Text))
                {
                    if (m.Length == 0) throw new ArgumentException("请使用能匹配实际文字的表达式");
                    if (sourceMatches.Count >= 100000) throw new ArgumentException("匹配过多，请缩小查找范围");
                    sourceMatches.Add(m);
                    findMatches.Add(m.Index);
                }
                return true;
            }
            catch (ArgumentException e) { SetStatus(e.Message, true); }
            catch (RegexMatchTimeoutException) { SetStatus("正则匹配已超时，请简化表达式", true); }
            findCount.Text = "请检查";
            findIndex = -1;
            findMatches.Clear();
            sourceMatches.Clear();
            return false;
        }

        private void ReplaceSource(bool all)
        {
            if (!IsReplacing || String.IsNullOrEmpty(findBox.Text)) return;
            if (findDirty) RecomputeFind(true);
            if (findIndex < 0 || findIndex >= sourceMatches.Count) return;
            int first = all ? 0 : findIndex, last = all ? sourceMatches.Count - 1 : first;
            int from = sourceMatches[first].Index, previous = from;
            string input = source.Text;
            var output = new StringBuilder();
            try
            {
                for (int i = first; i <= last; i++)
                {
                    Match m = sourceMatches[i];
                    output.Append(input, previous, m.Index - previous);
                    output.Append(regexMode.IsChecked == true ? m.Result(replacement.Text) : replacement.Text);
                    if (output.Length > 16000000) { SetStatus("替换结果过大，请分段操作", true); return; }
                    previous = m.Index + m.Length;
                }
            }
            catch (ArgumentException) { SetStatus("请检查替换中的捕获组", true); return; }
            ChangeRange(from, previous - from, output.ToString(), false);
            RecomputeFind(true);
            SetStatus("已替换 " + (last - first + 1) + " 处，可按 Ctrl+Z 撤销", true);
        }

        private void ChangeRange(int at, int length, string value, bool select)
        {
            source.BeginChange();
            try
            {
                source.Select(at, length);
                source.SelectedText = value;
                source.Select(select ? at : at + value.Length, select ? value.Length : 0);
            }
            finally { source.EndChange(); }
        }

        private void WrapSelection(string prefix, string suffix)
        {
            int start = source.SelectionStart, n = source.SelectionLength;
            ChangeRange(start, n, prefix + source.SelectedText + suffix, false);
            source.Select(start + prefix.Length, n);
        }

        private bool IndentSelection(bool backwards)
        {
            string text = source.Text;
            int start = source.SelectionStart, end = start + source.SelectionLength;
            if (!backwards && (end == start || source.SelectedText.IndexOf('\n') < 0)) return false;
            int first = LogicalLineStart(LogicalLineOf(start));
            int stop = text.IndexOf('\n', Math.Max(start, end - 1));
            if (stop < 0) stop = text.Length;
            else if (stop > 0 && text[stop-1] == '\r') stop--;
            string lines = text.Substring(first, stop - first);
            string next = backwards ? Regex.Replace(lines, @"(?m)^(?:\t| {1,4})", "") : Regex.Replace(lines, @"(?m)^", "    ");
            if (next != lines) ChangeRange(first, lines.Length, next, true);
            return true;
        }

        private bool ContinueList()
        {
            if (source.SelectionLength != 0) return false;
            int pos = source.CaretIndex;
            string value = source.Text;
            if (pos < value.Length && value[pos] != '\r' && value[pos] != '\n') return false;
            int start = LogicalLineStart(LogicalLineOf(pos));
            string line = value.Substring(start, pos - start);
            Match m = Regex.Match(line, @"^([ \t]*)(?:(\d{1,8})([.)])|([-+*>]))([ \t]+)(\[[xX ]\][ \t]+)?(.*)$");
            if (!m.Success) return false;
            if (String.IsNullOrWhiteSpace(m.Groups[7].Value))
            {
                ChangeRange(start, pos - start, m.Groups[1].Value, false);
                return true;
            }
            string bullet = m.Groups[2].Success ? (Int32.Parse(m.Groups[2].Value) + 1).ToString() + m.Groups[3].Value : m.Groups[4].Value;
            ChangeRange(pos, 0, "\r\n" + m.Groups[1].Value + bullet + m.Groups[5].Value + (m.Groups[6].Success ? "[ ] " : ""), false);
            return true;
        }
    }
}
