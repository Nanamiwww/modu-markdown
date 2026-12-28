using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CodexMarkdownReader.Markdown
{
    /// <summary>
    /// A pragmatic CommonMark / GitHub Flavored Markdown parser. Container blocks
    /// (block quotes, list items, footnotes) collect their lines and are parsed
    /// recursively, which keeps nesting, numbering and continuation lines intact.
    /// </summary>
    public sealed class MarkdownParser
    {
        private const int MaxDepth = 24;
        // Container parsers see expanded structural indentation. The verbatim slice and
        // its source column travel together so nested tab stops and copied code both survive.
        private struct SourceLine
        {
            private readonly string raw;
            private readonly int column;
            private readonly int sourceEnd;
            public readonly string Text;
            // A task marker begins after all structural indentation, including partial tabs.
            public int SourceStart { get { return sourceEnd - raw.Length; } }

            public SourceLine(string raw, int column, int sourceEnd)
            {
                this.raw = raw;
                this.column = column;
                this.sourceEnd = sourceEnd;
                Text = TextUtil.ExpandLeadingTabs(raw, column);
            }

            public int ColumnsThrough(int characters)
            {
                int end = column;
                for (int i = 0; i < characters; i++)
                    end += Text[i] == '\t' ? 4 - end % 4 : 1;
                return end - column;
            }

            public SourceLine AfterCharacters(int count) { return AfterColumns(ColumnsThrough(count)); }

            public SourceLine AfterColumns(int count)
            {
                return count == 0 ? this : new SourceLine(Suffix(count), column + count, sourceEnd);
            }

            public string CodeWithoutIndent(int indent)
            {
                return Suffix(Math.Min(indent, TextUtil.LeadingSpaces(Text)));
            }

            private string Suffix(int count)
            {
                if (count == 0) return raw;
                int target = column + count, end = column, index = 0;
                while (index < raw.Length && end < target)
                    end += raw[index++] == '\t' ? 4 - end % 4 : 1;
                string suffix = raw.Substring(index);
                // Only a tab straddling a structural boundary is partially expanded.
                return end > target ? new string(' ', end - target) + suffix : suffix;
            }
        }

        private static readonly Regex FenceOpen = new Regex(@"^(`{3,}|~{3,})(.*)$", RegexOptions.Compiled);
        private static readonly Regex AtxHeading = new Regex(@"^(#{1,6})(?:[ \t]+(.*))?$", RegexOptions.Compiled);

        private static string TrimHeading(string text)
        {
            int end = text.Length;
            while (end > 0 && (text[end - 1] == ' ' || text[end - 1] == '\t')) end--;
            int start = end;
            while (start > 0 && text[start - 1] == '#') start--;
            if (start < end && (start == 0 || text[start-1] == ' ' || text[start-1] == '\t')) end = start;
            return text.Substring(0, end).Trim();
        }
        private static readonly Regex ThematicBreak = new Regex(@"^((\*[ \t]*){3,}|(-[ \t]*){3,}|(_[ \t]*){3,})$", RegexOptions.Compiled);
        private static readonly Regex SetextUnderline = new Regex(@"^ {0,3}(=+|-+)[ \t]*$", RegexOptions.Compiled);
        private static readonly Regex DelimiterCell = new Regex(@"^:?-+:?$", RegexOptions.Compiled);
        private static readonly Regex ReferenceDefinition = new Regex(@"^ {0,3}\[((?:[^\]\\]|\\.){1,999})\]:[ \t]*(<[^<>\n]*>|\S+)(?:[ \t]+(""[^""]*""|'[^']*'|\([^()]*\)))?[ \t]*$", RegexOptions.Compiled);
        private static readonly Regex FootnoteDefinitionStart = new Regex(@"^ {0,3}\[\^([^\]\s]+)\]:[ \t]?(.*)$", RegexOptions.Compiled);
        private static readonly Regex AlertMarker = new Regex(@"^\s*\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex TaskMarker = new Regex(@"^\[([ xX])\](?:[ \t]+|$)", RegexOptions.Compiled);

        private readonly MarkdownDocument document;
        private HashSet<string> mergeFootnotes;
        private long mathScanWork, mathProbeWork;
        private readonly Dictionary<string, int> nextHeadingSuffix = new Dictionary<string, int>(StringComparer.Ordinal);

        private MarkdownParser(MarkdownDocument document)
        {
            this.document = document;
        }

        public static MarkdownDocument Parse(string markdown)
        {
            return ParseDocument(markdown, false);
        }

        // A merge emits Markdown source, including definitions and cells that are
        // absent from a rendered preview. Its link checks must inspect those too.
        internal static MarkdownDocument ParseForMerge(string markdown)
        {
            return ParseDocument(markdown, true);
        }

        private static MarkdownDocument ParseDocument(string markdown, bool merge)
        {
            MarkdownDocument document = new MarkdownDocument();
            string normalized = (markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            document.MayDefineMathMacros = TexSource.MayDefineMacros(normalized);
            if (normalized.Length > 0 && normalized[0] == '﻿') normalized = normalized.Substring(1);
            string[] raw = normalized.Split('\n');
            List<SourceLine> lines = new List<SourceLine>(raw.Length);
            List<int> numbers = new List<int>(raw.Length);
            document.FrontMatterLines = FrontMatterEnd(raw);
            for (int i = document.FrontMatterLines; i < raw.Length; i++)
            {
                int bom = i == 0 && !String.IsNullOrEmpty(markdown) && markdown[0] == '\uFEFF' ? 1 : 0;
                lines.Add(new SourceLine(raw[i], 0, raw[i].Length + bom));
                numbers.Add(i);
            }
            MarkdownParser parser = new MarkdownParser(document);
            if (merge) parser.mergeFootnotes = new HashSet<string>(StringComparer.Ordinal);
            parser.mathScanWork = parser.mathProbeWork = 16L * normalized.Length + 65536;
            document.Blocks = parser.ParseBlocks(lines, numbers, 0);
            parser.ParseInlines();
            return document;
        }

        // Recognise a closed YAML header only at the start, keeping all source line numbers intact.
        private static int FrontMatterEnd(string[] raw)
        {
            if (raw.Length < 3 || raw[0].TrimEnd() != "---") return 0;
            bool key = false;
            for (int i = 1; i < Math.Min(512, raw.Length); i++)
            {
                string line = raw[i].TrimEnd();
                if (line == "---" || line == "...") return key ? i + 1 : 0;
                if (line.Length == 0 || line[0] == '#' || Char.IsWhiteSpace(line[0]) || line.StartsWith("- ")) continue;
                if (!Regex.IsMatch(line, @"^[\p{L}_][\p{L}\p{N}_.-]*:(\s|$)")) return 0;
                key = true;
            }
            return 0;
        }

        // ------------------------------------------------------------------ blocks

        private List<Block> ParseBlocks(List<SourceLine> lines, List<int> numbers, int depth)
        {
            List<Block> result = new List<Block>();
            int i = 0;
            while (i < lines.Count)
            {
                string line = lines[i].Text;
                if (TextUtil.IsBlank(line)) { i++; continue; }
                if (depth > MaxDepth) { i = AddParagraph(result, lines, numbers, i); continue; }

                int indent = TextUtil.LeadingSpaces(line);
                if (indent >= 4) { i = AddIndentedCode(result, lines, numbers, i); continue; }
                string trimmed = line.Substring(indent);

                Match fence = FenceOpen.Match(trimmed);
                if (fence.Success && (fence.Groups[1].Value[0] == '~' || fence.Groups[2].Value.IndexOf('`') < 0))
                {
                    i = AddFence(result, lines, numbers, i, indent, fence);
                    continue;
                }

                if (IsMathStart(trimmed))
                {
                    int next = AddMathBlock(result, lines, numbers, i);
                    if (next > i) { i = next; continue; }
                }

                if (trimmed.StartsWith("<!--", StringComparison.Ordinal))
                {
                    int end = FindCommentEnd(lines, i);
                    if (end >= 0) { i = end + 1; continue; }
                }

                Match heading = AtxHeading.Match(trimmed);
                if (heading.Success)
                {
                    Block block = new Block(BlockKind.Heading, numbers[i]);
                    block.Level = heading.Groups[1].Value.Length;
                    string content = heading.Groups[2].Success ? heading.Groups[2].Value : "";
                    if (content.IndexOf('%') >= 0 && i + 1 < lines.Count)
                    {
                        int last = EndOfCommentedFormula(new StringBuilder(content), lines, i + 1);
                        if (last > i)
                        {
                            var joined = new StringBuilder(content);
                            while (i < last) joined.Append('\n').Append(lines[++i].Text.TrimStart());
                            block.SourceEndLine = numbers[i];
                            content = joined.ToString();
                        }
                    }
                    content = TrimHeading(content);
                    block.RawText = content;
                    result.Add(block);
                    i++;
                    continue;
                }

                if (ThematicBreak.IsMatch(trimmed))
                {
                    result.Add(new Block(BlockKind.ThematicBreak, numbers[i]));
                    i++;
                    continue;
                }

                if (trimmed.Length > 0 && trimmed[0] == '>')
                {
                    i = AddQuote(result, lines, numbers, i, depth);
                    continue;
                }

                ListMarker marker;
                if (TryParseListMarker(lines[i], out marker))
                {
                    i = AddList(result, lines, numbers, i, marker, depth);
                    continue;
                }

                if (IsTableStart(lines, i))
                {
                    i = AddTable(result, lines, numbers, i);
                    continue;
                }

                Match footnote = FootnoteDefinitionStart.Match(line);
                if (footnote.Success)
                {
                    i = AddFootnoteDefinition(lines, numbers, i, footnote, depth);
                    continue;
                }

                Match reference = ReferenceDefinition.Match(line);
                if (reference.Success)
                {
                    AddReference(reference);
                    i++;
                    continue;
                }

                i = AddParagraph(result, lines, numbers, i);
            }
            return result;
        }

        private int AddParagraph(List<Block> result, List<SourceLine> lines, List<int> numbers, int index)
        {
            StringBuilder text = new StringBuilder();
            int i = index;
            while (i < lines.Count)
            {
                string line = lines[i].Text;
                if (TextUtil.IsBlank(line)) break;
                if (i > index)
                {
                    if (SetextUnderline.IsMatch(line) && text.Length > 0)
                    {
                        Block heading = new Block(BlockKind.Heading, numbers[index]);
                        heading.SourceEndLine = numbers[i];
                        heading.Level = line.TrimStart()[0] == '=' ? 1 : 2;
                        heading.RawText = text.ToString().Trim();
                        result.Add(heading);
                        return i + 1;
                    }
                    if (CanInterruptParagraph(lines, i) && !ContinuesFormula(text, lines, i)) break;
                }
                if (text.Length > 0) text.Append('\n');
                text.Append(line.TrimStart());
                i++;
            }
            Block paragraph = new Block(BlockKind.Paragraph, numbers[index]);
            paragraph.SourceEndLine = numbers[Math.Max(index, i - 1)];
            paragraph.RawText = text.ToString().TrimEnd();
            if (paragraph.RawText.Length > 0) result.Add(paragraph);
            return Math.Max(i, index + 1);
        }

        // A plus or minus after a TeX comment is often the next term, not
        // a list. Only override a Markdown break for a complete math span.
        private bool ContinuesFormula(StringBuilder text, List<SourceLine> lines, int next)
        {
            string line = lines[next].Text.TrimStart();
            if (line.Length == 0 || "+-*>".IndexOf(line[0]) < 0) return false;
            return EndOfCommentedFormula(text, lines, next) >= next;
        }

        private int EndOfCommentedFormula(StringBuilder text, List<SourceLine> lines, int next)
        {
            if (mathProbeWork <= 0) return -1;
            const int limit = 4096;
            int window = Math.Min(text.Length, limit);
            mathProbeWork -= window;
            string before = text.ToString(text.Length - window, window);
            if (before.IndexOf('%') < 0 || (before.IndexOf('$') < 0 && before.IndexOf(@"\(", StringComparison.Ordinal) < 0)) return -1;
            var probe = new StringBuilder(before);
            for (int i = next; i < lines.Count && probe.Length - window < limit; i++)
            {
                string value = lines[i].Text;
                if (TextUtil.IsBlank(value)) break;
                int length = Math.Min(value.Length, window + limit - probe.Length);
                probe.Append('\n').Append(value, 0, length);
            }
            string sample = probe.ToString();
            mathProbeWork -= sample.Length;
            InlineParser parser = InlineParser.TableScanner(sample);
            for (int i = 0; i < window; i++)
            {
                if (sample[i] != '$' && sample[i] != '\\') continue;
                int span = parser.MathSpan(sample, i);
                if (span > 0)
                {
                    if (i + span > window && sample.IndexOf('%', i, window - i) >= 0)
                    {
                        int last = next - 1;
                        for (int p = window; p < i + span; p++) if (sample[p] == '\n') last++;
                        return last;
                    }
                    i += span - 1;
                }
                else if (sample[i] == '\\') i++;
            }
            return -1;
        }

        private bool CanInterruptParagraph(List<SourceLine> lines, int i)
        {
            string line = lines[i].Text;
            int indent = TextUtil.LeadingSpaces(line);
            if (indent >= 4) return false;
            string trimmed = line.Substring(indent);
            if (trimmed.Length == 0) return true;
            Match fence = FenceOpen.Match(trimmed);
            if (fence.Success && (fence.Groups[1].Value[0] == '~' || fence.Groups[2].Value.IndexOf('`') < 0)) return true;
            if (AtxHeading.IsMatch(trimmed)) return true;
            if (ThematicBreak.IsMatch(trimmed)) return true;
            if (trimmed[0] == '>') return true;
            if (IsMathStart(trimmed)) return true;
            ListMarker marker;
            if (TryParseListMarker(lines[i], out marker) && !marker.Empty && (!marker.Ordered || marker.Number == 1)) return true;
            if (IsTableStart(lines, i)) return true;
            if (FootnoteDefinitionStart.IsMatch(line)) return true;
            return false;
        }

        /// <summary>Used for lazy continuation lines: any recognizable block start ends the lazy text.</summary>
        private bool StartsBlock(List<SourceLine> lines, int i)
        {
            if (CanInterruptParagraph(lines, i)) return true;
            ListMarker marker;
            return TryParseListMarker(lines[i], out marker);
        }

        private int AddIndentedCode(List<Block> result, List<SourceLine> lines, List<int> numbers, int index)
        {
            List<string> content = new List<string>();
            int i = index;
            int lastContent = index;
            while (i < lines.Count && (TextUtil.IsBlank(lines[i].Text) || TextUtil.LeadingSpaces(lines[i].Text) >= 4))
            {
                if (!TextUtil.IsBlank(lines[i].Text)) lastContent = i;
                i++;
            }
            for (int k = index; k <= lastContent; k++) content.Add(lines[k].CodeWithoutIndent(4));
            Block block = new Block(BlockKind.CodeBlock, numbers[index]);
            block.SourceEndLine = numbers[lastContent];
            block.Info = "";
            block.RawText = String.Join("\n", content.ToArray());
            result.Add(block);
            return lastContent + 1;
        }

        private int AddFence(List<Block> result, List<SourceLine> lines, List<int> numbers, int index, int indent, Match opener)
        {
            string marker = opener.Groups[1].Value;
            char markerChar = marker[0];
            string info = opener.Groups[2].Value.Trim();
            List<string> content = new List<string>();
            int i = index + 1;
            bool closed = false;
            while (i < lines.Count)
            {
                string line = lines[i].Text;
                int lineIndent = TextUtil.LeadingSpaces(line);
                if (lineIndent <= 3)
                {
                    string trimmed = line.Substring(lineIndent).TrimEnd();
                    int run = 0;
                    while (run < trimmed.Length && trimmed[run] == markerChar) run++;
                    if (run >= marker.Length && run == trimmed.Length) { closed = true; break; }
                }
                content.Add(lines[i].CodeWithoutIndent(indent));
                i++;
            }
            Block block = new Block(BlockKind.CodeBlock, numbers[index]);
            block.SourceEndLine = numbers[Math.Min(i, lines.Count - 1)];
            block.Info = info;
            block.RawText = String.Join("\n", content.ToArray());
            result.Add(block);
            return closed ? i + 1 : i;
        }

        private static bool IsMathStart(string trimmed)
        {
            return trimmed.StartsWith("$$", StringComparison.Ordinal) || trimmed.StartsWith("\\[", StringComparison.Ordinal);
        }

        private int AddMathBlock(List<Block> result, List<SourceLine> lines, List<int> numbers, int index)
        {
            string first = lines[index].Text.TrimStart();
            string opener = first.StartsWith("$$", StringComparison.Ordinal) ? "$$" : "\\[";
            string closer = opener == "$$" ? "$$" : "\\]";
            if (opener == "$$" && first.Substring(2).Trim().Length == 0 &&
                index + 1 < lines.Count && TextUtil.IsBlank(lines[index + 1].Text)) return index;
            ScanMemo memo = MemoFor(lines);
            if (index >= (opener == "$$" ? memo.NoDollarCloser : memo.NoBracketCloser)) return index;
            memo.PrepareMath(lines);
            int start = memo.LineStarts[index] + lines[index].Text.Length - first.Length + 2;
            int reusableFrom;
            int close = TexSource.FindBlockClose(memo.MathText, start, closer, out reusableFrom, ref mathScanWork);
            if (close < 0)
            {
                int next = Array.BinarySearch(memo.LineStarts, reusableFrom);
                next = Math.Max(index + 1, next < 0 ? ~next : next);
                if (opener == "$$") memo.NoDollarCloser = Math.Min(memo.NoDollarCloser, next);
                else memo.NoBracketCloser = Math.Min(memo.NoBracketCloser, next);
                return index;
            }
            string source = memo.MathText.Substring(start, close - start).Trim();
            if (source.Length == 0) return index;
            int last = Array.BinarySearch(memo.LineStarts, close);
            if (last < 0) last = ~last - 1;
            Block block = new Block(BlockKind.MathBlock, numbers[index]);
            block.SourceEndLine = numbers[last];
            block.RawText = source;
            result.Add(block);
            return last + 1;
        }

        internal static int FindUnescaped(string value, string token, int start)
        {
            int index = Math.Max(0, start);
            while (index <= value.Length - token.Length)
            {
                index = value.IndexOf(token, index, StringComparison.Ordinal);
                if (index < 0) return -1;
                int slashes = 0;
                for (int i = index - 1; i >= 0 && value[i] == '\\'; i--) slashes++;
                if ((slashes & 1) == 0) return index;
                index += token.Length;
            }
            return -1;
        }

        private int FindCommentEnd(List<SourceLine> lines, int index)
        {
            int start = lines[index].Text.IndexOf("<!--", StringComparison.Ordinal) + 4;
            int end = lines[index].Text.IndexOf("-->", start, StringComparison.Ordinal);
            // Only hide the block if nothing but whitespace follows the comment.
            if (end >= 0) return lines[index].Text.Substring(end + 3).Trim().Length != 0 ? -1 : index;
            // The comment continues on the first later line containing "-->", unless the search reaches a blank line
            // more than 200 lines down first. Both lines come from tables built once per list of lines: searching
            // forward from every unclosed "<!--" took seconds for a few thousand of them.
            ScanMemo memo = MemoFor(lines);
            memo.PrepareComments(lines);
            int close = memo.NextCommentClose[index + 1];
            if (close < 0) return -1;
            int stop = memo.NextBlank[Math.Min(index + 201, lines.Count)];
            if (stop >= 0 && stop < close) return -1;
            end = lines[close].Text.IndexOf("-->", StringComparison.Ordinal);
            return lines[close].Text.Substring(end + 3).Trim().Length != 0 ? -1 : close;
        }

        /// <summary>
        /// Remembers, per list of lines, what forward searches for closing markers found, so an unclosed opener does
        /// not search to the end again for every later opener.
        /// </summary>
        private sealed class ScanMemo
        {
            /// <summary>From this line on, no line closes a $$ (or \[) block.</summary>
            public int NoDollarCloser = Int32.MaxValue;
            public int NoBracketCloser = Int32.MaxValue;
            /// <summary>For each line: the first line at or after it that contains "-->" / that is blank (-1: none).</summary>
            public int[] NextCommentClose, NextBlank;

            public string MathText;
            public int[] LineStarts;

            public void PrepareMath(List<SourceLine> lines)
            {
                if (MathText != null) return;
                var text = new StringBuilder();
                LineStarts = new int[lines.Count];
                for (int i = 0; i < lines.Count; i++)
                {
                    if (i > 0) text.Append('\n');
                    LineStarts[i] = text.Length;
                    text.Append(lines[i].Text);
                }
                MathText = text.ToString();
            }

            public void PrepareComments(List<SourceLine> lines)
            {
                if (NextCommentClose != null) return;
                int count = lines.Count;
                NextCommentClose = new int[count + 1];
                NextBlank = new int[count + 1];
                NextCommentClose[count] = -1;
                NextBlank[count] = -1;
                for (int i = count - 1; i >= 0; i--)
                {
                    NextCommentClose[i] = lines[i].Text.IndexOf("-->", StringComparison.Ordinal) >= 0 ? i : NextCommentClose[i + 1];
                    NextBlank[i] = TextUtil.IsBlank(lines[i].Text) ? i : NextBlank[i + 1];
                }
            }
        }

        private readonly Dictionary<List<SourceLine>, ScanMemo> scanMemos = new Dictionary<List<SourceLine>, ScanMemo>();

        private ScanMemo MemoFor(List<SourceLine> lines)
        {
            ScanMemo memo;
            if (!scanMemos.TryGetValue(lines, out memo)) { memo = new ScanMemo(); scanMemos[lines] = memo; }
            return memo;
        }

        private int AddQuote(List<Block> result, List<SourceLine> lines, List<int> numbers, int index, int depth)
        {
            List<SourceLine> inner = new List<SourceLine>();
            List<int> innerNumbers = new List<int>();
            FenceCursor fence = new FenceCursor();
            int i = index;
            while (i < lines.Count)
            {
                string line = lines[i].Text;
                int indent = TextUtil.LeadingSpaces(line);
                if (indent <= 3 && indent < line.Length && line[indent] == '>')
                {
                    int prefix = indent + 1;
                    if (prefix < line.Length && (line[prefix] == ' ' || line[prefix] == '\t')) prefix++;
                    inner.Add(lines[i].AfterColumns(prefix));
                    innerNumbers.Add(numbers[i]);
                    i++;
                    continue;
                }
                if (TextUtil.IsBlank(line)) break;
                // Lazy continuation of a paragraph inside the quote.
                if (inner.Count > 0 && !TextUtil.IsBlank(inner[inner.Count - 1].Text) && !StartsBlock(lines, i) && !fence.IsOpen(inner))
                {
                    inner.Add(lines[i].AfterColumns(TextUtil.LeadingSpaces(line)));
                    innerNumbers.Add(numbers[i]);
                    i++;
                    continue;
                }
                break;
            }

            Block quote = new Block(BlockKind.Quote, numbers[index]);
            quote.SourceEndLine = numbers[i - 1];
            int firstContent = 0;
            while (firstContent < inner.Count && TextUtil.IsBlank(inner[firstContent].Text)) firstContent++;
            if (firstContent < inner.Count)
            {
                Match alert = AlertMarker.Match(inner[firstContent].Text);
                if (alert.Success)
                {
                    quote.AlertKind = alert.Groups[1].Value.ToUpperInvariant();
                    inner.RemoveAt(firstContent);
                    innerNumbers.RemoveAt(firstContent);
                }
            }
            quote.Children = ParseBlocks(inner, innerNumbers, depth + 1);
            result.Add(quote);
            return i;
        }

        // Each quote or list item is append-only. Consume each line at most once.
        private struct FenceCursor
        {
            private int scanned, width;
            private char marker;
            public bool IsOpen(List<SourceLine> lines)
            {
                while (scanned < lines.Count)
                {
                    string line = lines[scanned++].Text;
                    int start = TextUtil.LeadingSpaces(line);
                    if (start > 3 || start + 3 > line.Length) continue;
                    char ch = line[start];
                    if (ch != '`' && ch != '~') continue;
                    int end = start;
                    while (end < line.Length && line[end] == ch) end++;
                    if (end - start < 3) continue;
                    if (width == 0)
                    {
                        if (ch == '`' && line.IndexOf(ch, end) >= 0) continue;
                        marker = ch;
                        width = end - start;
                    }
                    else if (ch == marker && end - start >= width && String.IsNullOrWhiteSpace(line.Substring(end))) width = 0;
                }
                return width != 0;
            }
        }

        // ------------------------------------------------------------------ lists

        private struct ListMarker
        {
            public bool Ordered;
            public char Bullet;          // '-', '+', '*' or the ordered delimiter '.' / ')'
            public int Number;
            public int ContentIndent;    // columns to strip from continuation lines
            public bool Empty;
        }

        private static bool TryParseListMarker(SourceLine source, out ListMarker marker)
        {
            string line = source.Text;
            marker = new ListMarker();
            int indent = TextUtil.LeadingSpaces(line);
            if (indent > 3 || indent >= line.Length) return false;
            int p = indent;
            int markerLength;
            char c = line[p];
            if (c == '-' || c == '+' || c == '*')
            {
                marker.Ordered = false;
                marker.Bullet = c;
                markerLength = 1;
            }
            else if (c >= '0' && c <= '9')
            {
                int q = p;
                while (q < line.Length && q - p < 9 && line[q] >= '0' && line[q] <= '9') q++;
                if (q >= line.Length || (line[q] != '.' && line[q] != ')')) return false;
                int number;
                if (!Int32.TryParse(line.Substring(p, q - p), NumberStyles.None, CultureInfo.InvariantCulture, out number)) return false;
                marker.Ordered = true;
                marker.Number = number;
                marker.Bullet = line[q];
                markerLength = q - p + 1;
            }
            else return false;

            int after = p + markerLength;
            int end = after;
            while (end < line.Length && (line[end] == ' ' || line[end] == '\t')) end++;
            if (end == after && end < line.Length) return false;
            marker.Empty = end == line.Length;
            int padding = source.ColumnsThrough(end) - after;
            marker.ContentIndent = after + (marker.Empty || padding > 4 ? 1 : padding);
            return true;
        }

        private static bool SameListType(ListMarker a, ListMarker b)
        {
            return a.Ordered == b.Ordered && a.Bullet == b.Bullet;
        }

        private int AddList(List<Block> result, List<SourceLine> lines, List<int> numbers, int index, ListMarker first, int depth)
        {
            Block list = new Block(BlockKind.List, numbers[index]);
            list.Ordered = first.Ordered;
            list.Start = first.Ordered ? first.Number : 1;
            list.BulletChar = first.Bullet;
            list.Tight = true;

            int i = index;
            ListMarker marker = first;
            while (true)
            {
                FenceCursor fence = new FenceCursor();
                List<SourceLine> itemLines = new List<SourceLine>();
                List<int> itemNumbers = new List<int>();
                itemLines.Add(lines[i].AfterColumns(marker.ContentIndent));
                itemNumbers.Add(numbers[i]);
                int j = i + 1;
                bool previousBlank = marker.Empty;
                while (j < lines.Count)
                {
                    string line = lines[j].Text;
                    if (TextUtil.IsBlank(line))
                    {
                        // An empty list item may only be followed by indented content without a gap.
                        if (marker.Empty && itemLines.Count == 1) break;
                        itemLines.Add(lines[j].AfterColumns(marker.ContentIndent));
                        itemNumbers.Add(numbers[j]);
                        previousBlank = true;
                        j++;
                        continue;
                    }
                    int indent = TextUtil.LeadingSpaces(line);
                    if (indent >= marker.ContentIndent)
                    {
                        itemLines.Add(lines[j].AfterColumns(marker.ContentIndent));
                        itemNumbers.Add(numbers[j]);
                        previousBlank = false;
                        j++;
                        continue;
                    }
                    if (!previousBlank && !StartsBlock(lines, j) && !fence.IsOpen(itemLines))
                    {
                        itemLines.Add(lines[j].AfterColumns(TextUtil.LeadingSpaces(line)));
                        itemNumbers.Add(numbers[j]);
                        j++;
                        continue;
                    }
                    break;
                }

                int trailingBlank = 0;
                while (itemLines.Count > 1 && TextUtil.IsBlank(itemLines[itemLines.Count - 1].Text))
                {
                    itemLines.RemoveAt(itemLines.Count - 1);
                    itemNumbers.RemoveAt(itemNumbers.Count - 1);
                    trailingBlank++;
                }
                bool internalBlank = false;
                for (int k = 1; k < itemLines.Count; k++) if (TextUtil.IsBlank(itemLines[k].Text)) { internalBlank = true; break; }

                Block item = new Block(BlockKind.ListItem, numbers[i]);
                item.SourceEndLine = itemNumbers[itemNumbers.Count - 1];
                Match task = TaskMarker.Match(itemLines[0].Text);
                if (task.Success)
                {
                    item.IsTask = true;
                    item.TaskChecked = task.Groups[1].Value != " ";
                    item.TaskColumn = itemLines[0].SourceStart + 1;
                    itemLines[0] = itemLines[0].AfterCharacters(task.Length);
                }
                item.Children = ParseBlocks(itemLines, itemNumbers, depth + 1);
                if (internalBlank && item.Children.Count > 1 && HasBlankBetweenChildren(item, itemLines, itemNumbers)) list.Tight = false;
                list.Children.Add(item);
                list.SourceEndLine = item.SourceEndLine;

                ListMarker nextMarker;
                if (j < lines.Count && !TextUtil.IsBlank(lines[j].Text) && !IsThematicBreakLine(lines[j].Text) &&
                    TryParseListMarker(lines[j], out nextMarker) && SameListType(first, nextMarker))
                {
                    if (trailingBlank > 0) list.Tight = false;
                    i = j;
                    marker = nextMarker;
                    continue;
                }
                i = j;
                break;
            }
            result.Add(list);
            return i;
        }

        private static bool HasBlankBetweenChildren(Block item, List<SourceLine> itemLines, List<int> itemNumbers)
        {
            // Loose when a blank line separates two direct children (not a blank inside a code block).
            int k = 0;
            for (int c = 1; c < item.Children.Count; c++)
            {
                int previousEnd = item.Children[c - 1].SourceEndLine;
                int nextStart = item.Children[c].SourceLine;
                for (; k < itemNumbers.Count && itemNumbers[k] < nextStart; k++)
                {
                    int line = itemNumbers[k];
                    if (line > previousEnd && line < nextStart && TextUtil.IsBlank(itemLines[k].Text)) return true;
                }
            }
            return false;
        }

        private static bool IsThematicBreakLine(string line)
        {
            int indent = TextUtil.LeadingSpaces(line);
            return indent <= 3 && ThematicBreak.IsMatch(line.Substring(indent));
        }

        // ------------------------------------------------------------------ tables

        private static bool IsTableStart(List<SourceLine> lines, int i)
        {
            if (i + 1 >= lines.Count) return false;
            string header = lines[i].Text;
            if (header.IndexOf('|') < 0 || TextUtil.LeadingSpaces(header) > 3) return false;
            List<string> delimiter;
            if (!TryParseDelimiterRow(lines[i + 1].Text, out delimiter)) return false;
            List<string> cells = SplitTableRow(header);
            return cells.Count == delimiter.Count;
        }

        private static bool TryParseDelimiterRow(string line, out List<string> cells)
        {
            cells = null;
            if (TextUtil.LeadingSpaces(line) > 3) return false;
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.IndexOf('-') < 0) return false;
            if (trimmed.IndexOf('|') < 0 && !trimmed.Contains(":")) return false;
            List<string> parts = SplitTableRow(trimmed);
            foreach (string part in parts)
                if (!DelimiterCell.IsMatch(part.Trim())) return false;
            cells = parts;
            return parts.Count > 0;
        }

        internal static List<string> SplitTableRow(string line)
        {
            return SplitTableRowMapped(line, null);
        }

        // Build this map only on explicit source navigation. The actual splitter
        // knows which backslashes belong to the cell and which escape a pipe.
        internal static string TableSourceText(string line, out List<int> escapes)
        {
            escapes = new List<int>();
            if (line.IndexOf("\\|", StringComparison.Ordinal) < 0) return line;
            SplitTableRowMapped(line, escapes);
            if (escapes.Count == 0) return line;
            var text = new StringBuilder(line.Length);
            int start = 0;
            foreach (int slash in escapes)
            {
                text.Append(line, start, slash - start);
                start = slash + 1;
            }
            return text.Append(line, start, line.Length - start).ToString();
        }

        private static List<string> SplitTableRowMapped(string line, List<int> escapes)
        {
            string value = line.Trim();
            int sourceOffset = escapes == null ? 0 : line.Length - line.TrimStart().Length;
            if (value.StartsWith("|", StringComparison.Ordinal)) { value = value.Substring(1); sourceOffset++; }
            if (value.EndsWith("|", StringComparison.Ordinal))
            {
                int k = value.Length - 2;
                while (k >= 0 && value[k] == '\\') k--;
                if ((value.Length - 2 - k) % 2 == 0) value = value.Substring(0, value.Length - 1);
            }
            InlineParser scanner = null;
            List<string> result = new List<string>();
            StringBuilder cell = new StringBuilder();
            int codeRun = 0;
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                if (codeRun == 0 && (ch == '$' || (ch == '\\' && i + 1 < value.Length && value[i + 1] == '(')))
                {
                    if (scanner == null) scanner = InlineParser.TableScanner(value);
                    int span = scanner.MathSpan(value, i);
                    if (span > 0)
                    {
                        if (escapes != null)
                            for (int p = i; p + 1 < i + span; p++)
                                if (value[p] == '\\' && value[p + 1] == '|') escapes.Add(sourceOffset + p);
                        cell.Append(value.Substring(i, span).Replace("\\|", "|"));
                        i += span - 1;
                        continue;
                    }
                }
                if (ch == '\\' && i + 1 < value.Length && (value[i+1] == '\\' || value[i+1] == '$'))
                { cell.Append(ch).Append(value[++i]); continue; }
                if (ch == '\\' && i + 1 < value.Length && value[i + 1] == '|')
                {
                    if (escapes != null) escapes.Add(sourceOffset + i);
                    cell.Append('|'); i++; continue;
                }
                if (ch == '`')
                {
                    int run = 0;
                    while (i + run < value.Length && value[i + run] == '`') run++;
                    if (codeRun == 0) codeRun = run; else if (codeRun == run) codeRun = 0;
                    cell.Append('`', run);
                    i += run - 1;
                    continue;
                }
                if (ch == '|' && codeRun == 0) { result.Add(cell.ToString().Trim()); cell.Clear(); continue; }
                cell.Append(ch);
            }
            result.Add(cell.ToString().Trim());
            return result;
        }

        private int AddTable(List<Block> result, List<SourceLine> lines, List<int> numbers, int index)
        {
            List<string> delimiter;
            TryParseDelimiterRow(lines[index + 1].Text, out delimiter);
            Block table = new Block(BlockKind.Table, numbers[index]);
            table.Aligns = new List<TableAlign>();
            foreach (string cell in delimiter)
            {
                string d = cell.Trim();
                bool left = d.StartsWith(":", StringComparison.Ordinal), right = d.EndsWith(":", StringComparison.Ordinal);
                table.Aligns.Add(left && right ? TableAlign.Center : right ? TableAlign.Right : left ? TableAlign.Left : TableAlign.None);
            }
            table.RawHeader = SplitTableRow(lines[index].Text);
            table.RawRows = new List<List<string>>();
            int i = index + 2;
            while (i < lines.Count && !TextUtil.IsBlank(lines[i].Text) && lines[i].Text.IndexOf('|') >= 0 && !CanInterruptParagraphSimple(lines[i].Text))
            {
                table.RawRows.Add(SplitTableRow(lines[i].Text));
                i++;
            }
            table.SourceEndLine = numbers[i - 1];
            result.Add(table);
            return i;
        }

        private static bool CanInterruptParagraphSimple(string line)
        {
            int indent = TextUtil.LeadingSpaces(line);
            if (indent >= 4) return false;
            string trimmed = line.Substring(indent);
            return trimmed.StartsWith(">", StringComparison.Ordinal) || trimmed.StartsWith("```", StringComparison.Ordinal) ||
                   trimmed.StartsWith("~~~", StringComparison.Ordinal) || AtxHeading.IsMatch(trimmed);
        }

        // ------------------------------------------------------------------ references & footnotes

        private void AddReference(Match match)
        {
            string label = TextUtil.NormalizeReferenceLabel(match.Groups[1].Value);
            if (label.Length == 0 || document.References.ContainsKey(label)) return;
            string destination = match.Groups[2].Value;
            if (destination.StartsWith("<", StringComparison.Ordinal) && destination.EndsWith(">", StringComparison.Ordinal))
                destination = destination.Substring(1, destination.Length - 2);
            string title = match.Groups[3].Success ? match.Groups[3].Value : null;
            if (!String.IsNullOrEmpty(title) && title.Length >= 2) title = title.Substring(1, title.Length - 2);
            LinkReference reference = new LinkReference();
            reference.Destination = InlineParser.UnescapeString(destination);
            reference.Title = title == null ? null : InlineParser.UnescapeString(title);
            document.References[label] = reference;
        }

        private int AddFootnoteDefinition(List<SourceLine> lines, List<int> numbers, int index, Match start, int depth)
        {
            List<SourceLine> inner = new List<SourceLine>();
            List<int> innerNumbers = new List<int>();
            inner.Add(lines[index].AfterCharacters(start.Groups[2].Index));
            innerNumbers.Add(numbers[index]);
            int i = index + 1;
            bool previousBlank = false;
            while (i < lines.Count)
            {
                string line = lines[i].Text;
                if (TextUtil.IsBlank(line)) { inner.Add(lines[i].AfterColumns(4)); innerNumbers.Add(numbers[i]); previousBlank = true; i++; continue; }
                int indent = TextUtil.LeadingSpaces(line);
                if (indent >= 2) { inner.Add(lines[i].AfterColumns(Math.Min(indent, 4))); innerNumbers.Add(numbers[i]); previousBlank = false; i++; continue; }
                if (!previousBlank && !StartsBlock(lines, i)) { inner.Add(lines[i].AfterColumns(TextUtil.LeadingSpaces(line))); innerNumbers.Add(numbers[i]); i++; continue; }
                break;
            }
            while (inner.Count > 1 && TextUtil.IsBlank(inner[inner.Count - 1].Text)) { inner.RemoveAt(inner.Count - 1); innerNumbers.RemoveAt(innerNumbers.Count - 1); }
            string key = start.Groups[1].Value.ToUpperInvariant();
            if (mergeFootnotes != null && !mergeFootnotes.Add(key))
                throw new System.IO.IOException("第 " + (numbers[index] + 1) + " 行脚注标识重复，请先修改。");
            if (!document.Footnotes.ContainsKey(key))
            {
                FootnoteDefinition definition = new FootnoteDefinition();
                definition.Id = key;
                definition.Label = start.Groups[1].Value;
                definition.Blocks = ParseBlocks(inner, innerNumbers, depth + 1);
                document.Footnotes[key] = definition;
            }
            // Keep consuming trailing blank lines so the caller resumes cleanly.
            return i;
        }

        // ------------------------------------------------------------------ inline pass

        private void ParseInlines()
        {
            InlineParser inline = new InlineParser(document);
            HashSet<string> usedIds = new HashSet<string>(StringComparer.Ordinal);
            ParseInlines(document.Blocks, inline, usedIds, true);
            if (mergeFootnotes != null)
                foreach (var note in document.Footnotes.Values) ParseInlines(note.Blocks, inline, usedIds, false);
            else
                for (int i = 0; i < document.UsedFootnotes.Count; i++)
                    ParseInlines(document.UsedFootnotes[i].Blocks, inline, usedIds, false);
            foreach (FootnoteDefinition note in document.UsedFootnotes) note.AvoidHeadingCollisions(usedIds);
        }

        private void ParseInlines(List<Block> blocks, InlineParser inline, HashSet<string> usedIds, bool collectHeadings)
        {
            foreach (Block block in blocks)
            {
                switch (block.Kind)
                {
                    case BlockKind.Paragraph:
                        block.Inlines = inline.Parse(block.RawText);
                        break;
                    case BlockKind.Heading:
                        block.Inlines = inline.Parse(block.RawText);
                        if (collectHeadings)
                        {
                            string text = Inline.PlainText(block.Inlines).Trim();
                            string baseId = TextUtil.Slugify(text);
                            if (baseId.Length == 0) baseId = "section";
                            string id = baseId;
                            if (usedIds.Contains(id))
                            {
                                // Continue after the last suffix handed out for this name instead of counting from 1 every
                                // time (thousands of identical headings used to take seconds).
                                int suffix;
                                if (!nextHeadingSuffix.TryGetValue(baseId, out suffix)) suffix = 1;
                                do { id = baseId + "-" + (suffix++).ToString(CultureInfo.InvariantCulture); } while (usedIds.Contains(id));
                                nextHeadingSuffix[baseId] = suffix;
                            }
                            usedIds.Add(id);
                            block.Id = id;
                            HeadingInfo info = new HeadingInfo();
                            info.Level = block.Level;
                            info.Text = text;
                            info.Id = id;
                            info.SourceLine = block.SourceLine;
                            info.Block = block;
                            document.Headings.Add(info);
                        }
                        break;
                    case BlockKind.Table:
                        block.HeaderCells = new List<List<Inline>>();
                        foreach (string cell in block.RawHeader) block.HeaderCells.Add(inline.Parse(cell));
                        block.Rows = new List<List<List<Inline>>>();
                        foreach (List<string> row in block.RawRows)
                        {
                            List<List<Inline>> cells = new List<List<Inline>>();
                            int width = mergeFootnotes == null ? block.Aligns.Count : Math.Max(block.Aligns.Count, row.Count);
                            for (int c = 0; c < width; c++) cells.Add(inline.Parse(c < row.Count ? row[c] : ""));
                            block.Rows.Add(cells);
                        }
                        break;
                    case BlockKind.List:
                    case BlockKind.ListItem:
                    case BlockKind.Quote:
                        ParseInlines(block.Children, inline, usedIds, collectHeadings);
                        break;
                }
            }
        }
    }
}
