using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using CodexMarkdownReader.Markdown;

namespace CodexMarkdownReader.Core
{
    internal sealed class LibraryHeading
    {
        internal string Text, Id;
        internal int Line, Offset;
    }

    internal sealed class LibraryReference
    {
        internal string Target, Context;
        internal int Line;
        internal bool Wiki;
    }

    internal sealed partial class LibraryDocument
    {
        internal string FullPath, Relative, Name, Title, Preview, Content;
        internal long Bytes;
        internal DateTime Modified;
        internal bool HasText, Partial;
        internal int MetadataChars;
        internal readonly List<LibraryHeading> Headings = new List<LibraryHeading>();
        internal readonly List<LibraryReference> Outgoing = new List<LibraryReference>();

        internal static string Excerpt(string text, int at, int width, int before = 0, int limit = Int32.MaxValue)
        {
            if (String.IsNullOrEmpty(text)) return "";
            int start = Math.Max(0, at - before);
            int end = Math.Min(Math.Min(text.Length, limit), start + width);
            if (start >= end) return "";
            if (Char.IsLowSurrogate(text[start])) start++;
            if (end > start && Char.IsHighSurrogate(text[end - 1])) end--;
            return text.Substring(start, end - start).Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ').Trim() +
                (end < Math.Min(text.Length, limit) ? "…" : "");
        }

        internal string Describe(string fragment)
        {
            string body = Preview;
            if (!String.IsNullOrEmpty(fragment))
            {
                string slug = TextUtil.Slugify(fragment);
                foreach (var heading in Headings)
                    if (String.Equals(heading.Id, fragment, StringComparison.OrdinalIgnoreCase) || heading.Id == slug)
                    {
                        body = Content == null ? heading.Text : Excerpt(Content, heading.Offset, 240);
                        break;
                    }
            }
            return Relative + (String.IsNullOrEmpty(body) ? "" : "\n\n" + body);
        }

        // Keep lightweight heading and link records. Never retain the block tree, which can be
        // many times larger than the original source. This pass uses the reader's real parser.
        internal void Load(CancellationToken cancel, ref int charsLeft, ref int recordsLeft, string root, int metadataBudget)
        {
            if (Bytes > LibraryFiles.MaxBytes) return;
            string text = LibraryFiles.ReadText(FullPath, cancel, root);
            if (text == null) return;
            text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            HasText = true;
            if (charsLeft >= text.Length) { Content = text; charsLeft -= text.Length; }
            if (metadataBudget < 500) { Partial = true; return; }
            Preview = Excerpt(text, 0, 240);
            MetadataChars = Preview.Length;
            var offsets = new List<int> { 0 };
            int last = 0;
            while (last < text.Length)
            {
                if ((offsets.Count & 255) == 0) cancel.ThrowIfCancellationRequested();
                int end = text.IndexOf('\n', last);
                if (end < 0) end = text.Length;
                if (end - last > 65536 || offsets.Count > 50000 || recordsLeft <= 0) { Partial = true; return; }
                last = end + 1;
                if (last < text.Length) offsets.Add(last);
            }

            cancel.ThrowIfCancellationRequested();
            MarkdownDocument parsed = MarkdownParser.Parse(text);
            cancel.ThrowIfCancellationRequested();
            Title = Excerpt(parsed.FirstHeadingText(), 0, 256);
            MetadataChars += Title.Length;
            int budget = Math.Min(recordsLeft, 4096);
            foreach (HeadingInfo heading in parsed.Headings)
            {
                if (Headings.Count == budget || MetadataChars + 1026 > metadataBudget) { Partial = true; break; }
                int line = heading.SourceLine;
                var item = new LibraryHeading { Text = Excerpt(heading.Text, 0, 512),
                    Id = Excerpt(heading.Id, 0, 512), Line = line, Offset = line < offsets.Count ? offsets[line] : 0 };
                MetadataChars += item.Text.Length + item.Id.Length;
                Headings.Add(item);
            }
            budget -= Headings.Count;
            if (text.IndexOf('[') >= 0)
            {
                var collector = new LinkCollector(this, text, offsets, budget, metadataBudget);
                collector.Visit(parsed.Blocks);
                foreach (var note in parsed.UsedFootnotes) collector.Visit(note.Blocks);
            }
            CollectLibraryMetadata(parsed, text, offsets, metadataBudget, recordsLeft, cancel);
            recordsLeft -= RecordCount;
        }

        private sealed class LinkCollector
        {
            private readonly LibraryDocument document;
            private readonly string text;
            private readonly List<int> offsets;
            private readonly int limit, metadataBudget;
            private int line, cursor, lineStart;

            internal LinkCollector(LibraryDocument document, string text, List<int> offsets, int limit, int metadataBudget)
            {
                this.document = document;
                this.text = text;
                this.offsets = offsets;
                this.limit = limit;
                this.metadataBudget = metadataBudget;
            }

            internal void Visit(List<Block> blocks)
            {
                foreach (Block block in blocks)
                {
                    if (document.Outgoing.Count >= limit) { document.Partial = true; return; }
                    line = block.SourceLine;
                    cursor = lineStart = 0;
                    Collect(block.Inlines, block.RawText);
                    if (block.HeaderCells != null)
                        foreach (var cell in block.HeaderCells) Collect(cell, null);
                    if (block.Rows != null)
                    {
                        ++line; // skip the delimiter row
                        foreach (var row in block.Rows)
                        {
                            ++line;
                            cursor = 0;
                            foreach (var cell in row) Collect(cell, null);
                        }
                    }
                    if (block.Children.Count != 0) Visit(block.Children);
                }
            }

            private void Collect(List<Inline> items, string raw)
            {
                if (items == null) return;
                foreach (Inline item in items)
                {
                    if (document.Outgoing.Count >= limit) { document.Partial = true; return; }
                    if (item.Kind != InlineKind.Link)
                    {
                        if (item.Children != null) Collect(item.Children, raw);
                        continue;
                    }
                    string target = item.WikiTarget ?? item.Href;
                    if (item.LinkOffset < 0 || String.IsNullOrWhiteSpace(target) || target.Length > 1024 ||
                        target.IndexOf(':') >= 0 && item.WikiTarget == null) continue;
                    // RawText may span multiple lines, including CJK lines without a SoftBreak.
                    if (raw != null)
                        while (cursor < item.LinkOffset && cursor < raw.Length)
                            if (raw[cursor++] == '\n') { ++line; lineStart = cursor; }
                    if (line < 0 || line >= offsets.Count) continue;
                    int start = offsets[line], end = line + 1 < offsets.Count ? offsets[line + 1] - 1 : text.Length;
                    int at = Math.Min(end, start + Math.Max(0, item.LinkOffset - lineStart));
                    if (raw == null)
                    {
                        string needle = item.WikiTarget != null ? "[[" + target : "](" + target;
                        int pos = Math.Min(start + cursor, end);
                        int cell = text.IndexOf(needle, pos, end - pos, StringComparison.Ordinal);
                        if (cell < 0) cell = text.IndexOf(target, pos, end - pos, StringComparison.Ordinal);
                        if (cell >= 0) { at = cell; cursor = cell - start + target.Length; }
                    }
                    string context = Excerpt(text, Math.Max(start + 24, at), 115, 24, end);
                    if (document.MetadataChars + target.Length + context.Length > metadataBudget) { document.Partial = true; return; }
                    document.MetadataChars += target.Length + context.Length;
                    document.Outgoing.Add(new LibraryReference { Target = target, Wiki = item.WikiTarget != null, Line = line, Context = context });
                }
            }
        }
    }
}
