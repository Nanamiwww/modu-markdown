using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace CodexMarkdownReader.Rendering
{
    // One entry per visual, even when both the TeX source and the rendered text match a query.
    internal sealed class FormulaInfo
    {
        internal string Source, SharedText, SearchSource, Tag, Diagnosis;
        internal int Line, EndLine, SourceLength, Offset = -1;
        internal string RawBlock;
        internal IList<string> RawCells;
        internal int Column;
        internal FrameworkElement Visual;
        internal TextElement Container;
        internal bool Display, Fallback;
        internal List<KeyValuePair<string, string>> Labels;
        private string searchText;
        public override string ToString() { return Caption; }

        internal void Warn(string message)
        {
            if (String.IsNullOrEmpty(Diagnosis)) Diagnosis = message;
            else if (Diagnosis.Length < 1000) Diagnosis += " · " + message;
        }

        internal string Caption
        {
            get
            {
                string text = SharedText.Length > 150 ? SharedText.Substring(0, 150) + "…" : SharedText;
                return (Diagnosis == null ? "" : "⚠  ") + "L" + (Line + 1).ToString(CultureInfo.InvariantCulture)
                    + (Display ? "    块级    " : "    行内    ") + (Tag == null ? "" : Tag + "   ")
                    + text.Replace('\r', ' ').Replace('\n', ' ');
            }
        }

        internal string SearchText
        {
            get
            {
                if (searchText != null) return searchText;
                var border = Visual as Border;
                var box = border == null ? null : border.Child as MathBox;
                string visible = box == null ? "" : box.Describe(false);
                string original = SearchSource ?? "";
                searchText = FormulaSearch.Fold(original) + "\n" + FormulaSearch.Compact(original)
                    + "\n" + FormulaSearch.Compact(visible) + "\n" + Tag;
                // Labels are local navigation keys, not shareable formula text.
                if (Labels != null)
                {
                    var keys = new StringBuilder(searchText);
                    foreach (var label in Labels) keys.Append('\n').Append(label.Key);
                    searchText = keys.ToString();
                }
                return searchText;
            }
        }
    }

    internal static class FormulaSearch
    {
        private const string Elevated = "₀₁₂₃₄₅₆₇₈₉₊₋₌₍₎⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻⁼⁽⁾−µ";
        private const string Ordinary = "0123456789+-=()0123456789+-=()-μ";
        private static readonly Regex Decorations = new Regex(
            @"\\(?:ce|pu|mathrm|text|textrm|mathbf|mathit|mathsf|operatorname|unit|si|qty|SI)(?![A-Za-z])|\\[,!;: ]");
        // MathBox.Describe writes x_(2) and z^(g(v)). Remove only the matched
        // outer script wrappers, retaining actual function and chemical parentheses.
        private static string UnwrapScripts(string text)
        {
            var opens = new Stack<int>();
            char[] result = null;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '(') opens.Push(i);
                else if (text[i] == ')' && opens.Count > 0)
                {
                    int open = opens.Pop();
                    if (open > 0 && (text[open - 1] == '_' || text[open - 1] == '^'))
                    {
                        if (result == null) result = text.ToCharArray();
                        result[open] = result[i] = ' ';
                    }
                }
            }
            return result == null ? text : new string(result);
        }

        // This pass preserves UTF-16 offsets for WPF Run and TextBox selection.
        internal static string Fold(string text)
        {
            char[] result = null;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] < '²') continue;
                int glyph = Elevated.IndexOf(text[i]);
                if (glyph < 0) continue;
                if (result == null) result = text.ToCharArray();
                result[i] = Ordinary[glyph];
            }
            return result == null ? text : new string(result);
        }

        internal static string Compact(string value)
        {
            string text = Fold(value.Trim().Trim('$'));
            if (text.IndexOf('\\') >= 0) text = Decorations.Replace(text, "");
            if (text.IndexOf('(') >= 0 && (text.IndexOf('_') >= 0 || text.IndexOf('^') >= 0)) text = UnwrapScripts(text);
            var compact = new StringBuilder(text.Length);
            foreach (char c in text)
                if (!Char.IsWhiteSpace(c) && "{}^_~".IndexOf(c) < 0) compact.Append(c);
            return compact.ToString();
        }

        internal static bool Matches(FormulaInfo info, string folded, string compact, StringComparison comparison)
        {
            return Matches(info.SearchText, folded, compact, comparison);
        }

        internal static bool Matches(string searchText, string folded, string compact, StringComparison comparison)
        {
            return searchText.IndexOf(folded, comparison) >= 0
                || (compact.Length > 0 && compact != folded && searchText.IndexOf(compact, comparison) >= 0);
        }

        // When a search starts with a chemical formula, the same query can also locate ordinary
        // H2O, H₂O and H~2~O prose. Do not drop spaces or punctuation in ordinary prose searches.
        internal static string ProseQuery(string folded, string compact)
        {
            if (compact.Length == 0) return folded;
            string value = folded.Trim().Trim('$');
            if (value.StartsWith(@"\ce{", StringComparison.Ordinal) && value.EndsWith("}", StringComparison.Ordinal))
                return compact;
            if (value.Length <= 512 && value.IndexOfAny(new char[] { '_', '^', '~' }) >= 0 &&
                Regex.IsMatch(value, @"^[A-Za-z0-9()][A-Za-z0-9()_~^{}+\-]*$", RegexOptions.CultureInvariant) &&
                Regex.IsMatch(value, @"[_^~]\{?[0-9+\-]", RegexOptions.CultureInvariant))
                return compact;
            return folded;
        }
    }
}
