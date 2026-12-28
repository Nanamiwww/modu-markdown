using System;
using System.Text;
using System.Text.RegularExpressions;

namespace CodexMarkdownReader.Markdown
{
    internal static class TexSource
    {
        private static readonly Regex MacroDefinition = new Regex(@"\\(?:newcommand|renewcommand|providecommand|DeclareRobustCommand|DeclareMathOperator|def|let)(?![a-zA-Z])", RegexOptions.Compiled);
        private static readonly Regex HiddenArguments = new Regex(
            @"\\(?:[hv]?phantom|class|cssId|style|href|require|label|ref|eqref|genfrac|hskip|mskip)(?![a-zA-Z])" +
            @"|\\(?:\\|cr|newline|displaybreak|cfrac|framebox|fbox|smash|bbox|color|textcolor|colorbox|fcolorbox)\s*\[" +
            @"|\\begin\s*\{\s*(?:d?array|subarray)\s*\}(?!\s*\{[\slcr|]+\})" +
            @"|\\begin\s*\{\s*align(?:ed)?at\*?\s*\}(?!\s*\{\s*\d+\s*\})", RegexOptions.Compiled);
        private static readonly Regex FinalLabel = new Regex(@"\\label\s*\{[^{}\\]*\}\s*\z", RegexOptions.Compiled);
        private static readonly Regex EquationTag = new Regex(@"\\tag(?![a-zA-Z])", RegexOptions.Compiled);

        internal static bool MayDefineMacros(string markdown)
        {
            return markdown.IndexOf('\\') >= 0 && MacroDefinition.IsMatch(markdown);
        }

        // A macro reads ordinary TeX arguments before expansion. A percent inside what
        // looks like a nested chemical formula can therefore be an ignored comment.
        // Keep literal percents in simple known built-ins. If the renderer cannot supply
        // visible text and the meaning is uncertain, callers use a neutral description.
        internal static string ForSharing(string source, bool documentMayDefineMacros)
        {
            string clean = WithoutComments(source);
            if (clean.IndexOf('\\') >= 0)
            {
                // A document-defined command may discard or conceal arbitrary
                // arguments, even by redefining a built-in. Use its rendered
                // text instead. A plain trailing equation label can be removed
                // without rewriting the expression or changing script binding.
                if (documentMayDefineMacros || MayDefineMacros(clean)) return null;
                if (clean.IndexOf(@"\label", StringComparison.Ordinal) >= 0)
                    clean = FinalLabel.Replace(clean, "").TrimEnd();
                if (HiddenArguments.IsMatch(clean)) return null;
                // Two tags on the same row can overwrite one another. A text
                // scan cannot determine which survive nested rows, so use the
                // typeset result for all multi-tag expressions.
                if (clean.IndexOf(@"\tag", StringComparison.Ordinal) >= 0)
                {
                    Match first = EquationTag.Match(clean);
                    if (first.Success && first.NextMatch().Success) return null;
                }
            }
            if (clean.IndexOf('%') < 0) return clean;
            int depth = 0, open = -1;
            bool known = !documentMayDefineMacros, barePercent = false;
            string command = null;
            for (int p = 0; p < clean.Length; p++)
            {
                char c = clean[p];
                if (c == '\\' && p + 1 < clean.Length)
                {
                    int start = ++p;
                    if (!IsLetter(clean[start])) continue;
                    while (p + 1 < clean.Length && IsLetter(clean[p + 1])) p++;
                    command = clean.Substring(start, p - start + 1);
                    // Hidden style/URL arguments and TeX embedded in chemistry have
                    // different comment rules. Never publish their raw arguments.
                    if (LiteralArgumentCount(command) == 0 || command == "class" || command == "style" ||
                        command == "cssId" || command == "href" || command == "require") known = false;
                }
                else if (c == '{') { if (depth++ == 0) open = p; }
                else if (c == '}') { if (--depth == 0) open = -1; }
                else if (c == '$') known = false;
                else if (c == '%')
                {
                    barePercent = true;
                    if (depth != 1 || open < 0 || !IsSimplePercent(clean, p, command)) known = false;
                }
                else if (c == '\n' && depth > 0 && (command == "ce" || command == "pu")) known = false;
            }
            return barePercent && !known ? null : clean;
        }

