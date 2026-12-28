using System;
using System.Collections.Generic;
using System.IO;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.Markdown
{
    // Parsing is purely lexical. A document cannot trigger file I/O while being parsed.
    internal static class WikiLinks
    {
        internal static bool TryRead(string text, int start, out Inline node, out int end)
        {
            node = null;
            end = start;
            if (start + 4 >= text.Length || text[start + 1] != '[') return false;
            int last = Math.Min(text.Length - 1, start + 1026);
            int close = start + 2;
            for (; close < last; close++)
            {
                char ch = text[close];
                if (ch == '[' || ch == '\n' || ch == '\r') return false;
                if (ch == ']') break;
            }
            if (close >= last || text[close + 1] != ']') return false;
            end = close + 2;
            string inner = text.Substring(start + 2, close - start - 2);
            int bar = inner.IndexOf('|');
            string target = (bar < 0 ? inner : inner.Substring(0, bar)).Trim();
            string alias = bar < 0 ? target : inner.Substring(bar + 1).Trim();
            string path, fragment;
            if ((start > 0 && text[start - 1] == '!') || alias.Length == 0 || !Parts(target, out path, out fragment))
            {
                // Invalid wiki destinations stay literal, including any embedded URL.
                node = Inline.MakeText(text.Substring(start, end - start));
                return true;
            }
            node = new Inline(InlineKind.Link);
            node.WikiTarget = target;
            node.Children = new List<Inline> { Inline.MakeText(alias) };
            node.Href = ExportHref(path, fragment);
            return true;
        }

        // Wiki paths are literal filenames. In particular '%' does not introduce an escape.
        internal static bool Parts(string target, out string path, out string fragment)
        {
            path = fragment = null;
            if (String.IsNullOrWhiteSpace(target) || target.Length > 1024) return false;
            int hash = target.IndexOf('#');
            path = (hash < 0 ? target : target.Substring(0, hash)).Trim().Replace('/', '\\');
            if (hash >= 0) fragment = target.Substring(hash + 1).Trim();
            if (path.Length == 0) return !String.IsNullOrEmpty(fragment);
            if (path[0] == '\\' || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
                path.IndexOfAny(new[] { ':', '*', '?', '|', '\u202e' }) >= 0) return false;
            foreach (char c in path)
                if (Char.IsControl(c) || c == '\u061c' || c == '\u200e' || c == '\u200f' ||
                    (c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069')) return false;
            foreach (string part in path.Split('\\'))
            {
                if (part == "." || part == "..") continue;
                if (part.Length == 0 || part.EndsWith(".", StringComparison.Ordinal) ||
                    part.EndsWith(" ", StringComparison.Ordinal)) return false;
            }
            string file = Path.GetFileName(path);
            if (file == "." || file == "..") return false;
            return LinkPolicy.ClassifyFile(path) != FileSafety.Blocked;
        }

        private static string ExportHref(string path, string fragment)
        {
            try
            {
                // Only export paths that can be resolved locally without the library's name index.
                if (path.Length > 0 && !LinkPolicy.IsMarkdownPath(path)) path += ".md";
                string[] segments = path.Split('\\');
                for (int i = 0; i < segments.Length; ++i)
                {
                    if (segments[i] == "..") return "";
                    segments[i] = Uri.EscapeDataString(segments[i]);
                }
                return String.Join("/", segments) + (String.IsNullOrEmpty(fragment) ? "" :
                    "#" + Uri.EscapeDataString(TextUtil.Slugify(fragment)));
            }
            catch (UriFormatException) { return ""; }
        }
    }
}
