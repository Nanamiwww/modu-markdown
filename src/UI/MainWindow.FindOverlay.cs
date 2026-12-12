using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        // Painting on a separate surface keeps the original Runs, links and backgrounds intact.
        private sealed class FindOverlay : FrameworkElement
        {
            private readonly MainWindow window;

            public FindOverlay(MainWindow window)
            {
                this.window = window;
                IsHitTestVisible = false;
                ClipToBounds = true;
                Focusable = false;
            }

            protected override void OnRender(DrawingContext drawing)
            {
                base.OnRender(drawing);
                window.PaintFindMatches(drawing);
            }
        }

        private Rect FindEdge(FindMatch match, bool end)
        {
            if (match == null) return Rect.Empty;
            if (match.Box != null)
            {
                if (!match.Box.IsArrangeValid || !match.Box.IsDescendantOf(preview)) return Rect.Empty;
                int character = end ? match.Index + match.Length - 1 : match.Index;
                Rect box = match.Box.GetRectFromCharacterIndex(character, end);
                return box.IsEmpty ? Rect.Empty : match.Box.TransformToAncestor(preview).TransformBounds(box);
            }
            TextPointer pointer = end ? match.End : match.Start;
            return pointer != null && pointer.HasValidLayout
                ? pointer.GetCharacterRect(end ? LogicalDirection.Backward : LogicalDirection.Forward) : Rect.Empty;
        }

        private int LowerBoundMatch(int offset)
        {
            int index = findMatches.BinarySearch(offset);
            return index < 0 ? ~index : index;
        }

        private int RowAtOrAfter(int offset)
        {
            int left = 0, right = previewRows.Count;
            while (left < right)
            {
                int middle = left + (right - left) / 2;
                if (previewRows[middle].End <= offset) left = middle + 1;
                else right = middle;
            }
            return left;
        }

        private FindTableRow RowContaining(int offset)
        {
            int row = RowAtOrAfter(offset);
            return row < previewRows.Count && previewRows[row].Start <= offset ? previewRows[row] : null;
        }

        private static double RowTop(FindTableRow row)
        {
            TextPointer start = row.FirstCell.ContentStart;
            Rect rect = start.HasValidLayout ? start.GetCharacterRect(LogicalDirection.Forward) : Rect.Empty;
            return rect.IsEmpty ? Double.NaN : rect.Top;
        }

        // Text is ordered vertically except between cells of the same row. Use a common row top
        // during the document-wide binary search, then search each cell of intersecting rows.
        private int FirstViewportCandidate()
        {
            int left = 0, right = findMatches.Count;
            while (left < right)
            {
                int middle = left + (right - left) / 2;
                FindTableRow row = RowContaining(findMatches[middle]);
                double edge;
                if (row != null) edge = RowTop(row);
                else
                {
                    Rect rect = FindEdge(ResolvePreviewMatch(middle), true);
                    edge = rect.IsEmpty ? Double.NaN : rect.Bottom;
                }
                if (edge < 0) left = middle + 1;
                else right = middle;
            }
            FindTableRow previous = left > 0 ? RowContaining(findMatches[left - 1]) : null;
            return previous == null ? left : LowerBoundMatch(previous.Start);
        }

        private int FirstInCell(int left, int right)
        {
            while (left < right)
            {
                int middle = left + (right - left) / 2;
                Rect rect = FindEdge(ResolvePreviewMatch(middle), true);
                if (!rect.IsEmpty && rect.Bottom < 0) left = middle + 1;
                else right = middle;
            }
            return left;
        }

        private System.Collections.Generic.IEnumerable<int> ViewportMatches(bool navigating)
        {
            int index = FirstViewportCandidate();
            int rowIndex = index < findMatches.Count ? RowAtOrAfter(findMatches[index]) : previewRows.Count;
            while (index < findMatches.Count)
            {
                FindTableRow row = rowIndex < previewRows.Count ? previewRows[rowIndex] : null;
                if (row == null || findMatches[index] < row.Start)
                {
                    FindMatch match = ResolvePreviewMatch(index);
                    Rect edge = FindEdge(match, false);
                    if (edge.IsEmpty || edge.Top >= preview.ActualHeight)
                    {
                        if (navigating) yield return index;
                        yield break;
                    }
                    yield return index++;
                    continue;
                }

                if (findMatches[index] < row.End)
                {
                    if (RowTop(row) >= preview.ActualHeight)
                    {
                        if (navigating) yield return index;
                        yield break;
                    }
                    int firstBelow = -1;
                    foreach (int cellEnd in row.CellEnds)
                    {
                        if (index >= findMatches.Count || findMatches[index] >= cellEnd) continue;
                        int after = LowerBoundMatch(cellEnd);
                        for (int i = FirstInCell(index, after); i < after; i++)
                        {
                            Rect edge = FindEdge(ResolvePreviewMatch(i), false);
                            if (edge.IsEmpty) continue;
                            if (edge.Top >= preview.ActualHeight)
                            {
                                if (firstBelow < 0) firstBelow = i;
                                break;
                            }
                            yield return i;
                        }
                        index = after;
                    }
                    if (navigating && firstBelow >= 0) { yield return firstBelow; yield break; }
                }
                rowIndex++;
                if (index < findMatches.Count && rowIndex < previewRows.Count && previewRows[rowIndex].End <= findMatches[index])
                    rowIndex = RowAtOrAfter(findMatches[index]);
            }
        }

        private int FirstVisibleMatch()
        {
            if (preview.ActualHeight <= 0 || !preview.IsArrangeValid) return 0;
            foreach (int index in ViewportMatches(true)) return index;
            return findMatches.Count;
        }

        private void PaintFindMatches(DrawingContext drawing)
        {
            if (!findInPreview || findBar == null || findBar.Visibility != Visibility.Visible || findMatches.Count == 0 ||
                indexedPreview != preview.Document || preview.ActualHeight <= 0 || !preview.IsArrangeValid) return;
            Palette palette = ReaderApp.Palette ?? Palette.Create(false);
            foreach (int index in ViewportMatches(false))
            {
                FindMatch match = ResolvePreviewMatch(index);
                Brush brush = palette[index == findIndex ? "FindCurrent" : "FindMatch"];
                if (match == null) continue;
                drawing.PushOpacity(index == findIndex ? 0.55 : 0.66);
                if (match.Box == null) DrawFindRange(drawing, match, brush, preview.ActualHeight);
                else
                {
                    Rect start = FindEdge(match, false), end = FindEdge(match, true);
                    if (!start.IsEmpty && !end.IsEmpty)
                    {
                        Rect bounds = match.Box.TransformToAncestor(preview).TransformBounds(new Rect(match.Box.RenderSize));
                        Rect range = Rect.Intersect(Rect.Union(start, end), bounds);
                        if (!range.IsEmpty) drawing.DrawRectangle(brush, null, range);
                    }
                }
                drawing.Pop();
            }
        }

        private static void DrawFindRange(DrawingContext drawing, FindMatch match, Brush brush, double height)
        {
            TextPointer start = match.Start;
            Rect finish = match.End.GetCharacterRect(LogicalDirection.Backward);
            while (start != null && start.CompareTo(match.End) < 0)
            {
                Rect left = start.GetCharacterRect(LogicalDirection.Forward);
                if (left.IsEmpty || left.Top >= height) return;
                if (!finish.IsEmpty && Math.Min(left.Bottom, finish.Bottom) - Math.Max(left.Top, finish.Top) > Math.Min(left.Height, finish.Height) * 0.35)
                {
                    drawing.DrawRectangle(brush, null, Rect.Union(left, finish));
                    return;
                }
                TextPointer next = start.GetLineStartPosition(1);
                TextPointer end = next == null || next.CompareTo(match.End) >= 0 ? match.End : next;
                Rect right = end.GetCharacterRect(LogicalDirection.Backward);
                if (!right.IsEmpty && left.Bottom > 0)
                {
                    Rect bounds = Rect.Union(left, right);
                    if (bounds.Width > 0) drawing.DrawRectangle(brush, null, bounds);
                }
                if (end == match.End || next == null || next.CompareTo(start) <= 0) return;
                start = next;
            }
        }
    }
}
