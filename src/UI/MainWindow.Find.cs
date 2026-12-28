using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private sealed class FindMatch
        {
            public int Ordinal;
            public FormulaInfo Formula;
            public TextPointer Start;
            public TextPointer End;
            public TextBox Box;
            public int Index;
            public int Length;
        }

        private sealed class FindSegment
        {
            public FormulaInfo Formula;
            public Run Run;
            public TextBox Box;
            public int Start;
            public int Length;
        }

        private sealed class FindTableRow
        {
            public int Start;
            public TableCell FirstCell;
            public readonly List<int> CellEnds = new List<int>();
            public int End { get { return CellEnds[CellEnds.Count - 1]; } }
        }

        private Border findBar;
        private TextBox findBox;
        private TextBlock findPlaceholder;
        private TextBlock findCount;
        private ToggleButton findCaseButton;
        private Button findScopeButton;
        private bool findInPreview = true;
        private bool findDirty = true;
        // Publish finished offsets in one swap. No copying millions of hits on the dispatcher.
        private List<int> findMatches = new List<int>();
        private List<FindSegment> previewSegments = new List<FindSegment>();
        private List<FindTableRow> previewRows = new List<FindTableRow>();
        private FlowDocument indexedPreview;
        private FindTextSnapshot previewIndex;
        private int findLength;
        private int findIndex = -1;
        private int queuedFindSteps;
        private bool awaitingFirstStep;
        private const int LongFindThreshold = 64000;
        private DispatcherTimer findTimer;
        private bool lastFocusWasPreview;
        private FindOverlay findOverlay;
        private TextBox selectedFindBox;

        private Border BuildFindBar()
        {
            findOverlay = new FindOverlay(this);
            previewPanel.Children.Add(findOverlay);
            preview.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(delegate
            {
                if (locatedFormula != null || (findBar != null && findBar.Visibility == Visibility.Visible)) findOverlay.InvalidateVisual();
            }));

            Border bar = new Border();
            bar.Visibility = Visibility.Collapsed;
            bar.HorizontalAlignment = HorizontalAlignment.Right;
            bar.VerticalAlignment = VerticalAlignment.Top;
            bar.Margin = new Thickness(0, 10, 22, 0);
            bar.Padding = new Thickness(6);
            bar.CornerRadius = new CornerRadius(9);
            bar.BorderThickness = new Thickness(1);
            bar.SetResourceReference(Border.BackgroundProperty, "MenuBg");
            bar.SetResourceReference(Border.BorderBrushProperty, "MenuBorder");
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.BlurRadius = 16; shadow.ShadowDepth = 3; shadow.Direction = 270; shadow.Opacity = 0.18;
            bar.Effect = shadow;

            StackPanel row = new StackPanel();
            row.Orientation = Orientation.Horizontal;

            Grid inputHost = new Grid();
            findBox = new TextBox();
            findBox.SetResourceReference(StyleProperty, "InputBox");
            findBox.Width = 230;
            AutomationProperties.SetName(findBox, "查找内容");
            AutomationProperties.SetAutomationId(findBox, "FindTextBox");
            findBox.TextChanged += delegate
            {
                findPlaceholder.Visibility = findBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (findBox.Text.Length > 0 && (source.Text.Length > LongFindThreshold || (IsReplacing && regexMode.IsChecked == true)))
                    ClearFindResults();
                else RecomputeFind(true);
            };
            findBox.PreviewKeyDown += FindBoxKeyDown;
            inputHost.Children.Add(findBox);
            findPlaceholder = new TextBlock();
            findPlaceholder.Text = "查找";
            findPlaceholder.IsHitTestVisible = false;
            findPlaceholder.Margin = new Thickness(10, 0, 0, 0);
            findPlaceholder.VerticalAlignment = VerticalAlignment.Center;
            findPlaceholder.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            inputHost.Children.Add(findPlaceholder);
            row.Children.Add(inputHost);

            findCount = new TextBlock();
            findCount.MinWidth = 64;
            findCount.TextAlignment = TextAlignment.Center;
            findCount.VerticalAlignment = VerticalAlignment.Center;
            findCount.FontSize = 12;
            findCount.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            AutomationProperties.SetLiveSetting(findCount, AutomationLiveSetting.Polite);
            row.Children.Add(findCount);

            Button previous = MakeIconButton(Icons.ChevronUp, "上一个（Shift+Enter / Shift+F3）", "FindPrevious", delegate { StepFind(-1); });
            previous.Width = 28; previous.Height = 28;
            row.Children.Add(previous);
            Button next = MakeIconButton(Icons.ChevronDown, "下一个（Enter / F3）", "FindNext", delegate { StepFind(1); });
            next.Width = 28; next.Height = 28;
            row.Children.Add(next);

            findCaseButton = new ToggleButton();
            findCaseButton.SetResourceReference(StyleProperty, "ToggleIconButton");
            findCaseButton.Width = 28; findCaseButton.Height = 28;
            findCaseButton.Content = Icons.Create(Icons.Case, 16);
            findCaseButton.ToolTip = "区分大小写";
            AutomationProperties.SetName(findCaseButton, "区分大小写");
            findCaseButton.Click += delegate { RecomputeFind(true); };
            row.Children.Add(findCaseButton);

            findScopeButton = new Button();
            findScopeButton.SetResourceReference(StyleProperty, "GhostButton");
            findScopeButton.Height = 28;
            findScopeButton.FontSize = 12;
            findScopeButton.Padding = new Thickness(8, 0, 8, 0);
            findScopeButton.ToolTip = "切换在预览或源码中查找";
            findScopeButton.Click += delegate
            {
                findInPreview = !findInPreview;
                if (findInPreview) replaceRow.Visibility = Visibility.Collapsed;
                UpdateFindScope();
                RecomputeFind(true);
            };
            row.Children.Add(findScopeButton);

            Button close = MakeIconButton(Icons.Close, "关闭（Esc）", "FindClose", delegate { CloseFindBar(); });
            close.Width = 28; close.Height = 28;
            row.Children.Add(close);

            var host = new StackPanel();
            host.Children.Add(row);
            BuildReplaceRow(host);
            bar.Child = host;
            return bar;
        }

        private void OpenFindBar()
        {
            replaceRow.Visibility = Visibility.Collapsed;
            if (startPage.Visibility == Visibility.Visible) return;
            if (viewMode == ViewMode.Source) findInPreview = false;
            else if (viewMode == ViewMode.Preview) findInPreview = true;
            else findInPreview = lastFocusWasPreview || !source.IsKeyboardFocusWithin;
            UpdateFindScope();
            string selected = null;
            if (!findInPreview && source.SelectionLength > 0 && source.SelectionLength < 200) selected = source.SelectedText;
            else if (findInPreview && preview.Selection != null && !preview.Selection.IsEmpty)
            {
                string text = preview.Selection.Text;
                if (text.Length < 200 && text.IndexOf('\n') < 0) selected = text.Trim();
            }
            findBar.Visibility = Visibility.Visible;
            if (!String.IsNullOrEmpty(selected) && selected.IndexOf('\n') < 0 && selected != findBox.Text) findBox.Text = selected;
            else RecomputeFind(true);
            findBox.Focus();
            findBox.SelectAll();
        }

        private void CloseFindBar()
        {
            findBar.Visibility = Visibility.Collapsed;
            pendingFindIndex = null;
            replaceRow.Visibility = Visibility.Collapsed;
            ClearFindResults();
            if (viewMode == ViewMode.Split && lastFocusWasPreview) preview.Focus(); else FocusPrimaryPane();
        }

        private void RefreshFindForView()
        {
            if (findBar.Visibility != Visibility.Visible) return;
            if (viewMode != ViewMode.Split) findInPreview = viewMode == ViewMode.Preview;
            UpdateFindScope();
            RecomputeFind(true);
        }

        private void UpdateFindScope()
        {
            bool both = viewMode == ViewMode.Split;
            findScopeButton.Visibility = both ? Visibility.Visible : Visibility.Collapsed;
            findScopeButton.Content = findInPreview ? "在预览中" : "在源码中";
        }

        private void FindBoxKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.ImeProcessed) return;
            Key key = RealKey(e);
            if (key == Key.Enter)
            {
                StepFind((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1);
                e.Handled = true;
            }
            else if (key == Key.Escape)
            {
                CloseFindBar();
                e.Handled = true;
            }
        }

        private void InvalidateFindResults()
        {
            // The same word may move after an edit. Never display the previous offsets or allow
            // a pending replacement to use them while the preview catches up.
            ClearFindResults(true);
        }

        private void ScheduleFind()
        {
            if (findTimer == null)
            {
                findTimer = new DispatcherTimer(DispatcherPriority.Background);
                findTimer.Interval = TimeSpan.FromMilliseconds(160);
                findTimer.Tick += delegate { findTimer.Stop(); if (findBar.Visibility == Visibility.Visible) RecomputeFind(false); };
            }
            findTimer.Stop();
            findTimer.Start();
        }

        private void ClearFindResults(bool keepIndex = false, bool reschedule = true)
        {
            CancelPendingSearch();
            if (findTimer != null) findTimer.Stop();
            findMatches = new List<int>();
            sourceMatches = new List<Match>();
            if (!keepIndex) findIndex = -1;
            findDirty = true;
            ClearCodeSelection();
            if (findOverlay != null) findOverlay.InvalidateVisual();
            bool pending = reschedule && findBar.Visibility == Visibility.Visible && findBox.Text.Length != 0 && !windowClosed;
            findCount.Text = pending ? "查找中…" : "";
            if (pending && (!findInPreview || !previewStale)) ScheduleFind();
        }

        private void ClearCodeSelection()
        {
            if (selectedFindBox != null) selectedFindBox.Select(0, 0);
            selectedFindBox = null;
        }

        private void PreviewChangedForFind()
        {
            ClearFormulaTarget();
            indexedPreview = null;
            pendingFindIndex = null;
            previewIndex = null;
            previewSegments = new List<FindSegment>();
            previewRows = new List<FindTableRow>();
            if (findInPreview && findBar.Visibility == Visibility.Visible)
            {
                // ResetDocument clears the selection separately when opening another file.
                // A redraw of this document (e.g. a theme change) keeps the active match.
                ClearFindResults(true);
            }
        }

        private StringComparison FindComparison
        {
            get { return findCaseButton.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase; }
        }

        private void RecomputeFind(bool jumpToFirst)
        {
            int previousIndex = findIndex;
            ClearFindResults(false, false);
            awaitingFirstStep = jumpToFirst || previousIndex < 0;
            findDirty = false;
            string query = findBox.Text;
            findLength = query.Length;
            if (query.Length == 0 || windowClosed || findBar.Visibility != Visibility.Visible) return;
            if (findInPreview && previewStale)
            {
                findDirty = true;
                findCount.Text = previewFailure == null ? "查找中…" : "预览不可用";
                return;
            }
            if (IsReplacing) { StartSourceSearch(query, jumpToFirst, previousIndex); return; }
            StartLiteralFind(query, jumpToFirst, previousIndex);
        }

        private void FinishFind(bool jumpToFirst, int previousIndex)
        {

            if (findMatches.Count == 0)
            {
                findIndex = -1;
                findCount.Text = "无结果";
                return;
            }
            bool select = jumpToFirst || previousIndex < 0 || previousIndex >= findMatches.Count;
            findIndex = select ? FirstMatchNearCurrentPosition() : previousIndex;
            if (queuedFindSteps != 0)
            {
                findIndex = AdvanceFind(queuedFindSteps);
                queuedFindSteps = 0;
                select = true;
            }
            if (select) SelectFindMatch();
            else if (findInPreview)
            {
                FindMatch match = ResolvePreviewMatch(findIndex);
                if (match != null && match.Box != null)
                {
                    selectedFindBox = match.Box;
                    match.Box.Select(match.Index, match.Length);
                }
            }
            UpdateFindCount();
        }

        private void UpdateFindCount()
        {
            findCount.Text = findMatches.Count == 0 ? "无结果" : (findIndex + 1).ToString(CultureInfo.InvariantCulture) + " / " + findMatches.Count.ToString(CultureInfo.InvariantCulture);
        }

        private int FirstMatchNearCurrentPosition()
        {
            if (!findInPreview)
            {
                int caret = source.SelectionStart;
                int found = findMatches.BinarySearch(caret);
                int next = found >= 0 ? found : ~found;
                return next < findMatches.Count ? next : 0;
            }
            int first = FirstVisibleMatch();
            return first < findMatches.Count ? first : 0;
        }

        private void StepFind(int direction)
        {
            if (findBar.Visibility != Visibility.Visible) { OpenFindBar(); return; }
            if (searching)
            {
                // A first F3 while an automatic search is already running should land on
                // the first result, just as it does if pressed before the timer fires.
                if (awaitingFirstStep) awaitingFirstStep = false;
                else queuedFindSteps += direction;
                return;
            }
            if (findDirty)
            {
                bool hadCurrentMatch = findIndex >= 0;
                RecomputeFind(false);
                if (!hadCurrentMatch) { awaitingFirstStep = false; return; }
                if (searching) { queuedFindSteps += direction; return; }
            }
            if (findMatches.Count == 0) return;
            findIndex = AdvanceFind(direction);
            SelectFindMatch();
            UpdateFindCount();
        }

        private int AdvanceFind(int direction)
        {
            long count = findMatches.Count;
            return (int)(((findIndex + (long)direction) % count + count) % count);
        }


        private int SegmentEnd(int index)
        {
            return previewSegments[index].Start + previewSegments[index].Length;
        }

        private int SegmentAt(int offset)
        {
            int left = 0, right = previewSegments.Count;
            while (left < right)
            {
                int middle = left + (right - left) / 2;
                if (SegmentEnd(middle) <= offset) left = middle + 1;
                else right = middle;
            }
            return left < previewSegments.Count && previewSegments[left].Start <= offset ? left : -1;
        }

        private FindMatch ResolvePreviewMatch(int index)
        {
            int start = findMatches[index];
            int first = SegmentAt(start);
            if (first < 0) return null;
            if (previewSegments[first].Formula != null) return new FindMatch { Formula = previewSegments[first].Formula, Ordinal = index };
            int last = SegmentAt(start + findLength - 1);
            if (last < 0) return null;
            FindSegment from = previewSegments[first], to = previewSegments[last];
            FindMatch match = new FindMatch { Ordinal = index };
            match.Length = findLength;
            if (from.Box != null)
            {
                match.Box = from.Box;
                match.Index = start - from.Start;
            }
            else
            {
                match.Start = from.Run.ContentStart.GetPositionAtOffset(start - from.Start);
                match.End = to.Run.ContentStart.GetPositionAtOffset(start + findLength - to.Start);
            }
            return match;
        }

        private static IEnumerable<bool> CollectBlockText(Block block, FindBuilder builder)
        {
            var text = builder.Text;
            Paragraph paragraph = block as Paragraph;
            if (paragraph != null)
            {
                foreach (Inline inline in paragraph.Inlines)
                    foreach (bool step in CollectInlineText(inline, builder)) yield return step;
                text.Append('\n');
                yield break;
            }
            List list = block as List;
            if (list != null)
            {
                foreach (ListItem item in list.ListItems) foreach (Block child in item.Blocks)
                    foreach (bool step in CollectBlockText(child, builder)) yield return step;
                yield break;
            }
            Section section = block as Section;
            if (section != null)
            {
                foreach (Block child in section.Blocks)
                    foreach (bool step in CollectBlockText(child, builder)) yield return step;
                yield break;
            }
            Table table = block as Table;
            if (table != null)
            {
                foreach (TableRowGroup group in table.RowGroups)
                    foreach (TableRow row in group.Rows)
                    {
                        if (row.Cells.Count == 0) continue;
                        FindTableRow indexedRow = new FindTableRow { Start = text.Length, FirstCell = row.Cells[0] };
                        foreach (TableCell cell in row.Cells)
                        {
                            foreach (Block child in cell.Blocks)
                                foreach (bool step in CollectBlockText(child, builder)) yield return step;
                            indexedRow.CellEnds.Add(text.Length);
                        }
                        builder.Rows.Add(indexedRow);
                        yield return true;
                    }
                yield break;
            }
            BlockUIContainer container = block as BlockUIContainer;
            if (container != null)
            {
                if (CollectFormula(container, builder)) { text.Append('\n'); yield return true; yield break; }
                TextBox box = FindVisualOrLogicalTextBox(container.Child);
                if (box != null)
                {
                    FindSegment segment = new FindSegment();
                    segment.Box = box;
                    segment.Start = text.Length;
                    segment.Length = box.Text.Length;
                    builder.Add(segment);
                    text.Append(box.Text);
                    text.Append('\n');
                }
                yield return true;
            }
        }

        // The review overlay maps quoted text one paragraph at a time without a find index.
        private static void CollectInlineText(Inline inline, List<FindSegment> segments, StringBuilder text)
        {
            foreach (bool step in CollectInlineText(inline, new FindBuilder(text, segments))) { }
        }

        private static IEnumerable<bool> CollectInlineText(Inline inline, FindBuilder builder)
        {
            var text = builder.Text;
            Run run = inline as Run;
            if (run != null)
            {
                FindSegment segment = new FindSegment();
                segment.Run = run;
                segment.Start = text.Length;
                segment.Length = run.Text.Length;
                builder.Add(segment);
                text.Append(run.Text);
                yield return true;
                yield break;
            }
            Span span = inline as Span;
            if (span != null)
            {
                foreach (Inline child in span.Inlines)
                    foreach (bool step in CollectInlineText(child, builder)) yield return step;
                yield break;
            }
            if (inline is LineBreak) text.Append('\n');
            if (inline is InlineUIContainer && !CollectFormula(inline, builder)) text.Append('￼');
            yield return true;
        }

        private static bool CollectFormula(TextElement container, FindBuilder builder)
        {
            FormulaInfo formula = container.Tag as FormulaInfo;
            if (formula == null) return false;
            builder.Add(new FindSegment { Start = builder.Text.Length, Length = 1, Formula = formula });
            builder.Text.Append('\ufffc');
            return true;
        }

        private static TextBox FindVisualOrLogicalTextBox(UIElement element)
        {
            if (element == null) return null;
            TextBox direct = element as TextBox;
            if (direct != null) return direct;
            foreach (object child in LogicalTreeHelper.GetChildren(element))
            {
                UIElement childElement = child as UIElement;
                TextBox found = FindVisualOrLogicalTextBox(childElement);
                if (found != null) return found;
            }
            return null;
        }

        private void SelectFindMatch()
        {
            if (findIndex < 0 || findIndex >= findMatches.Count) return;
            ClearCodeSelection();
            findOverlay.InvalidateVisual();
            if (!findInPreview)
            {
                int index = findMatches[findIndex];
                source.Select(index, IsReplacing && findIndex < sourceMatches.Count ? sourceMatches[findIndex].Length : findLength);
                try
                {
                    source.UpdateLayout();
                    EnsureScrollViewers();
                    Rect rect = source.GetRectFromCharacterIndex(index);
                    if (sourceScroll != null && !rect.IsEmpty && (rect.Top < 20 || rect.Bottom > sourceScroll.ViewportHeight - 20))
                        sourceScroll.ScrollToVerticalOffset(Math.Max(0, sourceScroll.VerticalOffset + rect.Top - sourceScroll.ViewportHeight / 3));
                }
                catch { }
                return;
            }
            FindMatch match = ResolvePreviewMatch(findIndex);
            if (match == null) return;
            if (match.Formula != null)
            {
                Rect edge = FindEdge(match, false);
                if (edge.IsEmpty) ScrollPreviewToElement(match.Formula.Container);
                else CenterPreviewOn(edge.Top);
                return;
            }
            if (match.Box != null)
            {
                try { preview.Selection.Select(preview.Document.ContentStart, preview.Document.ContentStart); } catch { }
                selectedFindBox = match.Box;
                match.Box.Select(match.Index, match.Length);
                match.Box.BringIntoView();
                Rect boxRect = match.Box.GetRectFromCharacterIndex(match.Index);
                if (!boxRect.IsEmpty) match.Box.ScrollToHorizontalOffset(Math.Max(0, match.Box.HorizontalOffset + boxRect.Left - 40));
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
                {
                    if (selectedFindBox != match.Box || match.Index != match.Box.SelectionStart) return;
                    Rect edge = FindEdge(match, false);
                    if (!edge.IsEmpty) CenterPreviewOn(edge.Top);
                }));
                return;
            }
            try
            {
                Rect rect = match.Start.GetCharacterRect(LogicalDirection.Forward);
                if (!rect.IsEmpty) CenterPreviewOn(rect.Top);
            }
            catch { }
        }

        private void CenterPreviewOn(double top)
        {
            EnsureScrollViewers();
            if (previewScroll == null || Double.IsNaN(top)) return;
            // top is in pixels of the viewer; the scroll offsets of a zoomed preview are not.
            double visible = PreviewScrolling.ViewportPixels(previewScroll);
            if (top >= 30 && top <= visible - 60) return;
            PreviewScrolling.ScrollByPixels(previewScroll, top - visible / 3);
        }
    }
}
