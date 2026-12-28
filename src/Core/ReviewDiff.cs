using System;
using System.Collections.Generic;

namespace CodexMarkdownReader.Core
{
    internal enum ReviewKind { Same, Added, Removed, Changed }

    // Zero-based source line ranges. A deletion has an empty right-hand range.
    internal sealed class ReviewChange
    {
        internal int Left, LeftCount, Right, RightCount, Row;
        internal ReviewKind Kind
        {
            get { return LeftCount == 0 ? ReviewKind.Added : RightCount == 0 ? ReviewKind.Removed : ReviewKind.Changed; }
        }

        internal string Label
        {
            get
            {
                if (Kind == ReviewKind.Removed) return "删除 " + LeftCount + " 行";
                if (Kind == ReviewKind.Added) return "新增 " + RightCount + " 行";
                return "修改 " + LeftCount + " → " + RightCount + " 行";
            }
        }
    }

    internal sealed class ReviewDiff
    {
        internal readonly string[] Left, Right;
        internal readonly List<ReviewChange> Changes = new List<ReviewChange>();
        internal int Added, Removed, Changed;
        internal bool Grouped;
        // Total DP work is bounded across all gaps, even on repetitive/generated input.
        private int cellsLeft = 2000000;

        internal ReviewDiff(string before, string after)
        {
            Left = Split(before);
            Right = Split(after);
            Compare(0, Left.Length, 0, Right.Length, 0);
            int rows = 0, previous = 0;
            foreach (ReviewChange h in Changes)
            {
                h.Row = rows + h.Right - previous;
                rows = h.Row + Math.Max(h.LeftCount, h.RightCount);
                previous = h.Right + h.RightCount;
                Added += Math.Max(0, h.RightCount - h.LeftCount);
                Removed += Math.Max(0, h.LeftCount - h.RightCount);
                Changed += Math.Min(h.LeftCount, h.RightCount);
            }
        }

        internal string Summary
        {
            get
            {
                return Changes.Count == 0 ? "文本相同" : Changes.Count + " 处变更  ·  新增 " + Added + " 行  ·  删除 " +
                    Removed + " 行  ·  修改 " + Changed + " 行" + (Grouped ? "  ·  大段变更已合并" : "");
            }
        }

        private static string[] Split(string text)
        {
            if (String.IsNullOrEmpty(text)) return new string[0];
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }

        // A line in the old version moves by the cumulative edit size before it.
        internal int MapLine(int line)
        {
            int delta = 0;
            foreach (ReviewChange h in Changes)
            {
                if (line < h.Left) break;
                if (line < h.Left + h.LeftCount)
                    return Math.Min(Math.Max(0, Right.Length - 1), h.Right + Math.Min(line - h.Left, Math.Max(0, h.RightCount - 1)));
                delta += h.RightCount - h.LeftCount;
            }
            return Math.Max(0, Math.Min(Right.Length - 1, line + delta));
        }

        private void Add(int a, int b, int x, int y)
        {
            if (a == b && x == y) return;
            Changes.Add(new ReviewChange { Left = a, LeftCount = b - a, Right = x, RightCount = y - x });
        }

        // Small gaps use an exact longest common subsequence. For large gaps, use
        // an increasing subsequence of lines unique on both sides (patience diff).
        private void Compare(int a, int b, int x, int y, int depth)
        {
            while (a < b && x < y && Left[a] == Right[x]) { a++; x++; }
            while (a < b && x < y && Left[b - 1] == Right[y - 1]) { b--; y--; }
            if (a == b || x == y) { Add(a, b, x, y); return; }
            long cells = ((long)b - a + 1) * (y - x + 1);
            if (cells <= Math.Min(cellsLeft, 300000))
            {
                cellsLeft -= (int)cells;
                Exact(a, b, x, y);
                return;
            }
            if (depth >= 8) { Grouped = true; Add(a, b, x, y); return; }
            Dictionary<string, int> l = Unique(Left, a, b), r = Unique(Right, x, y);
            List<int> tails = new List<int>();
            List<int> chain = new List<int>();
            List<int> prior = new List<int>();
            List<int> indexes = new List<int>();
            for (int i = a; i < b; i++)
            {
                int j;
                if (l[Left[i]] != i || !r.TryGetValue(Left[i], out j) || j < 0) continue;
                int k = ~tails.BinarySearch(j);
                prior.Add(k == 0 ? -1 : chain[k - 1]);
                indexes.Add(i);
                if (k == tails.Count) { tails.Add(j); chain.Add(indexes.Count - 1); }
                else { tails[k] = j; chain[k] = indexes.Count - 1; }
            }
            if (chain.Count == 0) { Grouped = true; Add(a, b, x, y); return; }
            Stack<int> anchors = new Stack<int>();
            for (int n = chain[chain.Count - 1]; n >= 0; n = prior[n]) anchors.Push(indexes[n]);
            foreach (int i in anchors)
            {
                int j = r[Left[i]];
                Compare(a, i, x, j, depth + 1);
                a = i + 1; x = j + 1;
            }
            Compare(a, b, x, y, depth + 1);
        }

        private static Dictionary<string, int> Unique(string[] lines, int start, int end)
        {
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = start; i < end; i++)
                if (lines[i].Length > 0) seen[lines[i]] = seen.ContainsKey(lines[i]) ? -1 : i;
                else seen[lines[i]] = -1;
            return seen;
        }

        private void Exact(int a, int b, int x, int y)
        {
            int width = y - x + 1;
            int[] score = new int[(b - a + 1) * width];
            for (int i = b - 1; i >= a; i--)
            {
                int row = (i - a) * width;
                for (int j = y - 1; j >= x; j--)
                {
                    int p = row + j - x;
                    score[p] = Left[i] == Right[j] ? score[p + width + 1] + 1 : Math.Max(score[p + width], score[p + 1]);
                }
            }
            int old = a, now = x, from = a, start = x;
            while (old < b && now < y)
            {
                if (Left[old] == Right[now])
                {
                    Add(from, old, start, now);
                    from = ++old; start = ++now;
                }
                else
                {
                    int p = (old - a) * width + now - x;
                    if (score[p + width] >= score[p + 1]) old++; else now++;
                }
            }
            Add(from, b, start, y);
        }
    }
}
