using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Threading;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        // FormulaInfo.SearchText may inspect its WPF visual. Capture it on the dispatcher,
        // along with the boundaries needed to reject matches through code or formula boxes.
        private struct FindRegion
        {
            internal int Start, End;
            internal bool Code;
            internal string Formula;
        }

        private sealed class FindTextSnapshot
        {
            internal readonly Lazy<string> Text;
            internal readonly List<FindRegion> Regions;

            internal FindTextSnapshot(string text, List<FindRegion> regions)
            {
                Regions = regions;
                Text = new Lazy<string>(delegate { return regions == null ? text : FormulaSearch.Fold(text); });
            }
        }

        private sealed class FindBuilder
        {
            internal readonly FlowDocument Document;
            internal readonly StringBuilder Text;
            internal readonly List<FindSegment> Segments;
            internal readonly List<FindTableRow> Rows;
            internal readonly List<FindRegion> Regions;
            internal readonly IEnumerator<bool> Steps;

            internal FindBuilder(StringBuilder text, List<FindSegment> segments)
            {
                Text = text;
                Segments = segments;
            }

            internal FindBuilder(FlowDocument document) : this(new StringBuilder(), new List<FindSegment>())
            {
                Document = document;
                Rows = new List<FindTableRow>();
                Regions = new List<FindRegion>();
                Steps = Collect().GetEnumerator();
            }

            private IEnumerable<bool> Collect()
            {
                if (Document == null) yield break;
                foreach (Block block in Document.Blocks)
                    foreach (bool step in CollectBlockText(block, this)) yield return step;
            }

            internal void Add(FindSegment segment)
            {
                Segments.Add(segment);
                if (Regions == null) return;
                Regions.Add(new FindRegion { Start = segment.Start, End = segment.Start + segment.Length,
                    Code = segment.Box != null, Formula = segment.Formula == null ? null : segment.Formula.SearchText });
            }
        }

        private FindBuilder pendingFindIndex;

        private void EnsurePreviewIndex()
        {
            AdvancePreviewIndex(false);
        }

        // A new query on the same preview can resume a partly built index. A new document,
        // a patched run, or closing the bar discards it. Never publish partial match counts.
        private bool AdvancePreviewIndex(bool sliced)
        {
            if (indexedPreview == preview.Document && previewIndex != null) return true;
            if (pendingFindIndex == null || pendingFindIndex.Document != preview.Document)
                pendingFindIndex = new FindBuilder(preview.Document);
            var builder = pendingFindIndex;
            Stopwatch watch = Stopwatch.StartNew();
            while (builder.Steps.MoveNext())
                if (sliced && watch.ElapsedMilliseconds >= 6) return false;
            builder.Steps.Dispose();
            indexedPreview = builder.Document;
            previewIndex = new FindTextSnapshot(builder.Text.ToString(), builder.Regions);
            previewSegments = builder.Segments;
            previewRows = builder.Rows;
            pendingFindIndex = null;
            return true;
        }

        private void StartLiteralFind(string query, bool jump, int previous)
        {
            bool inPreview = findInPreview;
            string sourceText = source.Text;
            bool background = sourceText.Length > LongFindThreshold;
            int ticket = searchRevision;
            StringComparison comparison = FindComparison;
            var dispatcher = Dispatcher;
            searching = true;
            findCount.Text = "查找中…";
            Action prepare = null;
            prepare = delegate
            {
                if (ticket != searchRevision || windowClosed) return;
                try
                {
                    if (inPreview && !AdvancePreviewIndex(background))
                    {
                        dispatcher.BeginInvoke(DispatcherPriority.Background, prepare);
                        return;
                    }
                }
                catch (InvalidOperationException)
                {
                    pendingFindIndex = null;
                    searching = false;
                    findCount.Text = "请重试";
                    SetStatus("预览正在变化，请等刷新后重新查找。", true);
                    return;
                }
                FindTextSnapshot snapshot = inPreview ? previewIndex : new FindTextSnapshot(sourceText, null);
                Action work = delegate
                {
                    if (ticket != searchRevision) return;
                    int length = 0;
                    List<int> found = null;
                    try { found = FindOffsets(snapshot, query, comparison, ticket, out length); }
                    catch (Exception) { /* Report on the dispatcher only if still current. */ }
                    if (ticket != searchRevision) return;
                    Action publish = delegate
                    {
                        if (ticket != searchRevision || windowClosed) return;
                        searching = false;
                        if (findBar.Visibility != Visibility.Visible || findBox.Text != query ||
                            inPreview != findInPreview || IsReplacing || FindComparison != comparison ||
                            (inPreview ? previewStale || previewIndex != snapshot : source.Text != sourceText)) return;
                        if (found == null)
                        {
                            findCount.Text = "请重试";
                            SetStatus("未能完成查找，请缩小范围后重试。", true);
                            return;
                        }
                        findLength = length;
                        findMatches = found;
                        FinishFind(jump, previous);
                    };
                    if (!background) publish();
                    else if (!dispatcher.HasShutdownStarted)
                    {
                        try { dispatcher.BeginInvoke(DispatcherPriority.Background, publish); }
                        catch (InvalidOperationException) { }
                    }
                };
                if (background) ThreadPool.QueueUserWorkItem(delegate { work(); });
                else work();
            };
            if (background && inPreview) dispatcher.BeginInvoke(DispatcherPriority.Background, prepare);
            else prepare();
        }

        private List<int> FindOffsets(FindTextSnapshot snapshot, string raw, StringComparison comparison,
            int ticket, out int length)
        {
            var hits = new List<int>();
            var regions = snapshot.Regions;
            string text = snapshot.Text.Value;
            string folded = regions == null ? raw : FormulaSearch.Fold(raw);
            string compact = regions == null ? "" : FormulaSearch.Compact(folded);
            string query = regions == null ? raw : FormulaSearch.ProseQuery(folded, compact);
            length = query.Length;
            if (length == 0) return hits;
            int next = 0, segment = 0;
            while (next <= text.Length - length)
            {
                if (ticket != searchRevision) return null;
                // Keep cancellation responsive on sparse hits, with length - 1 characters of
                // overlap so a match starting at the last character of a chunk is included.
                int starts = Math.Min(Math.Max(32768, length), text.Length - length - next + 1);
                int at = length == 1 && text[next] == query[0] ? next :
                    text.IndexOf(query, next, starts + length - 1, comparison);
                if (at < 0) { next += starts; continue; }
                next = at + length;
                if (regions != null)
                {
                    while (segment < regions.Count && regions[segment].End <= at)
                    {
                        if (ticket != searchRevision) return null;
                        FindRegion r = regions[segment++];
                        if (r.Formula != null && FormulaSearch.Matches(r.Formula, folded, compact, comparison)) hits.Add(r.Start);
                    }
                    if (segment == regions.Count) break;
                    FindRegion first = regions[segment];
                    if (at < first.Start || first.Formula != null) continue;
                    if (next > first.End)
                    {
                        if (first.Code) continue;
                        int last = segment;
                        while (last < regions.Count && regions[last].End < next &&
                            regions[last].Formula == null && !regions[last].Code) last++;
                        if (last == regions.Count || regions[last].Start >= next ||
                            regions[last].Formula != null || regions[last].Code) continue;
                    }
                }
                hits.Add(at);
            }
            if (regions != null)
                for (; segment < regions.Count; segment++)
                {
                    if (ticket != searchRevision) return null;
                    FindRegion r = regions[segment];
                    if (r.Formula != null && FormulaSearch.Matches(r.Formula, folded, compact, comparison)) hits.Add(r.Start);
                }
            return hits;
        }
    }
}
