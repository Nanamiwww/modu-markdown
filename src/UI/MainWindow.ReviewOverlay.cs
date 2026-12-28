using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        // Overlays are siblings of the editor/viewer, never part of the FlowDocument.
        // They don't change the user's Markdown, undo history, clipboard, or exports.
        private sealed class ReviewOverlay : FrameworkElement
        {
            private readonly MainWindow window;
            private readonly bool editor;
            internal ReviewOverlay(MainWindow window, bool editor)
            {
                this.window = window;
                this.editor = editor;
                IsHitTestVisible = false;
                Focusable = false;
                ClipToBounds = true;
                Loaded += delegate { InvalidateVisual(); };
            }

            protected override void OnRender(DrawingContext drawing)
            {
                base.OnRender(drawing);
                try { window.PaintReview(drawing, editor); }
                catch (InvalidOperationException) { } // A document can be detached during a layout pass.
                catch (ArgumentException) { }
            }
        }

        private ReviewOverlay reviewSourceOverlay, reviewPreviewOverlay;

        private void InstallReviewOverlays()
        {
            reviewSourceOverlay = new ReviewOverlay(this, true);
            reviewPreviewOverlay = new ReviewOverlay(this, false);
            sourcePanel.Children.Add(reviewSourceOverlay);
            previewPanel.Children.Insert(1, reviewPreviewOverlay);
            source.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(delegate { reviewSourceOverlay.InvalidateVisual(); }));
            preview.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(delegate { reviewPreviewOverlay.InvalidateVisual(); }));
            source.TextChanged += delegate { InvalidateReview(); };
            source.SizeChanged += delegate { reviewSourceOverlay.InvalidateVisual(); };
            preview.SizeChanged += delegate { reviewPreviewOverlay.InvalidateVisual(); };
        }

        private void InvalidateReview()
        {
            if (reviewSourceOverlay != null) reviewSourceOverlay.InvalidateVisual();
            if (reviewPreviewOverlay != null) reviewPreviewOverlay.InvalidateVisual();
        }

        private static int NthQuote(string line, string quote, int occurrence)
        {
            if (String.IsNullOrEmpty(quote)) return -1;
            int at = 0;
            while (at < line.Length)
            {
                int found = line.IndexOf(quote, at, StringComparison.Ordinal);
                if (found < 0 || occurrence-- == 0) return found;
                at = found + quote.Length;
            }
            return -1;
        }

        private static List<int> ReviewQuoteOffsets(string text, string quote, bool excludeMarkup)
        {
            var offsets = new List<int>();
            int i = 0;
            while (i < text.Length)
            {
                if (excludeMarkup)
                {
                    // Keep display text and remove the non-visible destination. For an
                    // incomplete or ambiguous match the caller highlights only the line.
                    if (text[i] == ']' && i + 1 < text.Length && (text[i + 1] == '(' || text[i + 1] == '['))
                    {
                        char open = text[i + 1], close = open == '(' ? ')' : ']';
                        int depth = 1;
                        i += 2;
                        while (i < text.Length && depth > 0)
                        {
                            char ch = text[i++];
                            if (ch == '\\' && i < text.Length) i++;
                            else if (ch == open) depth++;
                            else if (ch == close) depth--;
                        }
                        continue;
                    }
                    if (text[i] == '[' && i + 1 < text.Length && text[i + 1] == '[')
                    {
                        int end = text.IndexOf(']', i + 2, Math.Min(1024, text.Length - i - 2));
                        int bar = end < 0 ? -1 : text.IndexOf('|', i + 2, end - i - 2);
                        if (bar >= 0) { i = bar + 1; continue; }
                    }
                    if (text[i] == '<' && String.CompareOrdinal(text, i, "<!--", 0, 4) == 0)
                    {
                        int end = text.IndexOf("-->", i + 4, StringComparison.Ordinal);
                        if (end < 0) break;
                        i = end + 3;
                        continue;
                    }
                }
                if (text[i] != quote[0] || String.CompareOrdinal(text, i, quote, 0, quote.Length) != 0) { i++; continue; }
                offsets.Add(i);
                i += quote.Length;
            }
            return offsets;
        }

        // Persist RC1's source-line ordinal. Translate only if the visible occurrences
        // can be paired one-to-one, including soft-wrapped multi-line paragraphs.
        private int ReviewMapOccurrence(Paragraph paragraph, string quote, int ordinal, bool fromSource, ref int line,
            string visible = null)
        {
            int first;
            if (lastRender == null || String.IsNullOrEmpty(quote) || ordinal < 0 ||
                !lastRender.SourceLines.TryGetValue(paragraph, out first)) return -1;
            int index = paragraphLines.BinarySearch(first);
            int start = LogicalLineStart(first);
            int end = index >= 0 && index + 1 < paragraphLines.Count ? LogicalLineStart(paragraphLines[index + 1]) : source.Text.Length;
            if (start < 0 || end <= start || end - start > 131072) return -1;
            string raw = source.Text.Substring(start, end - start);
            if (visible == null)
            {
                var segments = new List<FindSegment>();
                var text = new StringBuilder();
                foreach (Inline inline in paragraph.Inlines) CollectInlineText(inline, segments, text);
                visible = text.ToString();
            }
            int count = ReviewOccurrence(visible, quote);
            if (count == 0) return -1;
            var offsets = ReviewQuoteOffsets(raw, quote, false);
            if (offsets.Count != count) offsets = ReviewQuoteOffsets(raw, quote, true);
            if (offsets.Count != count) return -1;
            if (fromSource)
            {
                int lo = LogicalLineStart(line), hi = LogicalLineEnd(line);
                if (lo < start || hi < lo || hi > end) return -1;
                int offset = NthQuote(source.Text.Substring(lo, hi - lo), quote, ordinal);
                return offset < 0 ? -1 : offsets.IndexOf(lo + offset - start);
            }
            if (ordinal >= offsets.Count) return -1;
            int position = start + offsets[ordinal];
            line = LogicalLineOf(position);
            int lineStart = LogicalLineStart(line);
            return ReviewOccurrence(source.Text.Substring(lineStart, position - lineStart), quote);
        }

        private FindMatch ReviewQuoteRange(Paragraph paragraph, ReviewMark mark)
        {
            if (paragraph == null || mark.Quote.Length == 0) return null;
            var segments = new List<FindSegment>();
            var text = new StringBuilder();
            foreach (Inline inline in paragraph.Inlines) CollectInlineText(inline, segments, text);
            string visible = text.ToString();
            int line = mark.Line;
            int occurrence = ReviewMapOccurrence(paragraph, mark.Quote, mark.Occurrence, true, ref line, visible);
            if (occurrence < 0) return null;
            int start = NthQuote(visible, mark.Quote, occurrence);
            if (start < 0) return null;
            int stop = start + mark.Quote.Length;
            FindMatch match = new FindMatch();
            foreach (FindSegment segment in segments)
            {
                if (segment.Run == null) continue;
                if (segment.Start <= start && start < segment.Start + segment.Length)
                    match.Start = segment.Run.ContentStart.GetPositionAtOffset(start - segment.Start);
                if (segment.Start < stop && stop <= segment.Start + segment.Length)
                    match.End = segment.Run.ContentStart.GetPositionAtOffset(stop - segment.Start);
                if (match.End != null) break;
            }
            return match.Start != null && match.End != null ? match : null;
        }

        private static void PaintReviewSpan(DrawingContext dc, Brush color, Rect span, bool underline)
        {
            if (span.IsEmpty || span.Width <= 0 || span.Height <= 0 ||
                !ReviewFinite(span.Left) || !ReviewFinite(span.Top) || !ReviewFinite(span.Right) || !ReviewFinite(span.Bottom)) return;
            if (underline) span = new Rect(span.Left, span.Bottom - Math.Min(span.Height, 2.5), span.Width, Math.Min(span.Height, 2));
            dc.DrawRectangle(color, null, span);
        }

        private void PaintSourceSpan(DrawingContext dc, Brush color, Rect span, bool underline)
        {
            if (span.IsEmpty) return;
            span.Offset(source.Margin.Left, 0);
            span.Intersect(new Rect(source.Margin.Left, 0, source.ActualWidth, source.ActualHeight));
            PaintReviewSpan(dc, color, span, underline);
        }

        private bool PaintReviewQuote(DrawingContext dc, bool editor, ReviewMark mark, Brush color)
        {
            if (mark == null || mark.Quote.Length == 0) return false;
            if (editor)
            {
                int start = LogicalLineStart(mark.Line);
                if (start < 0) return false;
                int stop = LogicalLineEnd(mark.Line);
                if (stop < start) return false;
                int pos = NthQuote(source.Text.Substring(start, stop - start), mark.Quote, mark.Occurrence);
                if (pos < 0) return false;
                int first = start + pos, last = first + mark.Quote.Length - 1;
                Rect a = source.GetRectFromCharacterIndex(first), b = source.GetRectFromCharacterIndex(last, true);
                if (a.IsEmpty || b.IsEmpty) return false;
                // Search the actual visual line breaks. Line indexes may drift when
                // TextBox.LineHeight is set and the selection wraps at high zoom.
                while (first < last && Math.Abs(a.Top - b.Top) > 1)
                {
                    int lo = first + 1, hi = last;
                    while (lo < hi)
                    {
                        int middle = lo + (hi - lo) / 2;
                        Rect mid = source.GetRectFromCharacterIndex(middle);
                        if (!mid.IsEmpty && Math.Abs(mid.Top - a.Top) <= 1) lo = middle + 1;
                        else hi = middle;
                    }
                    Rect right = source.GetRectFromCharacterIndex(lo - 1, true);
                    if (!right.IsEmpty) PaintSourceSpan(dc, color, Rect.Union(a, right), mark.Underline);
                    first = lo;
                    a = source.GetRectFromCharacterIndex(first);
                    if (a.IsEmpty) return true;
                }
                PaintSourceSpan(dc, color, Rect.Union(a, b), mark.Underline);
            }
            else
            {
                FindMatch match = ReviewQuoteRange(ParagraphForLine(mark.Line) as Paragraph, mark);
                if (match == null || !match.Start.HasValidLayout || !match.End.HasValidLayout) return false;
                if (!mark.Underline) DrawFindRange(dc, match, color, preview.ActualHeight);
                else
                {
                    TextPointer edge = match.Start;
                    while (edge != null && edge.CompareTo(match.End) < 0)
                    {
                        Rect left = edge.GetCharacterRect(LogicalDirection.Forward);
                        if (left.IsEmpty || left.Top >= preview.ActualHeight) break;
                        TextPointer next = edge.GetLineStartPosition(1);
                        bool finished = next == null || next.CompareTo(match.End) >= 0;
                        Rect right = (finished ? match.End : next).GetCharacterRect(LogicalDirection.Backward);
                        if (!right.IsEmpty) PaintReviewSpan(dc, color, Rect.Union(left, right), true);
                        if (finished || next.CompareTo(edge) <= 0) break;
                        edge = next;
                    }
                }
            }
            return true;
        }

        private void PaintReviewBand(DrawingContext dc, bool editor, int first, int last, Brush color, bool selected, ReviewMark mark, bool removed)
        {
            double top, bottom, height, width, x;
            if (editor)
            {
                int start = LogicalLineStart(first), end = LogicalLineStart(last + 1);
                if (start < 0) return;
                if (end < 0) end = source.Text.Length;
                while (end > start && (source.Text[end - 1] == '\r' || source.Text[end - 1] == '\n')) end--;
                Rect a = source.GetRectFromCharacterIndex(start), b = source.GetRectFromCharacterIndex(Math.Max(start, end - 1));
                if (a.IsEmpty) return;
                top = a.Top; bottom = b.IsEmpty ? a.Bottom : b.Bottom;
                height = source.ActualHeight; width = sourcePanel.ActualWidth; x = source.Margin.Left;
            }
            else
            {
                TextElement from = ParagraphForLine(first), to = ParagraphForLine(last);
                if (from == null || to == null || !from.ContentStart.HasValidLayout || !to.ContentEnd.HasValidLayout) return;
                Rect a = from.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                Rect b = to.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
                if (a.IsEmpty) return;
                top = a.Top; bottom = b.IsEmpty ? a.Bottom : b.Bottom;
                height = preview.ActualHeight; width = preview.ActualWidth;
                x = previewPresenter == null ? 0 : Math.Max(0, (width - previewPresenter.ActualWidth - SystemParameters.VerticalScrollBarWidth) * .5);
            }
            if (removed)
            {
                bool atEnd = first >= LogicalLineOf(source.Text.Length) && reviewDiff != null && last >= reviewDiff.Right.Length;
                top = atEnd ? bottom : top - 1;
                bottom = top + 3;
            }
            if (!ReviewFinite(top) || !ReviewFinite(bottom) || !ReviewFinite(width) || !ReviewFinite(height) ||
                !ReviewFinite(x) || bottom < 0 || top > height) return;
            double left = x + (mark == null ? 1 : 6);
            double size = Math.Max(1, Math.Min(height, bottom) - Math.Max(0, top));
            double y = Math.Max(0, top);
            dc.DrawRectangle(color, null, new Rect(left, y, selected ? 5 : 3, size));
            if (mark != null && mark.Bookmark)
            {
                dc.DrawRectangle(color, null, new Rect(left, y, 7, Math.Min(10, size)));
                return;
            }
            bool underline = mark != null && mark.Underline;
            dc.PushOpacity(removed || underline ? .9 : mark != null ? .28 : selected ? .22 : .10);
            try
            {
                if (!PaintReviewQuote(dc, editor, mark, color))
                    PaintReviewSpan(dc, color, new Rect(left + 4, y, Math.Max(1, width - left - (editor ? 0 : x) - 20), size), underline);
            }
            finally { dc.Pop(); }
        }

        private static bool ReviewFinite(double value)
        {
            return !Double.IsNaN(value) && !Double.IsInfinity(value);
        }

        private void PaintReview(DrawingContext dc, bool editor)
        {
            bool changes = reviewHighlight && ReviewCurrent && reviewDiff.Changes.Count > 0;
            if ((!changes && reviewMarks.Count == 0) || lastMarkdownText != source.Text) return;
            int first, last, finalLine = LogicalLineOf(source.Text.Length);
            if (editor)
            {
                if (!source.IsArrangeValid || source.ActualHeight < 1) return;
                first = LogicalLineOf(source.GetCharacterIndexFromPoint(new Point(source.Padding.Left + 1, 1), true));
                last = LogicalLineOf(source.GetCharacterIndexFromPoint(new Point(source.Padding.Left + 1, source.ActualHeight - 1), true));
            }
            else
            {
                if (!preview.IsArrangeValid || preview.ActualHeight < 1 || paragraphLines.Count == 0) return;
                first = Math.Max(0, FirstPreviewParagraph());
                int lo = 0, hi = paragraphLines.Count;
                while (lo < hi)
                {
                    int mid = lo + (hi - lo) / 2;
                    double y = PreviewScrolling.ViewTop(paragraphElements[paragraphLines[mid]]);
                    if (!ReviewFinite(y)) { lo = paragraphLines.Count; break; }
                    if (y <= preview.ActualHeight) lo = mid + 1;
                    else hi = mid;
                }
                last = lo < paragraphLines.Count ? paragraphLines[lo] - 1 : finalLine;
            }
            Palette colors = ReaderApp.Palette ?? Palette.Create(false);
            if (changes)
            {
                for (int i = 0; i < reviewDiff.Changes.Count; i++)
                {
                    var h = reviewDiff.Changes[i];
                    int line = Math.Min(h.Right, finalLine);
                    if (line > last) break;
                    int end = Math.Max(line, h.Right + h.RightCount - 1);
                    if (end < first) continue;
                    bool removed = h.Kind == ReviewKind.Removed;
                    string key = removed ? "AlertCaution" : h.Kind == ReviewKind.Added ? "AlertTip" : "AlertNote";
                    PaintReviewBand(dc, editor, Math.Max(first, line), removed ? h.Right : Math.Min(last, end),
                        colors[key], i == reviewChange, null, removed);
                }
            }
            int begin = 0, limit = reviewMarks.Count;
            while (begin < limit)
            {
                int mid = begin + (limit - begin) / 2;
                int line = reviewMarks[mid].Line;
                if (line >= 0 && line < first) begin = mid + 1;
                else limit = mid;
            }
            for (int i = begin; i < reviewMarks.Count; i++)
            {
                var mark = reviewMarks[i];
                if (mark.Line < 0 || mark.Line > last) break;
                PaintReviewBand(dc, editor, mark.Line, mark.Line, colors[mark.Bookmark ? "AlertImportant" : HueResources[(int)mark.Hue]],
                    reviewSelectedMark == mark.Id, mark, false);
            }
        }
    }
}
