using System;
using System.Collections.Generic;
using System.Windows.Documents;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using Inline = System.Windows.Documents.Inline;
using MdBlock = CodexMarkdownReader.Markdown.Block;
using MdInline = CodexMarkdownReader.Markdown.Inline;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private PreviewRenderOptions activePreviewOptions;
        private static readonly char[] PatchBreaks = { '\r', '\n' };

        private bool CanPatchPreview
        {
            get
            {
                return viewMode != ViewMode.Source && !hiddenStyleDirty && activePreviewOptions != null &&
                    activePreviewOptions.Bibliography == CurrentBibliography &&
                    lastMarkdown != null && lastRender != null && lastRender.Markdown == lastMarkdown &&
                    lastMarkdownText != null && lastRender.Document == preview.Document &&
                    lastMarkdownText.Length >= 2048 && lastMarkdown.Blocks.Count >= 20;
            }
        }

        // Only one logical line may have changed, even when several editor notifications
        // were coalesced. Prove the rest is identical without relying on the caret, a hash,
        // TextBox wrapping or a search for the (possibly repeated) paragraph's text.
        private int ChangedParagraph(string before, string fresh)
        {
            int diff = 0, stop = Math.Min(before.Length, fresh.Length);
            while (diff < stop && before[diff] == fresh[diff]) diff++;
            int line = LogicalLineOf(diff);
            int start = LogicalLineStart(line), end = LogicalLineEnd(line);
            int oldEnd = before.Length - (fresh.Length - end);
            if (end < diff || oldEnd < diff || end <= start || oldEnd <= start ||
                before.IndexOfAny(PatchBreaks, start, oldEnd - start) >= 0 ||
                String.CompareOrdinal(before, oldEnd, fresh, end, fresh.Length - end) != 0) return -1;

            // A field or delimiter can turn a failed YAML candidate into a valid header.
            if (line < lastMarkdown.FrontMatterLines) return -1;
            if (lastMarkdown.FrontMatterLines == 0 && line < 512 && (before.StartsWith("---", StringComparison.Ordinal) ||
                before.StartsWith("\uFEFF---", StringComparison.Ordinal) ||
                fresh.StartsWith("---", StringComparison.Ordinal) ||
                fresh.StartsWith("\uFEFF---", StringComparison.Ordinal))) return -1;
            var blocks = lastMarkdown.Blocks;
            int low = 0, high = blocks.Count;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (blocks[mid].SourceLine <= line) low = mid + 1;
                else high = mid;
            }
            int index = low - 1;
            if (index < 0 || blocks[index].Kind != BlockKind.Paragraph || blocks[index].SourceEndLine < line) return -1;
            return index;
        }

        private bool IsPatchBoundary(int line, int neighbor, bool preceding)
        {
            if (line < 0 || preceding && line + 1 == lastMarkdown.FrontMatterLines) return true;
            int start = LogicalLineStart(line);
            if (start < 0 || start == LogicalLineEnd(line)) return true;
            int end = LogicalLineEnd(line);
            if (end - start <= 256 && TextUtil.IsBlank(source.Text.Substring(start, end - start))) return true;
            var blocks = lastMarkdown.Blocks;
            if (neighbor < 0 || neighbor >= blocks.Count) return false;
            MdBlock block = blocks[neighbor];
            if (line != (preceding ? block.SourceEndLine : block.SourceLine)) return false;
            if (block.Kind == BlockKind.MathBlock) return true;
            // Headings with a commented TeX expression can consume the next line.
            return block.Kind == BlockKind.Heading && (preceding ? block.RawText.IndexOf('%') < 0 :
                source.Text[start] == '#');
        }

        private static bool HasBlockDelimiter(string value)
        {
            return value.IndexOf('\uFEFF') >= 0 || value.Contains("<!--") || value.Contains("-->") ||
                value.Contains("$$") || value.Contains(@"\[") || value.Contains(@"\]");
        }

        private MdBlock ReparseParagraph(string before, string fresh, int index)
        {
            MdBlock block = lastMarkdown.Blocks[index];
            if (!IsPatchBoundary(block.SourceLine - 1, index - 1, true) ||
                !IsPatchBoundary(block.SourceEndLine + 1, index + 1, false)) return null;
            int start = LogicalLineStart(block.SourceLine), end = LogicalLineEnd(block.SourceEndLine);
            int oldEnd = before.Length - (fresh.Length - end);
            const int limit = 16384;
            if (start < 0 || end <= start || end - start > limit || oldEnd <= start || oldEnd - start > limit ||
                Char.IsWhiteSpace(before[start]) || Char.IsWhiteSpace(fresh[start])) return null;

            string value = fresh.Substring(start, end - start);
            if (HasBlockDelimiter(value) || HasBlockDelimiter(block.RawText) ||
                TexSource.MayDefineMacros(block.RawText) != TexSource.MayDefineMacros(value)) return null;
            // A failed display opener may scan across blank lines and into a later TeX
            // argument. Never change the result of that scan using a paragraph-only parse.
            for (int i = 0; i < index; i++)
            {
                var prior = lastMarkdown.Blocks[i];
                if (prior.Kind != BlockKind.Paragraph && prior.Kind != BlockKind.Heading && prior.Kind != BlockKind.Table) continue;
                string first = prior.Kind == BlockKind.Table ? prior.RawHeader[0] : prior.RawText;
                if (first.StartsWith("$$", StringComparison.Ordinal) || first.StartsWith(@"\[", StringComparison.Ordinal)) return null;
            }

            MarkdownDocument local = MarkdownParser.Parse(value);
            if (local.Blocks.Count != 1 || local.Footnotes.Count != 0 || local.References.Count != 0) return null;
            MdBlock next = local.Blocks[0];
            if (next.Kind != BlockKind.Paragraph || next.SourceLine != 0 ||
                next.SourceEndLine != block.SourceEndLine - block.SourceLine ||
                String.Equals(next.RawText, "[TOC]", StringComparison.OrdinalIgnoreCase)) return null;
            // Parsing footnotes would mutate document-wide numbering. A reference label
            // or a macro defined elsewhere must see the same context as on a full parse.
            if (lastMarkdown.Footnotes.Count != 0 && next.RawText.Contains("[^")) return null;
            if (local.MayDefineMathMacros != lastMarkdown.MayDefineMathMacros ||
                lastMarkdown.References.Count != 0 && next.RawText.Contains("["))
            {
                local.MayDefineMathMacros = lastMarkdown.MayDefineMathMacros;
                local.References = lastMarkdown.References;
                next.Inlines = new InlineParser(local).Parse(next.RawText);
            }
            next.SourceLine = block.SourceLine;
            next.SourceEndLine = block.SourceEndLine;
            return next;
        }

        private bool TryPatchParagraph()
        {
            if (!CanPatchPreview) return false;
            string fresh = source.Text, before = lastMarkdownText;
            try
            {
                if (fresh != before)
                {
                    int index = ChangedParagraph(before, fresh);
                    if (index < 0) return false;
                    MdBlock block = lastMarkdown.Blocks[index];
                    TextElement element;
                    if (!paragraphElements.TryGetValue(block.SourceLine, out element)) return false;
                    var paragraph = element as Paragraph;
                    if (paragraph == null || paragraph.Parent != lastRender.Document) return false;
                    MdBlock next = ReparseParagraph(before, fresh, index);
                    if (next == null) return false;
                    var edit = new ParagraphEdit(lastRender.Citations, block.RawText, next.RawText);
                    if (!edit.Match(block.Inlines, next.Inlines, paragraph.Inlines)) return false;
                    edit.Apply();
                    lastMarkdown.Blocks[index] = next;
                    lastMarkdownText = fresh;
                }
                // Undo before the timer fires can return to exactly the displayed text.
                previewStale = false;
                if (sourceSyntax != null) sourceSyntax.InvalidateVisual();
                PreviewChangedForFind();
                ReviewRendered(true);
                renderTimer.Interval = TimeSpan.FromMilliseconds(PatchDelayMs);
                return true;
            }
            catch (InvalidOperationException) { return false; }
            catch (ArgumentException) { return false; }
        }

        // Match the old AST, fresh AST and live inline tree in lockstep. Never look up a
        // formula by expression or a run by its text. Apply only after the whole paragraph
        // was validated, including any later link, citation or formula.
        private sealed class ParagraphEdit
        {
            private readonly CitationIndex citations;
            private readonly string before, after;
            private Action mutate;
            private int oldCursor, newCursor;
            private readonly List<KeyValuePair<FormulaInfo, int>> formulas = new List<KeyValuePair<FormulaInfo, int>>();

            internal ParagraphEdit(CitationIndex citations, string before, string after)
            {
                this.citations = citations;
                this.before = before;
                this.after = after;
            }

            private bool IsPlainText(string text)
            {
                if (!citations.MayContainReference(text)) return true;
                // A measurement such as 10.25 mL shares a DOI's prefix. Test it
                // against the renderer's own matcher, never its live number index.
                foreach (var token in new CitationIndex(null).Read(text, true)) return false;
                return true;
            }

            internal bool Match(List<MdInline> oldNodes, List<MdInline> newNodes, InlineCollection rendered, bool inLink = false)
            {
                if (oldNodes == null || newNodes == null) return false;
                var visual = rendered.FirstInline;
                int i = 0, j = 0;
                while (i < oldNodes.Count || j < newNodes.Count)
                {
                    MdInline a = i < oldNodes.Count ? oldNodes[i] : null;
                    MdInline b = j < newNodes.Count ? newNodes[j] : null;
                    if (a == null || b == null || a.Kind != b.Kind)
                    {
                        // Typing just before or after a formula/span can create or remove a
                        // text run. Only that one plain run may be inserted or removed.
                        if (mutate != null || inLink) return false;
                        if (b != null && b.Kind == InlineKind.Text && IsPlainText(b.Text))
                        {
                            var anchor = visual;
                            mutate = delegate
                            {
                                var run = new Run(b.Text);
                                if (anchor == null) rendered.Add(run);
                                else rendered.InsertBefore(anchor, run);
                            };
                            j++;
                            continue;
                        }
                        var removed = visual as Run;
                        if (a == null || a.Kind != InlineKind.Text || removed == null || removed.Text != a.Text) return false;
                        mutate = delegate { rendered.Remove(removed); };
                        i++;
                        visual = visual.NextInline;
                        continue;
                    }
                    if (visual == null || !MatchInline(a, b, visual, inLink)) return false;
                    visual = visual.NextInline;
                    i++; j++;
                }
                return visual == null;
            }

            private bool MatchInline(MdInline a, MdInline b, Inline visual, bool inLink)
            {
                switch (a.Kind)
                {
                    case InlineKind.Text:
                    case InlineKind.Code:
                        var run = visual as Run;
                        if (a.Text == b.Text)
                            return run != null ? run.Text == a.Text : a.Kind == InlineKind.Text &&
                                visual is Span && citations.MayContainReference(a.Text);
                        if (inLink || mutate != null || run == null || run.Text != a.Text ||
                            a.Kind == InlineKind.Text && !IsPlainText(b.Text)) return false;
                        mutate = delegate { run.Text = b.Text; };
                        return true;
                    case InlineKind.HardBreak: return visual is LineBreak;
                    case InlineKind.SoftBreak: return visual is Run && ((Run)visual).Text == " ";
                    case InlineKind.Math: return MatchMath(a, b, visual);
                    case InlineKind.Link:
                    case InlineKind.Emphasis:
                    case InlineKind.Strong:
                    case InlineKind.Strikethrough:
                    case InlineKind.Subscript:
                    case InlineKind.Superscript:
                    case InlineKind.Mark:
                        var span = visual as Span;
                        return span != null && a.Href == b.Href && a.WikiTarget == b.WikiTarget && a.Title == b.Title &&
                            Match(a.Children, b.Children, span.Inlines, inLink || a.Kind == InlineKind.Link);
                    default: return false;
                }
            }

            private bool MatchMath(MdInline a, MdInline b, Inline visual)
            {
                var info = visual.Tag as FormulaInfo;
                int left = a.MathSourceOffset, right = b.MathSourceOffset, length = a.MathSourceLength;
                if (info == null || info.Container != visual || info.Display || info.Source != a.Text ||
                    info.Offset != left || info.SourceLength != length || info.RawBlock != before ||
                    a.Text != b.Text || a.MathLabel != b.MathLabel || length != b.MathSourceLength ||
                    left < oldCursor || right < newCursor || length <= 0 ||
                    length > before.Length - left || length > after.Length - right ||
                    String.CompareOrdinal(before, left, after, right, length) != 0) return false;
                int breaks = 0;
                while (oldCursor < left) if (before[oldCursor++] == '\n') breaks++;
                while (newCursor < right) if (after[newCursor++] == '\n') breaks--;
                if (breaks != 0) return false;
                formulas.Add(new KeyValuePair<FormulaInfo, int>(info, right));
                return true;
            }

            internal void Apply()
            {
                if (mutate != null) mutate();
                foreach (var pair in formulas)
                {
                    pair.Key.RawBlock = after;
                    pair.Key.Offset = pair.Value;
                }
            }
        }
    }
}
