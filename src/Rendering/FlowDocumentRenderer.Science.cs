using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using CodexMarkdownReader.Markdown;
using MdBlock = CodexMarkdownReader.Markdown.Block;

namespace CodexMarkdownReader.Rendering
{
    public sealed partial class FlowDocumentRenderer
    {
        private MdBlock formulaBlock;
        private int formulaLine, formulaScan, formulaColumn;
        private int linkDepth;

        private void RegisterFormula(FormulaInfo info, FrameworkElement visual, TextElement container, int offset)
        {
            info.Visual = visual;
            info.Container = container;
            container.Tag = info;
            string raw = formulaBlock.RawText;
            if (!info.Display && formulaBlock.Kind == BlockKind.Table)
            {
                int row = formulaLine - formulaBlock.SourceLine - 2;
                info.RawCells = row < 0 ? formulaBlock.RawHeader : formulaBlock.RawRows == null ? null : formulaBlock.RawRows[row];
                info.Column = formulaColumn;
                info.Offset = offset;
            }
            if (!info.Display && raw != null)
            {
                // Read each line of a long paragraph at most once.
                if (offset >= formulaScan && offset < raw.Length)
                {
                    for (; formulaScan < offset; formulaScan++) if (raw[formulaScan] == '\n') formulaLine++;
                    info.RawBlock = raw;
                    info.Offset = offset;
                    formulaScan++;
                }
            }
            info.Line = formulaLine;
            info.EndLine = info.Display ? formulaBlock.SourceEndLine : info.Line;
            if (info.RawBlock != null)
            {
                int end = Math.Min(info.RawBlock.Length, info.Offset + info.SourceLength);
                for (int i = info.Offset; i < end; i++) if (info.RawBlock[i] == '\n') info.EndLine++;
            }
            else if (!info.Display) foreach (char c in info.Source) if (c == '\n') info.EndLine++;
            result.Formulas.Add(info);
        }

        private System.Windows.Documents.Inline RenderScienceText(string text)
        {
            if (linkDepth != 0 || !result.Citations.MayContainReference(text)) return new Run(text);
            Span span = null;
            int position = 0;
            foreach (ReferenceToken token in result.Citations.Read(text, !options.PrintMode))
            {
                if (span == null) span = new Span();
                if (token.Start > position) span.Inlines.Add(new Run(text.Substring(position, token.Start - position)));
                if (token.Doi != null) span.Inlines.Add(RenderDoi(token.Doi));
                else if (token.Reference != null)
                {
                    var link = CreateHyperlink(new LinkTarget { Kind = LinkKind.Anchor, Fragment = token.Reference.Anchor }, token.Text);
                    link.Inlines.Add(new Run(token.Text));
                    link.ToolTip = token.Reference.Preview;
                    span.Inlines.Add(link);
                    result.Anchors[token.Origin] = link;
                }
                else
                {
                    var missing = new Run(token.Text);
                    if (options.Bibliography != null)
                    {
                        missing.Foreground = palette["AlertWarning"];
                        missing.ToolTip = "当前文献库中找不到这个引用键";
                    }
                    if (token.Origin != null) result.Anchors[token.Origin] = missing;
                    span.Inlines.Add(missing);
                }
                position = token.Start + token.Length;
            }
            if (span == null) return new Run(text);
            if (position < text.Length) span.Inlines.Add(new Run(text.Substring(position)));
            return span;
        }

        private Hyperlink RenderDoi(string doi, bool full = false)
        {
            var target = LinkPolicy.Resolve(DoiReference.Url(doi), null);
            var link = CreateHyperlink(target, "打开 DOI " + doi);
            link.Inlines.Add(new Run(full ? DoiReference.Url(doi) : doi));
            return link;
        }

        private Hyperlink CitationBacklink(CitationReference entry, int occurrence, string label)
        {
            string tip = occurrence == 1 ? "返回首次引用" : "返回第 " + occurrence + " 处引用";
            var link = CreateHyperlink(new LinkTarget { Kind = LinkKind.Anchor, Fragment = entry.OriginAt(occurrence) }, tip);
            link.ToolTip = tip;
            link.Inlines.Add(new Run(label));
            return link;
        }

        private void AddBibliography(BlockCollection blocks)
        {
            if (result.Citations.Used.Count == 0) return;
            var heading = new Paragraph(new Run("参考文献")) {
                Margin = new Thickness(0, 14, 0, 10), FontWeight = FontWeights.SemiBold,
                FontSize = options.FontSize * 1.22, KeepWithNext = true
            };
            blocks.Add(heading);
            bool apa = result.Citations.Style == CitationStyle.Apa;
            foreach (CitationReference entry in result.Citations.References())
            {
                var line = new Paragraph { Margin = new Thickness(0, 0, 0, 8), FontSize = Math.Max(12, options.FontSize - 1) };
                result.Anchors[entry.Anchor] = line;
                if (!options.PrintMode) line.Inlines.Add(CitationBacklink(entry, 1, apa ? "↩" : entry.NumberLabel));
                else if (!apa) line.Inlines.Add(new Run(entry.NumberLabel));
                line.Inlines.Add(new Run((apa && options.PrintMode ? "" : " ") + entry.Description));
                if (entry.Entry.Doi != null)
                {
                    line.Inlines.Add(new Run(apa ? " " : "  DOI "));
                    line.Inlines.Add(RenderDoi(entry.Entry.Doi, apa));
                }
                if (!options.PrintMode)
                {
                    for (int n = 2; n <= entry.Occurrences; n++)
                    {
                        line.Inlines.Add(new Run("  "));
                        line.Inlines.Add(CitationBacklink(entry, n, "↩" + n));
                    }
                }
                blocks.Add(line);
            }
        }
    }
}
