using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private int documentGeneration;
        private bool locationPending;
        private bool lastReadingPaneWasSource;
        private bool readingPositionMoved;
        private double restoredSourceOffset = double.NaN, restoredPreviewOffset = double.NaN;
        private int locationRequest;
        private ReadingPosition lastVisiblePosition, deferredPosition;
        private bool deferredRemember, deferredEnd;
        private LineReferenceIndex paragraphIndex;
        private readonly List<int> paragraphLines = new List<int>();
        private readonly Dictionary<int, TextElement> paragraphElements = new Dictionary<int, TextElement>();

        private LineReferenceIndex ParagraphIndex
        {
            get { return paragraphIndex ?? (paragraphIndex = new LineReferenceIndex(source.Text, lastMarkdown)); }
        }

        private void RebuildParagraphMap()
        {
            paragraphIndex = null;
            paragraphLines.Clear();
            paragraphElements.Clear();
            if (lastRender == null) return;
            foreach (var entry in lastRender.SourceLines)
            {
                int line = entry.Value;
                if (line < 0) continue;
                if (!paragraphElements.ContainsKey(line)) paragraphLines.Add(line);
                else if (!(entry.Key is Paragraph)) continue;
                paragraphElements[line] = entry.Key;
            }
            paragraphLines.Sort();
        }

        private TextElement ParagraphForLine(int line)
        {
            if (paragraphLines.Count == 0) return null;
            int index = paragraphLines.BinarySearch(line);
            if (index < 0) index = Math.Max(0, ~index - 1);
            return paragraphElements[paragraphLines[index]];
        }

        private int FirstPreviewParagraph()
        {
            if (paragraphLines.Count == 0) return -1;
            int lo = 0, hi = paragraphLines.Count;
            double inset = 18 * preview.Zoom / 100.0;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                double top = PreviewScrolling.ViewTop(paragraphElements[paragraphLines[mid]]);
                if (double.IsNaN(top) || double.IsInfinity(top))
                {
                    // WPF may be formatting a later range. A missing measurement
                    // cannot decide either side of the binary search.
                    bool measured = lo > 0;
                    for (int i = lo; i < hi; i++)
                    {
                        top = PreviewScrolling.ViewTop(paragraphElements[paragraphLines[i]]);
                        if (double.IsNaN(top) || double.IsInfinity(top)) continue;
                        measured = true;
                        if (top > inset + .5) { if (lo == 0) lo = i + 1; break; }
                        lo = i + 1;
                    }
                    if (!measured) return -1;
                    break;
                }
                if (top <= inset + .5) lo = mid + 1; else hi = mid;
            }
            int index = Math.Max(0, lo - 1);
            // A gap between paragraphs should be anchored to the paragraph still visible.
            if (lo > 0 && lo < paragraphLines.Count)
            {
                var end = paragraphElements[paragraphLines[index]].ContentEnd;
                if (end.HasValidLayout && end.GetCharacterRect(LogicalDirection.Backward).Bottom < 0) index++;
            }
            return paragraphLines[index];
        }

        private void CaptureParagraph(ReadingPosition position, bool inSource)
        {
            int line;
            if (inSource)
            {
                int at = source.GetCharacterIndexFromPoint(new Point(source.Padding.Left + 2, source.Padding.Top + 2), true);
                if (at < 0) return;
                line = LogicalLineOf(at);
            }
            else line = FirstPreviewParagraph();
            if (line < 0) return;
            LineReference paragraph = ParagraphIndex.Capture(line);
            if (paragraph == null) return;
            double top;
            if (inSource)
            {
                Rect rect = source.GetRectFromCharacterIndex(LogicalLineStart(paragraph.Line));
                if (rect.IsEmpty) return;
                top = rect.Top;
            }
            else
            {
                TextElement element = ParagraphForLine(paragraph.Line);
                if (element == null) return;
                top = PreviewScrolling.ViewTop(element);
            }
            if (double.IsNaN(top)) return;
            position.FromSource = inSource;
            position.Paragraph = paragraph;
            position.ParagraphTop = top * 100.0 / Math.Max(50, settings.Zoom);
        }

        private bool RestoreParagraph(ReadingPosition position, bool inSource, ScrollViewer scroll)
        {
            if (position.Paragraph == null || lastMarkdownText != source.Text) return false;
            int line = ParagraphIndex.Find(position.Paragraph);
            if (line < 0) return false;
            double top = (position.FromSource == inSource ? position.ParagraphTop : 18) * settings.Zoom / 100.0;
            if (inSource)
            {
                int start = LogicalLineStart(line);
                if (start < 0) return false;
                Rect rect = source.GetRectFromCharacterIndex(start);
                if (rect.IsEmpty) return false;
                restoredSourceOffset = Math.Max(0, Math.Min(scroll.ScrollableHeight, scroll.VerticalOffset + rect.Top - top));
                scroll.ScrollToVerticalOffset(restoredSourceOffset);
                scroll.UpdateLayout();
            }
            else
            {
                var element = ParagraphForLine(line);
                if (element == null || double.IsNaN(PreviewScrolling.ViewTop(element))) return false;
                PreviewScrolling.ScrollToTop(scroll, element, top);
                restoredPreviewOffset = scroll.VerticalOffset;
            }
            return true;
        }

        private void NoteReadingScroll(bool inSource, ScrollChangedEventArgs change)
        {
            if (change.VerticalChange == 0 || change.ExtentHeightChange != 0 || change.ViewportHeightChange != 0 ||
                locationPending || paneLayoutTransition || synchronizingScroll) return;
            // WPF can deliver a restore's ScrollChanged after the dispatcher callback has returned.
            double restored = inSource ? restoredSourceOffset : restoredPreviewOffset;
            if (Math.Abs(change.VerticalOffset - restored) <= 0.5) return;
            if (inSource) restoredSourceOffset = double.NaN; else restoredPreviewOffset = double.NaN;
            readingPositionMoved = true;
            if (!suppressScrollSync && DateTime.UtcNow >= (inSource ? ignoreSourceScrollUntil : ignorePreviewScrollUntil))
                lastReadingPaneWasSource = inSource;
        }

        // Absolute offset at which a heading is just below the viewport's top edge.
        private double ReadingHeadingOffset(int index, bool inSource, ScrollViewer scroll)
        {
            if (lastRender == null || index < 0 || index >= lastRender.Headings.Count) return double.NaN;
            var heading = lastRender.Headings[index];
            if (inSource)
            {
                int character = LogicalLineStart(heading.Key.SourceLine);
                if (character < 0) return double.NaN;
                Rect rect = source.GetRectFromCharacterIndex(character);
                return rect.IsEmpty ? double.NaN : scroll.VerticalOffset + rect.Top - source.Padding.Top;
            }
            double top = PreviewScrolling.ViewTop(heading.Value);
            return scroll.VerticalOffset + (top - 18 * preview.Zoom / 100.0) * PreviewScrolling.UnitsPerPixel(scroll);
        }

        private ReadingPosition CaptureReadingPosition()
        {
            // Hidden tabs have no reliable layout. Their latest visible anchor survives
            // disk refreshes, re-styling and startup restoration while still collapsed.
            if (windowFrame.Visibility != Visibility.Visible) return deferredPosition ?? lastVisiblePosition;
            bool inSource = viewMode == ViewMode.Source || (viewMode == ViewMode.Split && lastReadingPaneWasSource);
            ScrollViewer scroll = inSource ? sourceScroll : previewScroll;
            if (scroll == null || scroll.ViewportHeight <= 0 || scroll.ScrollableHeight <= 0) return null;
            double offset = scroll.VerticalOffset, extent = scroll.ScrollableHeight;
            ReadingPosition position = new ReadingPosition();
            position.DocumentFraction = GetScrollProgress(scroll);
            if (offset <= 0 || lastRender == null || lastMarkdownText != source.Text) return position;
            try { CaptureParagraph(position, inSource); }
            catch (InvalidOperationException) { }
            catch (ArgumentException) { }
            int lo = 0, hi = lastRender.Headings.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                double at = ReadingHeadingOffset(mid, inSource, scroll);
                if (double.IsNaN(at)) return position;
                if (at <= offset + 0.5) lo = mid + 1; else hi = mid;
            }
            if (lo == 0) return position;
            double start = Math.Max(0, ReadingHeadingOffset(lo - 1, inSource, scroll));
            double end = lo < lastRender.Headings.Count ? Math.Min(extent, ReadingHeadingOffset(lo, inSource, scroll)) : extent;
            if (end > start)
            {
                position.Heading = lastRender.Headings[lo - 1].Key.Id;
                position.SectionFraction = Math.Max(0, Math.Min(1, (offset - start) / (end - start)));
            }
            return position;
        }

        private void SaveReadingPosition()
        {
            if (currentPath == null || locationPending || windowFrame.Visibility != Visibility.Visible) return;
            lastVisiblePosition = CaptureReadingPosition();
            if (lastVisiblePosition != null && readingPositionMoved) lastVisiblePosition.Save(currentPath);
        }

        private void RestoreReadingPane(ReadingPosition position, bool inSource, int heading)
        {
            ScrollViewer scroll = inSource ? sourceScroll : previewScroll;
            if (scroll == null || scroll.ViewportHeight <= 0) return;
            try { if (RestoreParagraph(position, inSource, scroll)) return; }
            catch (InvalidOperationException) { }
            catch (ArgumentException) { }
            double offset = position.DocumentFraction * scroll.ScrollableHeight;
            if (heading >= 0)
            {
                double start = Math.Max(0, ReadingHeadingOffset(heading, inSource, scroll));
                double end = heading + 1 < lastRender.Headings.Count
                    ? Math.Min(scroll.ScrollableHeight, ReadingHeadingOffset(heading + 1, inSource, scroll)) : scroll.ScrollableHeight;
                if (end > start) offset = start + position.SectionFraction * (end - start);
            }
            if (inSource) restoredSourceOffset = offset; else restoredPreviewOffset = offset;
            scroll.ScrollToVerticalOffset(offset);
            scroll.UpdateLayout();
        }

        private void RestoreReadingPosition(ReadingPosition position)
        {
            contentGrid.UpdateLayout();
            EnsureScrollViewers();
            int heading = lastRender == null || String.IsNullOrEmpty(position.Heading) ? -1 :
                lastRender.Headings.FindIndex(pair => pair.Key.Id == position.Heading);
            ignoreSourceScrollUntil = ignorePreviewScrollUntil = DateTime.UtcNow.AddMilliseconds(250);
            if (viewMode != ViewMode.Source) RestoreReadingPane(position, false, heading);
            if (viewMode != ViewMode.Preview) RestoreReadingPane(position, true, heading);
            readingPositionMoved = false;
        }

        private int CancelPendingLocation()
        {
            deferredPosition = null;
            deferredEnd = locationPending = false;
            return ++locationRequest;
        }

        private void RestoreReadingPositionWhenReady(ReadingPosition position, bool remember = false)
        {
            if (position == null) return;
            int generation = documentGeneration;
            int request = ++locationRequest;
            deferredPosition = position;
            deferredRemember = remember;
            deferredEnd = false;
            locationPending = true;
            WhenFlowReady(delegate
            {
                if (generation != documentGeneration || request != locationRequest) return;
                if (windowFrame.Visibility != Visibility.Visible) return;
                try
                {
                    RestoreReadingPosition(position);
                    lastVisiblePosition = position;
                    lastReadingPaneWasSource = position.FromSource;
                    readingPositionMoved = remember;
                }
                finally { locationPending = false; deferredPosition = null; }
            });
        }

        private void ReviewActivated()
        {
            if (windowFrame.Visibility != Visibility.Visible || !locationPending) return;
            if (deferredEnd) ReviewGoToEnd();
            else if (deferredPosition != null) RestoreReadingPositionWhenReady(deferredPosition, deferredRemember);
        }
    }
}
