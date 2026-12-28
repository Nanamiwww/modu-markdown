using System;
using System.Collections.Generic;
using CodexMarkdownReader.Markdown;

namespace CodexMarkdownReader.Rendering
{
    public sealed partial class HtmlExporter
    {
        internal Bibliography Bibliography;
        private CitationIndex citations;
        private int literalDepth;
        private int formulaSvg, formulaPng, formulaOther, formulaSource, formulaOmitted;
        public int FormulaFallbackCount { get { return formulaSource + formulaOmitted; } }
        public int MissingCitationCount { get { return citations == null ? 0 : citations.Missing.Count; } }
        public int ReferenceCount { get { return citations == null ? 0 : citations.Used.Count; } }

        public string FormulaSummary
        {
            get
            {
                int total = formulaSvg + formulaPng + formulaOther + FormulaFallbackCount;
                if (total == 0) return "";
                var parts = new List<string>();
                if (formulaSvg > 0) parts.Add("SVG " + formulaSvg);
                if (formulaPng > 0) parts.Add("PNG " + formulaPng);
                if (formulaOther > 0) parts.Add("其他图片 " + formulaOther);
                if (formulaSource > 0) parts.Add("显示原文 " + formulaSource);
                if (formulaOmitted > 0) parts.Add("省略源码 " + formulaOmitted);
                return "公式 " + total + " 处（" + String.Join("，", parts.ToArray()) + "）";
            }
        }

        private void ResetScience()
        {
            citations = new CitationIndex(Bibliography);
            formulaSvg = formulaPng = formulaOther = formulaSource = formulaOmitted = literalDepth = 0;
        }

        // Count the emitted content, not render attempts: cache hits are occurrences and the
        // vector engine can return PNG. A missing image may emit sanitized source or a notice.
        private void CountFormula(MathImage image, string shared)
        {
            if (image == null || String.IsNullOrEmpty(image.DataUri))
            {
                if (shared == null) formulaOmitted++;
                else formulaSource++;
            }
            else if (image.DataUri.StartsWith("data:image/svg+xml", StringComparison.OrdinalIgnoreCase)) formulaSvg++;
            else if (image.DataUri.StartsWith("data:image/png", StringComparison.OrdinalIgnoreCase)) formulaPng++;
            else formulaOther++;
        }

        private void WriteLinkBody(Inline inline)
        {
            literalDepth++;
            try { WriteInlines(inline.Children); }
            finally { literalDepth--; }
        }

        private void WriteScienceText(string text)
        {
            if (literalDepth != 0 || !citations.MayContainReference(text)) { html.Append(TextUtil.HtmlEncode(text)); return; }
            int position = 0;
            foreach (ReferenceToken token in citations.Read(text))
            {
                html.Append(TextUtil.HtmlEncode(text.Substring(position, token.Start - position)));
                if (token.Doi != null) WriteDoi(token.Doi);
                else if (token.Reference == null)
                    html.Append("<span class=\"citation-missing\">").Append(TextUtil.HtmlEncode(token.Text)).Append("</span>");
                else
                {
                    html.Append("<a class=\"citation\" href=\"#").Append(token.Reference.Anchor)
                        .Append("\" id=\"").Append(token.Origin).Append("\" title=\"")
                        .Append(TextUtil.HtmlEncode(token.Reference.Preview)).Append("\">")
                        .Append(TextUtil.HtmlEncode(token.Text)).Append("</a>");
                }
                position = token.Start + token.Length;
            }
            html.Append(TextUtil.HtmlEncode(text.Substring(position)));
        }

        private void WriteDoi(string doi, bool full = false)
        {
            if (!AllowWeb) { html.Append(TextUtil.HtmlEncode(doi)); return; }
            html.Append("<a href=\"").Append(TextUtil.HtmlEncode(DoiReference.Url(doi)))
                .Append("\" rel=\"noopener noreferrer\">").Append(TextUtil.HtmlEncode(full ? DoiReference.Url(doi) : doi)).Append("</a>");
        }

        private void WriteBibliography()
        {
            if (citations.Used.Count == 0) return;
            html.Append("<section class=\"bibliography\"><h2>").Append(English ? "References" : "参考文献").Append("</h2>\n");
            bool apa = citations.Style == CitationStyle.Apa;
            foreach (CitationReference entry in citations.References())
            {
                html.Append("<p id=\"").Append(entry.Anchor).Append("\"><a href=\"#").Append(entry.Origin)
                    .Append("\" title=\"").Append(English ? "Back to first citation" : "返回首次引用").Append("\">")
                    .Append(apa ? "↩" : entry.NumberLabel).Append("</a> ").Append(TextUtil.HtmlEncode(entry.Description));
                if (entry.Entry.Doi != null) { html.Append(apa ? " " : " DOI "); WriteDoi(entry.Entry.Doi, apa); }
                for (int n = 2; n <= entry.Occurrences; n++)
                {
                    html.Append(" <a href=\"#").Append(entry.OriginAt(n)).Append("\" title=\"")
                        .Append(English ? "Back to citation " + n : "返回第 " + n + " 处引用").Append("\">↩").Append(n).Append("</a>");
                }
                html.Append("</p>\n");
            }
            html.Append("</section>\n");
        }
    }
}
