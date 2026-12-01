using System;
using System.Windows;
using System.Windows.Controls;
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
            bool inSource = viewMode == ViewMode.Source || (viewMode == ViewMode.Split && lastReadingPaneWasSource);
            ScrollViewer scroll = inSource ? sourceScroll : previewScroll;
            if (scroll == null || scroll.ViewportHeight <= 0 || scroll.ScrollableHeight <= 0) return null;
            double offset = scroll.VerticalOffset, extent = scroll.ScrollableHeight;
            ReadingPosition position = new ReadingPosition();
            position.DocumentFraction = GetScrollProgress(scroll);
            if (offset <= 0 || lastRender == null || lastMarkdownText != source.Text) return position;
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
            if (currentPath == null || locationPending || !readingPositionMoved) return;
            ReadingPosition position = CaptureReadingPosition();
            if (position != null) position.Save(currentPath);
        }

        private void RestoreReadingPane(ReadingPosition position, bool inSource, int heading)
        {
            ScrollViewer scroll = inSource ? sourceScroll : previewScroll;
            if (scroll == null || scroll.ViewportHeight <= 0) return;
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

        private void RestoreReadingPositionWhenReady(ReadingPosition position)
        {
            if (position == null) return;
            int generation = documentGeneration;
            locationPending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                if (generation != documentGeneration) return;
                try { RestoreReadingPosition(position); }
                finally { locationPending = false; }
            }));
        }
    }
}