        private static bool IsSimplePercent(string text, int percent, string command)
        {
            if (command == "url")
                return percent + 2 < text.Length && Uri.IsHexDigit(text[percent + 1]) && Uri.IsHexDigit(text[percent + 2]);
            int previous = percent - 1;
            while (previous >= 0 && (text[previous] == ' ' || text[previous] == '\t')) previous--;
            if (previous < 0) return false;
            if (command == "ce" || command == "pu") return Char.IsDigit(text[previous]);
            // A bare percent as the complete unit is unambiguous. More elaborate
            // cases use the typeset text, or a neutral description on failure.
            int next = percent + 1;
            while (next < text.Length && (text[next] == ' ' || text[next] == '\t')) next++;
            return text[previous] == '{' && next < text.Length && text[next] == '}';
        }

        private static int LiteralArgumentCount(string name)
        {
            switch (name)
            {
                case "ce": case "pu": case "url": case "href": case "class": case "cssId":
                case "style": case "require": case "si": case "unit": return 1;
                case "SI": case "qty": case "SIlist": case "qtylist": return 2;
                case "SIrange": case "qtyrange": return 3;
                default: return 0;
            }
        }
        // Keep source line breaks as token separators. The on-screen formula is typeset
        // from its original source; only descriptions and export fallbacks are cleaned.
        internal static string WithoutComments(string source)
        {
            if (String.IsNullOrEmpty(source) || source.IndexOf('%') < 0) return source ?? "";
            StringBuilder text = new StringBuilder(source.Length);
            int first = 0;
            Action<int, int> drop = delegate(int start, int end) {
                text.Append(source, first, start - first);
                first = end;
            };
            int p = 0;
            while (p < source.Length)
            {
                char c = source[p++];
                if (c == '%') p = SkipComment(source, p - 1, drop);
                else if (c == '\\' && p < source.Length)
                {
                    int name = p;
                    while (p < source.Length && IsLetter(source[p])) p++;
                    if (p == name) p++;
                    else p = SkipArguments(source, name, p, drop);
                }
            }
            return first == 0 ? source : text.Append(source, first, source.Length - first).ToString();
        }

        private static int SkipComment(string source, int start, Action<int, int> drop)
        {
            int end = source.IndexOf('\n', start + 1);
            if (end < 0) end = source.Length;
            if (drop != null) drop(start, end);
            return end;
        }

        internal static int FindBlockClose(string text, int from, string closer, out int reusableFrom, ref long remaining)
        {
            // Unclosed multi-line arguments can invalidate the unsuccessful scan
            // cache. Bound cumulative work across both delimiter kinds and nesting.
            if (remaining <= 0) throw new InvalidOperationException("公式分隔符检查超出文档预算，请检查未闭合的公式或参数。");
            int candidate = NextBlockDelimiter(text, from, closer);
            reusableFrom = from;
            remaining -= (candidate < 0 ? text.Length : candidate) - from + 1;
            if (candidate < 0) return -1;
            int lineStart = Math.Max(from, text.LastIndexOf('\n', candidate, candidate - from + 1) + 1);
            if (text.IndexOf('%', lineStart, candidate - lineStart) < 0) return candidate;
            int firstCandidate = candidate;
            Action<int, int> drop = delegate(int start, int end) {
                if (candidate >= start && candidate < end) candidate = NextBlockDelimiter(text, end, closer);
            };
            int p = from;
            while (candidate >= 0 && p < candidate)
            {
                int start = p;
                char c = text[p++];
                if (c == '%') p = SkipComment(text, start, drop);
                else if (c == '\\' && p < text.Length)
                {
                    int name = p;
                    while (p < text.Length && IsLetter(text[p])) p++;
                    if (p == name) p++;
                    else
                    {
                        int end = SkipArguments(text, name, p, drop);
                        // A new opener inside a multi-line argument can have a different TeX
                        // context. Reuse an unsuccessful scan only beyond that argument.
                        if (end > p && text.IndexOf('\n', p, end - p) >= 0) reusableFrom = end;
                        p = end;
                    }
                }
            }
            remaining -= Math.Max(0, Math.Max(p, candidate < 0 ? text.Length : candidate) - firstCandidate);
            return candidate;
        }

