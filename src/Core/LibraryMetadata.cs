using System;
using System.Collections.Generic;
using System.Threading;
using CodexMarkdownReader.Markdown;

namespace CodexMarkdownReader.Core
{
    internal sealed partial class LibraryDocument
    {
        // Leave the parser's source lines intact. Only scalar top-level header fields and
        // simple lists become searchable data. Never evaluate YAML aliases, tags or objects.
        internal readonly SortedSet<string> Tags = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        internal readonly SortedDictionary<string,List<string>> Properties =
            new SortedDictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
        private int propertyValues;
        internal int RecordCount { get { return Headings.Count + Outgoing.Count + Tags.Count + propertyValues; } }

        private void CollectLibraryMetadata(MarkdownDocument parsed, string text, List<int> offsets,
            int budget, int records, CancellationToken cancel)
        {
            var reader = new MetadataReader(this, budget, records, cancel);
            if (parsed.FrontMatterLines > 0)
            {
                string list = null;
                for (int line = 1; line < parsed.FrontMatterLines - 1; line++)
                {
                    cancel.ThrowIfCancellationRequested();
                    int start = offsets[line];
                    string value = text.Substring(start, offsets[line + 1] - start - 1).TrimEnd();
                    string entry = value.TrimStart();
                    if (entry.Length == 0 || entry[0] == '#') continue;
                    if (list != null && entry.StartsWith("- ", StringComparison.Ordinal))
                    {
                        reader.ReadValues(list, entry.Substring(2).Trim());
                        continue;
                    }
                    list = null;
                    int colon = value.IndexOf(':');
                    if (colon <= 0 || Char.IsWhiteSpace(value[0]) || value[0] == '-') continue;
                    string key = value.Substring(0, colon);
                    string raw = value.Substring(colon + 1).Trim();
                    if (raw.Length == 0 || raw[0] == '#') list = key;
                    else reader.ReadValues(key, raw);
                }
            }
            if (text.IndexOf('#') < 0) return;
            reader.Visit(parsed.Blocks);
            foreach (var note in parsed.UsedFootnotes) reader.Visit(note.Blocks);
        }

        private sealed class MetadataReader
        {
            private readonly LibraryDocument doc;
            private readonly int budget, records;
            private readonly CancellationToken cancel;
            internal MetadataReader(LibraryDocument document, int chars, int limit, CancellationToken token)
            {
                doc = document;
                budget = chars;
                records = limit;
                cancel = token;
            }

            private bool Reserve(int size)
            {
                if (doc.MetadataChars + size > budget || doc.RecordCount >= records ||
                    doc.Tags.Count + doc.propertyValues >= 256)
                {
                    doc.Partial = true;
                    return false;
                }
                doc.MetadataChars += size;
                return true;
            }

            private void Tag(string tag)
            {
                tag = tag.TrimStart('#').Trim();
                if (tag.Length == 0 || doc.Tags.Contains(tag)) return;
                if (tag.Length > 96) { doc.Partial = true; return; }
                if (Reserve(tag.Length)) doc.Tags.Add(tag);
            }

            private void Property(string key, string value)
            {
                value = value.Trim();
                if (value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[value.Length - 1] == value[0])
                    value = value.Substring(1, value.Length - 2);
                if (value.Length == 0) return;
                if (key.Length > 80 || value.Length > 512) { doc.Partial = true; return; }
                if (!Reserve(key.Length + value.Length)) return;
                List<string> values;
                if (!doc.Properties.TryGetValue(key, out values)) doc.Properties[key] = values = new List<string>();
                values.Add(value);
                doc.propertyValues++;
                if (String.Equals(key, "tags", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(key, "tag", StringComparison.OrdinalIgnoreCase) || key == "标签") Tag(value);
            }

            internal void ReadValues(string key, string raw)
            {
                if (raw.Length == 0 || "{|>!&*".IndexOf(raw[0]) >= 0) return;
                bool array = raw[0] == '[';
                int first = array ? 1 : 0;
                char quote = '\0';
                var values = new List<string>();
                bool closed = !array, started = false;
                for (int i = first; i < raw.Length; i++)
                {
                    char c = raw[i];
                    if (quote != '\0')
                    {
                        if (quote == '"' && c == '\\') i++;
                        else if (c == quote) quote = '\0';
                    }
                    else if ((c == '"' || c == '\'') && !started) { quote = c; started = true; }
                    else if (c == '#' && (i == first || Char.IsWhiteSpace(raw[i - 1])))
                    {
                        if (array) return;
                        raw = raw.Substring(0, i);
                        break;
                    }
                    else if (array && (c == ',' || c == ']'))
                    {
                        values.Add(raw.Substring(first, i - first));
                        if (values.Count > 256) { doc.Partial = true; return; }
                        if (c == ']') { closed = true; break; }
                        first = i + 1;
                        started = false;
                    }
                    else if (array && (c == '[' || c == '{')) return;
                    else if (!Char.IsWhiteSpace(c)) started = true;
                }
                if (!closed || quote != '\0') return;
                if (!array) values.Add(raw);
                foreach (string value in values) Property(key, value);
            }

            internal void Visit(List<Block> blocks)
            {
                foreach (Block block in blocks)
                {
                    cancel.ThrowIfCancellationRequested();
                    VisitText(block.Inlines);
                    if (block.HeaderCells != null) foreach (var cell in block.HeaderCells) VisitText(cell);
                    if (block.Rows != null) foreach (var row in block.Rows) foreach (var cell in row) VisitText(cell);
                    Visit(block.Children);
                }
            }

            private void VisitText(List<Inline> items)
            {
                if (items == null) return;
                foreach (Inline item in items)
                {
                    if (item.Kind != InlineKind.Text)
                    {
                        if (item.Kind != InlineKind.Link && item.Children != null) VisitText(item.Children);
                        continue;
                    }
                    string text = item.Text ?? "";
                    for (int i = text.IndexOf('#'); i >= 0; i = text.IndexOf('#', i + 1))
                    {
                        if (i + 1 >= text.Length || (i > 0 && !Char.IsWhiteSpace(text[i - 1]) &&
                            "（(,【，、；;".IndexOf(text[i - 1]) < 0)) continue;
                        int stop = i + 1;
                        bool word = false;
                        while (stop < text.Length && (Char.IsLetterOrDigit(text[stop]) || "_-/".IndexOf(text[stop]) >= 0))
                        {
                            word |= Char.IsLetter(text[stop]);
                            stop++;
                        }
                        if (word) Tag(text.Substring(i + 1, stop - i - 1));
                    }
                }
            }
        }
    }
}
