using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;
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
        private List<Match> sourceMatches = new List<Match>();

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

        private volatile int searchRevision;
        private bool searching;
        private string matchedText;

        private void CancelPendingSearch()
        {
            searchRevision++;
            queuedFindSteps = 0;
            searching = false;
            matchedText = null;
        }

        // The worker never reads an editor or publishes partial matches. A revision also
        // invalidates callbacks already queued on the dispatcher when a tab is closed.
        private void StartSourceSearch(string query, bool jump, int previous)
        {
            string input = source.Text;
            bool useRegex = regexMode.IsChecked == true;
            bool word = wholeWord.IsChecked == true;
            var options = RegexOptions.CultureInvariant | RegexOptions.Multiline;
            if (findCaseButton.IsChecked != true) options |= RegexOptions.IgnoreCase;
            int ticket = searchRevision;
            var dispatcher = Dispatcher;
            bool background = useRegex || input.Length > LongFindThreshold;
            findIndex = -1;
            searching = true;
            findCount.Text = "查找中…";
            Action work = delegate
            {
                var found = new List<Match>();
                var offsets = new List<int>();
                string error = null;
                try
                {
                    Stopwatch clock = Stopwatch.StartNew();
                    if (query.Length > 4096) throw new ArgumentException("查找内容过长，请缩小范围");
                    string pattern = useRegex ? query : Regex.Escape(query);
                    if (word) pattern = @"(?<!\w)(?:" + pattern + @")(?!\w)";
                    var regex = new Regex(pattern, options, TimeSpan.FromMilliseconds(150));
                    for (Match m = regex.Match(input); ; m = m.NextMatch())
                    {
                        if (ticket != searchRevision) return;
                        if (clock.ElapsedMilliseconds > 500) throw new TimeoutException();
                        if (!m.Success) break;
                        if (m.Length == 0) throw new ArgumentException("请使用能匹配实际文字的表达式");
                        if (found.Count >= 100000) throw new ArgumentException("匹配过多，请缩小查找范围");
                        found.Add(m);
                        offsets.Add(m.Index);
                    }
                }
                catch (TimeoutException) { error = "查找超时，请简化表达式或缩小范围"; }
                catch (ArgumentException e) { error = e.Message; }
                catch (Exception) { error = "查找失败，请检查表达式"; }
                Action publish = delegate
                {
                    if (ticket != searchRevision || windowClosed) return;
                    searching = false;
                    if (!IsReplacing || source.Text != input || findBox.Text != query) return;
                    if (error != null)
                    {
                        SetStatus(error, true);
                        findCount.Text = "请检查";
                        return;
                    }
                    matchedText = input;
                    sourceMatches = found;
                    findMatches = offsets;
                    FinishFind(jump, previous);
                };
                if (!background) publish();
                else if (!dispatcher.HasShutdownStarted && ticket == searchRevision)
                {
                    try { dispatcher.BeginInvoke(DispatcherPriority.Background, publish); }
                    catch (InvalidOperationException) { }
                }
            };
            if (background) ThreadPool.QueueUserWorkItem(delegate { work(); });
            else work();
        }

        private void ReplaceSource(bool all)
        {
            if (!IsReplacing || String.IsNullOrEmpty(findBox.Text)) return;
            if (searching) { SetStatus("查找尚未完成，请稍后再替换", true); return; }
            if (findDirty || matchedText != source.Text)
            {
                RecomputeFind(true);
                SetStatus("已重新查找，请核对后再替换", true);
                return;
            }
            if (findIndex < 0 || findIndex >= sourceMatches.Count) return;
            if (!all && (source.SelectionStart != sourceMatches[findIndex].Index ||
                         source.SelectionLength != sourceMatches[findIndex].Length))
            {
                SelectFindMatch();
                SetStatus("已定位目标，请核对后再替换", true);
                return;
            }
            int first = all ? 0 : findIndex, last = all ? sourceMatches.Count - 1 : first;
            int from = sourceMatches[first].Index, previous = from;
            string input = source.Text;
            string value = replacement.Text;
            bool useRegex = regexMode.IsChecked == true;
            var output = new StringBuilder();
            try
            {
                for (int i = first; i <= last; i++)
                {
                    Match m = sourceMatches[i];
                    string expansion = useRegex ? m.Result(value) : value;
                    if ((long)output.Length + m.Index - previous + expansion.Length > 16000000)
                    { SetStatus("替换结果过大，请分段操作", true); return; }
                    output.Append(input, previous, m.Index - previous);
                    output.Append(expansion);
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

        // Only invoked after the current line was identified as a possible list.
        // Read just the fence delimiters, including in text with mixed line endings.
        private static bool InsideFence(string text, int before)
        {
            int width = 0;
            char marker = ' ';
            for (int i = 0; i < before; )
            {
                int end = i;
                while (end < before && text[end] != '\r' && text[end] != '\n') end++;
                int p = i;
                while (p < end && (text[p] == ' ' || text[p] == '\t' || text[p] == '>')) p++;
                if (end - p >= 3 && (text[p] == '`' || text[p] == '~'))
                {
                    int j = p + 1;
                    while (j < end && text[p] == text[j]) j++;
                    if (width == 0 && j - p >= 3 && (text[p] != '`' || text.IndexOf('`',j,end-j) < 0))
                    { marker = text[p]; width = j-p; }
                    else if (width > 0 && text[p] == marker && j - p >= width)
                    {
                        while (j < end && Char.IsWhiteSpace(text[j])) j++;
                        if (j == end) width = 0;
                    }
                }
                i = end + 1;
                if (i < before && text[end] == '\r' && text[i] == '\n') i++;
            }
            return width > 0;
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
            if (!m.Success || InsideFence(value, start)) return false;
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
