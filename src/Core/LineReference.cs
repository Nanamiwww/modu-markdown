using System;
using System.Collections.Generic;
using System.Globalization;
using CodexMarkdownReader.Markdown;

namespace CodexMarkdownReader.Core
{
    // A compact reference to a logical line. Reading positions never store paragraph text.
    internal sealed class LineReference
    {
        internal int Line, SectionOffset;
        internal ulong Section, Text, Before, After;

        internal string Serialize()
        {
            return String.Format(CultureInfo.InvariantCulture, "{0},{1},{2:X},{3:X},{4:X},{5:X}",
                Line, SectionOffset, Section, Text, Before, After);
        }

        internal static LineReference Read(string value)
        {
            string[] f = value.Split(',');
            LineReference a = new LineReference();
            CultureInfo c = CultureInfo.InvariantCulture;
            if (f.Length != 6 || !int.TryParse(f[0], NumberStyles.None, c, out a.Line) ||
                !int.TryParse(f[1], NumberStyles.None, c, out a.SectionOffset) || a.SectionOffset > a.Line ||
                !ulong.TryParse(f[2], NumberStyles.HexNumber, c, out a.Section) ||
                !ulong.TryParse(f[3], NumberStyles.HexNumber, c, out a.Text) || a.Text == 0 ||
                !ulong.TryParse(f[4], NumberStyles.HexNumber, c, out a.Before) ||
                !ulong.TryParse(f[5], NumberStyles.HexNumber, c, out a.After)) return null;
            return a;
        }
    }

    // Built lazily, once per source revision. Empty separator lines don't affect context.
    internal sealed class LineReferenceIndex
    {
        private readonly List<ulong> ids = new List<ulong>();
        private readonly List<bool> weak = new List<bool>();
        private static readonly char[] LineBreaks = { '\r', '\n' };
        private readonly List<HeadingInfo> headings;
        private readonly Dictionary<ulong, int> sections = new Dictionary<ulong, int>();
        private Dictionary<ulong, List<int>> candidates;

        internal LineReferenceIndex(string source, MarkdownDocument document)
        {
            headings = document == null ? new List<HeadingInfo>() : document.Headings;
            foreach (HeadingInfo heading in headings)
                if (!String.IsNullOrEmpty(heading.Id)) sections[Id(heading.Id, 0, heading.Id.Length)] = heading.SourceLine;
            int start = 0;
            while (true)
            {
                int end = source.IndexOfAny(LineBreaks, start);
                int left = start, right = end < 0 ? source.Length : end;
                while (left < right && Char.IsWhiteSpace(source[left])) left++;
                while (right > left && Char.IsWhiteSpace(source[right - 1])) right--;
                ids.Add(Id(source, left, right));
                bool shortLine = right - left <= 4;
                if (!shortLine)
                {
                    int i = left;
                    while (i < right && (Char.IsPunctuation(source[i]) || Char.IsSymbol(source[i]) || Char.IsWhiteSpace(source[i]))) i++;
                    shortLine = i == right;
                }
                weak.Add(shortLine);
                if (end < 0) break;
                start = end + 1;
                if (source[end] == '\r' && start < source.Length && source[start] == '\n') start++;
            }
        }

        private static ulong Id(string s, int i, int end)
        {
            while (i < end && Char.IsWhiteSpace(s[i])) i++;
            while (end > i && Char.IsWhiteSpace(s[end - 1])) end--;
            if (i == end) return 0;
            // FNV-1a is used only as a fast, non-security-related comparison key.
            ulong key = 14695981039346656037UL;
            for (; i < end; i++) key = unchecked((key ^ s[i]) * 1099511628211UL);
            return key == 0 ? 1 : key;
        }

        private int Nonempty(int i, int step)
        {
            while (i >= 0 && i < ids.Count)
            {
                if (ids[i] != 0) return i;
                i += step;
            }
            return -1;
        }

        private ulong Nearby(int line, int step)
        {
            int i = Nonempty(line + step, step);
            return i < 0 ? 0 : ids[i];
        }

        internal LineReference Capture(int line)
        {
            line = Math.Max(0, Math.Min(line, ids.Count - 1));
            int at = Nonempty(line, 1);
            if (at < 0) at = Nonempty(line, -1);
            if (at < 0) return null;
            LineReference a = new LineReference { Line = at, Text = ids[at], Before = Nearby(at, -1), After = Nearby(at, 1) };
            int i = HeadingAt(at);
            if (i >= 0 && !String.IsNullOrEmpty(headings[i].Id))
            {
                string id = headings[i].Id;
                a.Section = Id(id, 0, id.Length);
                a.SectionOffset = at - headings[i].SourceLine;
            }
            return a;
        }

        private int HeadingAt(int line)
        {
            int lo = 0, hi = headings.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (headings[mid].SourceLine <= line) lo = mid + 1; else hi = mid;
            }
            return lo - 1;
        }

        internal int Find(LineReference a)
        {
            if (a == null) return -1;
            int section;
            bool found = sections.TryGetValue(a.Section, out section);
            long expected = found ? (long)section + a.SectionOffset : a.Line;
            if (expected < ids.Count && ids[(int)expected] == a.Text &&
                Nearby((int)expected, -1) == a.Before && Nearby((int)expected, 1) == a.After) return (int)expected;
            if (candidates == null)
            {
                candidates = new Dictionary<ulong, List<int>>();
                for (int i = 0; i < ids.Count; i++)
                {
                    if (ids[i] == 0) continue;
                    List<int> list;
                    if (!candidates.TryGetValue(ids[i], out list)) candidates.Add(ids[i], list = new List<int>());
                    list.Add(i);
                }
            }
            List<int> options;
            if (!candidates.TryGetValue(a.Text, out options)) return -1;
            if (options.Count == 1 && !weak[options[0]]) return options[0];
            int best = -1, score = -1;
            bool tie = false;
            long distance = long.MaxValue;
            foreach (int i in options)
            {
                int h = found ? HeadingAt(i) : -1;
                bool sameSection = h >= 0 && headings[h].SourceLine == section;
                bool before = a.Before != 0 && Nearby(i, -1) == a.Before;
                bool after = a.After != 0 && Nearby(i, 1) == a.After;
                int weight = (sameSection ? 3 : 0) + (before ? 2 : 0) + (after ? 2 : 0);
                long delta = Math.Abs(i - expected);
                // A divider or a short repeated word is not an identity. If its old
                // context disappeared, leave the mark unresolved for manual relocation.
                if (weak[i] && ((found && !sameSection) || (!before && !after && !(sameSection && delta == 0)))) continue;
                if (options.Count > 1 && weight == 0) continue;
                if (weight == score && delta == distance) tie = true;
                if (weight > score || (weight == score && delta < distance))
                {
                    score = weight; distance = delta; best = i; tie = false;
                }
            }
            return tie ? -1 : best;
        }
    }
}
