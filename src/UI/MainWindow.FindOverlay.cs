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
            if (match.Formula != null)
            {
                FrameworkElement element = match.Formula.Visual;
                if (element.IsArrangeValid && element.IsDescendantOf(preview))
                {
                    Rect area = element.TransformToAncestor(preview).TransformBounds(new Rect(element.RenderSize));
                    if (match.Formula.Display && match.Formula.Container is BlockUIContainer)
                    {
                        UIElement host = ((BlockUIContainer)match.Formula.Container).Child;
                        if (host.IsDescendantOf(preview))
                            area.Intersect(host.TransformToAncestor(preview).TransformBounds(new Rect(host.RenderSize)));
                    }
                    if (!area.IsEmpty) return area;
                }
                TextPointer at = match.Formula.Container.ContentStart;
                return at.HasValidLayout ? at.GetCharacterRect(LogicalDirection.Forward) : Rect.Empty;
            }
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
            int left=FirstMeasuredMatch(0,findMatches.Count,true);
            FindTableRow previous = left > 0 ? RowContaining(findMatches[left - 1]) : null;
            return previous == null ? left : LowerBoundMatch(previous.Start);
        }

        private int FirstInCell(int left, int right) { return FirstMeasuredMatch(left,right,false); }

        private int FirstMeasuredMatch(int left, int right, bool byRow)
        {
            if (byRow && right - left > 16)
            {
                int first = SegmentAt(findMatches[left]);
                if (first >= 0 && findMatches[right - 1] < SegmentEnd(first) && previewSegments[first].Box != null)
                {
                    var code = previewSegments[first];
                    int from = findMatches[left] - code.Start;
                    if (code.Box.Text.IndexOf('\n', from, findMatches[right - 1] - findMatches[left]) < 0)
                    {
                        Rect row = FindEdge(ResolvePreviewMatch(left), true);
                        if (!row.IsEmpty) return row.Bottom < 0 ? right : left;
                    }
                }
            }
            // An unmeasured run has no ordering information. Search either side of it
            // before choosing a half. Fall back to a forward scan for sparse layouts.
            while (left < right)
            {
                int middle=left+(right-left)/2;
                bool found=false;
                for (int n=0;n<25;n++)
                {
                    int probe=middle+(n%2==0?n/2:-(n+1)/2);
                    if (probe<left || probe>=right) continue;
                    var row=byRow?RowContaining(findMatches[probe]):null;
                    double edge;
                    if (row!=null) edge=RowTop(row);
                    else
                    {
                        Rect rect=FindEdge(ResolvePreviewMatch(probe),true);
                        edge=rect.IsEmpty?Double.NaN:rect.Bottom;
                    }
                    if (Double.IsNaN(edge) || Double.IsInfinity(edge)) continue;
                    if (edge<0) left=probe+1;
                    else right=probe;
                    found=true;
                    break;
                }
                if (!found) break;
            }
            return left;
        }

        private int MergePaintRange(FindMatch match, int index, int limit)
        {
            int after = index + 1;
            if (match == null || match.Start == null || index == findIndex || after >= limit ||
                findMatches[after] != findMatches[index] + findLength) return after;
            int segment = SegmentAt(findMatches[index]);
            if (segment < 0) return after;
            int end = SegmentEnd(segment);
            // Stay within one WPF run. A long uniform line can have thousands of hits,
            // all drawn as a contiguous range except for the selected occurrence.
            while (after < limit && after != findIndex && after - index < 4096 &&
                findMatches[after] == findMatches[after - 1] + findLength && findMatches[after] + findLength <= end)
                after++;
            if (after > index + 1)
            {
                var last = ResolvePreviewMatch(after - 1);
                if (last == null || last.End == null || !last.End.HasValidLayout) return index + 1;
                match.End = last.End;
            }
            return after;
        }

        private System.Collections.Generic.IEnumerable<FindMatch> ViewportMatches(bool navigating)
        {
            int invalid=0;
            int index = FirstViewportCandidate();
            int rowIndex = index < findMatches.Count ? RowAtOrAfter(findMatches[index]) : previewRows.Count;
            while (index < findMatches.Count)
            {
                FindTableRow row = rowIndex < previewRows.Count ? previewRows[rowIndex] : null;
                if (row == null || findMatches[index] < row.Start)
                {
                    FindMatch match = ResolvePreviewMatch(index);
                    Rect edge = FindEdge(match, false);
                    if (edge.IsEmpty)
                    {
                        if (++invalid>512) yield break;
                        index++;
                        continue;
                    }
                    if (edge.Bottom<0) { index++; continue; }
                    if (edge.Top >= preview.ActualHeight)
                    {
                        if (navigating) yield return match;
                        yield break;
                    }
                    if (!navigating && match.Box != null)
                    {
                        // DrawCodeMatches handles the remainder of this box by logical line.
                        FindSegment code = previewSegments[SegmentAt(findMatches[index])];
                        index = LowerBoundMatch(code.Start + code.Length);
                    }
                    else index = navigating ? index + 1 : MergePaintRange(match, index, findMatches.Count);
                    yield return match;
                    continue;
                }

                if (findMatches[index] < row.End)
                {
                    if (RowTop(row) >= preview.ActualHeight)
                    {
                        if (navigating) yield return ResolvePreviewMatch(index);
                        yield break;
                    }
                    int firstBelow = -1;
                    foreach (int cellEnd in row.CellEnds)
                    {
                        if (index >= findMatches.Count || findMatches[index] >= cellEnd) continue;
                        int after = LowerBoundMatch(cellEnd);
                        for (int i = FirstInCell(index, after); i < after; i++)
                        {
                            FindMatch match = ResolvePreviewMatch(i);
                            Rect edge = FindEdge(match, false);
                            if (edge.IsEmpty) { if (++invalid>512) yield break; continue; }
                            if (edge.Bottom<0) continue;
                            if (edge.Top >= preview.ActualHeight)
                            {
                                if (firstBelow < 0) firstBelow = i;
                                break;
                            }
                            if (!navigating) i = MergePaintRange(match, i, after) - 1;
                            yield return match;
                        }
                        index = after;
                    }
                    if (navigating && firstBelow >= 0) { yield return ResolvePreviewMatch(firstBelow); yield break; }
                }
                rowIndex++;
                if (index < findMatches.Count && rowIndex < previewRows.Count && previewRows[rowIndex].End <= findMatches[index])
                    rowIndex = RowAtOrAfter(findMatches[index]);
            }
        }

        private int FirstVisibleMatch()
        {
            if (preview.ActualHeight <= 0 || !preview.IsArrangeValid) return 0;
            foreach (var match in ViewportMatches(true)) if (match != null) return match.Ordinal;
            return findMatches.Count;
        }

        private void PaintFindMatches(DrawingContext drawing)
        {
            if (locatedFormula != null && preview.IsArrangeValid && locatedFormula.Visual.IsDescendantOf(preview))
            {
                Rect area = FindEdge(new FindMatch { Formula = locatedFormula }, false);
                if (!area.IsEmpty)
                {
                    Brush accent = (ReaderApp.Palette ?? Palette.Create(false))["Accent"];
                    area.Inflate(2, 2);
                    drawing.DrawRoundedRectangle(null, new Pen(accent, 1.5), area, 4, 4);
                }
            }
            if (!findInPreview || findBar == null || findBar.Visibility != Visibility.Visible || findMatches.Count == 0 ||
                indexedPreview != preview.Document || preview.ActualHeight <= 0 || !preview.IsArrangeValid) return;
            Palette palette = ReaderApp.Palette ?? Palette.Create(false);
            foreach (var match in ViewportMatches(false))
            {
                if (match == null) continue;
                int index = match.Ordinal;
                Brush brush = palette[index == findIndex ? "FindCurrent" : "FindMatch"];
                if (match.Box != null)
                {
                    DrawCodeMatches(drawing, palette, index, match);
                    continue;
                }
                drawing.PushOpacity(index == findIndex ? 0.55 : 0.66);
                if (match.Formula != null)
                {
                    Rect bounds = FindEdge(match, false);
                    if (!bounds.IsEmpty) drawing.DrawRoundedRectangle(brush, null, bounds, 3, 3);
                }
                else DrawFindRange(drawing, match, brush, preview.ActualHeight);
                drawing.Pop();
            }
        }

        // TextBox.GetRectFromCharacterIndex can format the *whole line* for each call.
        // Restrict work to the scrolled viewport and batch adjacent hits of the same colour.
        private void DrawCodeMatches(DrawingContext drawing, Palette palette, int index, FindMatch match)
        {
            var box = match.Box;
            if (!box.IsArrangeValid || !box.IsDescendantOf(preview) || box.ActualWidth <= 0) return;
            var transform = box.TransformToAncestor(preview);
            var bounds = new Rect(box.RenderSize);
            int start = findMatches[index] - match.Index;
            string text = box.Text;
            while (index < findMatches.Count && findMatches[index] < start + text.Length)
            {
                int character = findMatches[index] - start;
                Rect edge = box.GetRectFromCharacterIndex(character);
                if (edge.IsEmpty) return;
                if (transform.TransformBounds(edge).Top >= preview.ActualHeight) return;
                int lineEnd = text.IndexOf('\n', character);
                if (lineEnd < 0) lineEnd = text.Length;
                int after = LowerBoundMatch(start + Math.Min(text.Length, lineEnd + 1));
                int last = after;
                bool continuous = findMatches[after - 1] - findMatches[index] == (long)(after - index - 1) * findLength;
                if (!continuous && after - index > 96 && box.ExtentWidth > box.ViewportWidth)
                {
                    double y = edge.Top + edge.Height / 2;
                    int left = box.GetCharacterIndexFromPoint(new Point(0, y), true);
                    int right = box.GetCharacterIndexFromPoint(new Point(box.ActualWidth - 1, y), true);
                    if (left >= 0 && right > left)
                    {
                        index = Math.Max(index, LowerBoundMatch(start + left - findLength));
                        last = Math.Min(last, LowerBoundMatch(start + right + 2));
                    }
                }
                while (index < last)
                {
                    bool current = index == findIndex;
                    int first = findMatches[index];
                    int next = index + 1;
                    if (continuous && !current) next = findIndex > index ? Math.Min(last, findIndex) : last;
                    else while (!current && next < last && next != findIndex &&
                        findMatches[next] == findMatches[next - 1] + findLength) next++;
                    Rect a = first - start == character ? edge : box.GetRectFromCharacterIndex(first - start);
                    Rect b = box.GetRectFromCharacterIndex(findMatches[next - 1] - start + findLength - 1, true);
                    if (!a.IsEmpty && !b.IsEmpty)
                    {
                        Rect range = Rect.Intersect(Rect.Union(a, b), bounds);
                        if (!range.IsEmpty)
                        {
                            drawing.PushOpacity(current ? 0.55 : 0.66);
                            drawing.DrawRectangle(palette[current ? "FindCurrent" : "FindMatch"], null, transform.TransformBounds(range));
                            drawing.Pop();
                        }
                    }
                    index = next;
                }
                index = after;
            }
        }

        private static void DrawFindRange(DrawingContext drawing, FindMatch match, Brush brush, double height)
        {
            TextPointer start = match.Start;
            if (start==null || match.End==null || !start.HasValidLayout || !match.End.HasValidLayout) return;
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
