using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Controls;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.UI
{
    // Keep selection anchored to a rendered formula even when its section or filter changes.
    // Footnotes can be rendered out of source order, so resolve the heading by physical line.
    internal sealed class FormulaSections
    {
        internal readonly List<string> Names = new List<string> { "全部章节" };
        private readonly Dictionary<FormulaInfo, int> index = new Dictionary<FormulaInfo, int>();
        private readonly Dictionary<FormulaInfo, List<string>> numbers = new Dictionary<FormulaInfo, List<string>>();

        internal FormulaSections(RenderResult snapshot)
        {
            var headings = new List<HeadingInfo>(snapshot.Markdown.Headings);
            headings.Sort((a, b) => a.SourceLine.CompareTo(b.SourceLine));
            var counts = new int[headings.Count + 1];
            foreach (var item in snapshot.Formulas)
            {
                int lo = 0, hi = headings.Count;
                while (lo < hi)
                {
                    int mid = lo + (hi - lo) / 2;
                    if (headings[mid].SourceLine <= item.Line) lo = mid + 1;
                    else hi = mid;
                }
                index[item] = lo;
                counts[lo]++;
            }
            var sectionIndex = new int[counts.Length];
            for (int i = 0; i < counts.Length; i++)
            {
                if (counts[i] == 0) continue;
                string name = i == 0 ? "正文起始" :
                    "L" + (headings[i - 1].SourceLine + 1) + "  " + CitationFormatter.Shorten(headings[i - 1].Text ?? "", 80);
                sectionIndex[i] = Names.Count;
                Names.Add(name + "  ·  " + counts[i] + " 式");
            }
            foreach (var item in snapshot.Formulas) index[item] = sectionIndex[index[item]];
        }

        internal bool Includes(FormulaInfo item, int section) { return section == 0 || index[item] == section; }

        internal string Describe(FormulaInfo item)
        {
            return Names[index[item]] + "    " + String.Join("、", Numbers(item)) + "   " + (item.Diagnosis ?? "已排版")
                + "\r\n" + item.SharedText;
        }

        // The layout may resolve a macro into several numbered rows. Reading those
        // tags avoids matching commented-out source or requiring a label on every row.
        private List<string> Numbers(FormulaInfo item)
        {
            List<string> result;
            if (numbers.TryGetValue(item, out result)) return result;
            result = new List<string>();
            if (!String.IsNullOrEmpty(item.Tag)) result.Add(item.Tag);
            var border = item.Visual as Border;
            if (border != null) CollectRowTags(border.Child as MathBox, result);
            numbers[item] = result;
            return result;
        }

        private static void CollectRowTags(MathBox box, List<string> result)
        {
            if (box == null || box.Opacity == 0) return;
            var table = box as MathTable;
            if (table != null && table.RowTags != null)
                foreach (var tag in table.RowTags)
                    if (tag != null && tag.Opacity != 0) result.Add(tag.Describe(false));
            foreach (MathBox child in box.Children) CollectRowTags(child, result);
        }

        internal bool NumberMatches(FormulaInfo item, string query)
        {
            string number = query.Substring(1).Trim();
            if (number.Length == 0) return false;
            foreach (string tag in Numbers(item)) if (tag == number || tag == "(" + number + ")") return true;
            return false;
        }
    }

    internal sealed class ReferenceRow
    {
        internal readonly string Key, Origin;
        internal readonly BibEntry Entry;
        internal readonly CitationReference Used;
        internal readonly bool Conflict;
        internal readonly IList<BibEntry> Duplicates, SameDoi;
        private readonly Bibliography library;

        internal ReferenceRow(string key, string origin) { Key = key; Origin = origin; }

        internal ReferenceRow(Bibliography library, BibEntry entry, CitationReference used)
        {
            this.library = library;
            Key = entry.Key;
            Entry = entry;
            Used = used;
            Origin = used == null ? null : used.Origin;
            Duplicates = library.Duplicates(Key);
            Conflict = library.IsConflict(Key);
            SameDoi = library.SameDoi(entry);
        }

        internal static List<ReferenceRow> Create(Bibliography library, CitationIndex citations)
        {
            var rows = new List<ReferenceRow>();
            var used = new Dictionary<string, CitationReference>(StringComparer.Ordinal);
            foreach (var item in citations.Used) used.Add(item.Entry.Key, item);
            if (library != null) foreach (var entry in library.Entries)
            {
                CitationReference item;
                used.TryGetValue(entry.Key, out item);
                rows.Add(new ReferenceRow(library, entry, item));
            }
            foreach (string missing in citations.Missing) rows.Add(new ReferenceRow(missing, citations.MissingOrigin(missing)));
            return rows;
        }

        internal bool InScope(int index)
        {
            switch (index)
            {
                case 1: return Entry == null;
                case 2: return Duplicates != null;
                case 3: return Conflict;
                case 4: return SameDoi != null;
                case 5: return Entry != null && Used == null;
                case 6: return Used != null;
                default: return true;
            }
        }

        private static bool Contains(string text, string query)
        {
            return text != null && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool MatchesEntry(BibEntry entry, string query)
        {
            return Contains(entry.Description, query) || Contains(entry.Doi, query)
                || Contains(entry.SourceName, query) || Contains(entry.Publisher, query) || Contains(entry.Place, query);
        }

        internal bool Matches(string query)
        {
            if (query.Length == 0 || Contains(Key, query)) return true;
            if (Entry == null) return false;
            if (MatchesEntry(Entry, query) || (Used != null && Contains(Used.CitationText, query))) return true;
            if (Duplicates != null) foreach (var item in Duplicates) if (MatchesEntry(item, query)) return true;
            return false;
        }

        private string Status()
        {
            if (Entry == null) return "缺失";
            return (Conflict ? "冲突 · " : Duplicates != null ? "重复 · " : "") + (SameDoi == null ? "" : "同 DOI · ")
                + (Used == null ? "未引用" : "已引用 " + Used.Occurrences + " 次");
        }

        public override string ToString()
        {
            return Status() + "    " + (Entry == null ? "[@" + Key + "]" : Entry.ToString());
        }

        private static string Identity(BibEntry entry)
        {
            return entry.SourceName + " · " + entry.Type + (entry.Doi == null ? "" : " · DOI " + entry.Doi);
        }

        internal string Details()
        {
            if (Entry == null) return "缺失 [@" + Key + "]\r\n可定位正文核对键名和大小写，或载入包含此键的本地文献库。";
            var text = new StringBuilder(Entry.Citation + "    " + Status() + "    " + Identity(Entry) + "\r\n");
            text.Append(Used == null ? CitationFormatter.Description(Entry, library.Style) : Used.Description);
            if (Duplicates != null)
            {
                text.Append("\r\n同键另有 ").Append(Duplicates.Count).Append(" 条，采用先载入的第一条。");
                int count = 0;
                foreach (var other in Duplicates)
                {
                    if (Conflict && Entry.SamePublicationFields(other)) continue;
                    if (++count > 5) { text.Append("\r\n…"); break; }
                    text.Append("\r\n").Append(Conflict ? "冲突 · " : "重复 · ").Append(Identity(other))
                        .Append("    ").Append(CitationFormatter.Shorten(other.Description, 500));
                }
            }
            if (SameDoi != null)
            {
                text.Append("\r\nDOI 相同的其他键（保留各自条目）");
                int count = 0;
                foreach (var other in SameDoi)
                {
                    if (other == Entry) continue;
                    if (++count > 8) { text.Append(" …"); break; }
                    text.Append("  ").Append(other.Citation);
                }
            }
            return text.ToString();
        }
    }
}