        private static int NextBlockDelimiter(string text, int from, string closer)
        {
            while (from < text.Length)
            {
                int token = MarkdownParser.FindUnescaped(text, closer, from);
                if (token < 0) break;
                int tail = token + closer.Length;
                while (tail < text.Length && text[tail] != '\n' && Char.IsWhiteSpace(text[tail])) tail++;
                if (tail == text.Length || text[tail] == '\n' || text[tail] == '%') return token;
                from = token + closer.Length;
            }
            return -1;
        }

        internal static bool IsLetter(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
        }

        // Commands whose last argument is read literally by the formula engine.
        // Skip the entire argument, including percent signs and delimiter-looking text.
        internal static int SkipArguments(string s, int name, int p, Action<int, int> drop)
        {
            string command = s.Substring(name, p - name);
            int count = LiteralArgumentCount(command);
            bool raw = count > 0;
            if (!raw) switch (command)
            {
                case "newcommand": case "renewcommand": case "providecommand": case "DeclareRobustCommand": case "DeclareMathOperator":
                    if (drop == null) return p;
                    if (p < s.Length && s[p] == '*') p++;
                    count = 2; break;
                case "def":
                    if (drop == null) return p;
                    while (p < s.Length && s[p] != '{' && s[p] != '$')
                    {
                        if (s[p] == '%') p = SkipComment(s, p, drop);
                        else p++;
                    }
                    count = 1; break;
                case "text": case "textrm": case "textsf": case "texttt": case "textnormal":
                case "label": case "tag": case "num": case "tablenum": case "numlist": case "ang":
                    if (drop == null) return p;
                    count = 1; break;
                default: return p;
            }
            for (int arg = 1; arg <= count; arg++)
            {
                // Only commands whose parser calls ReadBracketText may consume an
                // option here. For \ce, \pu, \url, etc. '[' is a single literal
                // argument. Treating [..] as an option would expose a later comment.
                int options = OptionalArgumentCount(command, arg);
                while (p < s.Length)
                {
                    if (Char.IsWhiteSpace(s[p])) { p++; continue; }
                    if (s[p] == '%')
                    {
                        p = SkipComment(s, p, drop);
                        continue;
                    }
                    if (s[p] == '[' && options > 0) { options--; p = SkipTexGroup(s, p, false, drop); continue; }
                    break;
                }
                if (p >= s.Length || s[p] == '$') return p;
                if (s[p] == '{') p = SkipTexGroup(s, p, raw && arg == count, drop);
                else if (s[p] == '\\')
                {
                    if (++p >= s.Length || s[p] == ')') return p - 1;
                    if (IsLetter(s[p])) while (p < s.Length && IsLetter(s[p])) p++;
                    else p++;
                }
                else p++;  // A single TeX token may replace a braced argument.
            }
            return p;
        }

        private static int OptionalArgumentCount(string name, int arg)
        {
            switch (name)
            {
                case "SI": case "qty": return 1;
                case "si": case "unit": case "SIlist": case "qtylist": case "SIrange": case "qtyrange":
                case "num": case "tablenum": case "numlist": case "ang": return arg == 1 ? 1 : 0;
                case "newcommand": case "renewcommand": case "providecommand": case "DeclareRobustCommand":
                    return arg == 2 ? 2 : 0;
                default: return 0;
            }
        }

        private static int SkipTexGroup(string s, int open, bool literal, Action<int, int> drop)
        {
            bool bracket = s[open] == '[';
            int depth = bracket ? 0 : 1;
            int p = open + 1;
            while (p < s.Length)
            {
                char c = s[p++];
                if (c == '\\' && p < s.Length) { p++; continue; }
                if (!literal && c == '%')
                {
                    p = SkipComment(s, p - 1, drop);
                    continue;
                }
                if (c == '{') depth++;
                else if (c == '}') { if (depth == 0) break; depth--; if (!bracket && depth == 0) break; }
                else if (bracket && c == ']' && depth == 0) break;
            }
            return p;
        }

    }
}
