using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CodexMarkdownReader.Rendering
{
    internal static class DoiReference
    {
        // Restrict generated links to the DOI resolver and the conservative, ASCII DOI subset.
        // A literal DOI suffix may contain balanced parentheses and additional slashes.
        internal const string Pattern = @"10\.[0-9]{4,9}/[-._;()/:+a-zA-Z0-9]{1,512}";
        private static readonly Regex Field = new Regex(@"\A(?:doi:\s*|https?://(?:dx\.)?doi\.org/)?(" + Pattern + @")\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Plain = new Regex(@"(?<![a-zA-Z0-9./_])" + Pattern + @"(?![-._;()/:+a-zA-Z0-9])", RegexOptions.CultureInvariant);

        internal static string FromField(string value)
        {
            if (String.IsNullOrEmpty(value)) return null;
            var match = Field.Match(value.Trim());
            return match.Success && Valid(match.Groups[1].Value) ? match.Groups[1].Value : null;
        }

        private static bool Valid(string doi)
        {
            string suffix = doi.Substring(doi.IndexOf('/') + 1);
            return !suffix.StartsWith("/", StringComparison.Ordinal) && !suffix.EndsWith("/", StringComparison.Ordinal)
                && !Regex.IsMatch(suffix, @"(?:^|/)\.{1,2}(?:/|$)") && Regex.IsMatch(suffix, @"[a-zA-Z0-9]");
        }

        internal static string InText(string value)
        {
            var match = Plain.Match(value ?? "");
            return match.Success ? TrimTrailingPunctuation(match.Value) : null;
        }

        internal static string TrimTrailingPunctuation(string value)
        {
            int depth = 0, end = value.Length;
            foreach (char c in value) if (c == '(') depth++; else if (c == ')') depth--;
            while (end > 0)
            {
                char c = value[end - 1];
                if (c == ')' && depth < 0) depth++;
                else if (c != '.' && c != ':' && c != ';') break;
                end--;
            }
            string doi = value.Substring(0, end);
            return Valid(doi) ? doi : null;
        }

        internal static string Url(string doi)
        {
            if (FromField(doi) != doi || String.IsNullOrEmpty(doi) || !doi.StartsWith("10.", StringComparison.Ordinal))
                throw new ArgumentException("无法识别 DOI");
            return "https://doi.org/" + doi;
        }
    }

    internal sealed class ReferenceToken
    {
        internal int Start, Length;
        internal string Doi, Text, Origin;
        internal CitationReference Reference;
    }

    internal sealed class CitationReference
    {
        internal BibEntry Entry;
        internal int Number, Occurrences;
        internal string Description, CitationText, Preview;
        internal string NumberLabel { get { return "[" + Number.ToString(CultureInfo.InvariantCulture) + "]"; } }
        internal string Anchor { get { return "bib:" + Number.ToString(CultureInfo.InvariantCulture); } }
        internal string Origin { get { return "cite:" + Number.ToString(CultureInfo.InvariantCulture); } }
        internal string OriginAt(int occurrence)
        {
            return occurrence == 1 ? Origin : Origin + ":" + occurrence.ToString(CultureInfo.InvariantCulture);
        }
    }

    // Created anew for every render/export. Neither the BibTeX snapshot nor the Markdown AST
    // is mutated while assigning numbers (including citations inside tables and footnotes).
    internal sealed class CitationIndex
    {
        internal const string KeyPattern = @"[\p{L}\p{N}_:.+/-]{1,200}";
        private static readonly Regex Tokens = new Regex(@"\[@(?<key>" + KeyPattern + @")\]|(?<![a-zA-Z0-9./_])(?<doi>"
            + DoiReference.Pattern + @")(?![-._;()/:+a-zA-Z0-9])", RegexOptions.CultureInvariant);
        private readonly Bibliography library;
        internal readonly List<CitationReference> Used = new List<CitationReference>();
        internal readonly HashSet<string> Missing = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, CitationReference> numbers = new Dictionary<string, CitationReference>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> missingOrigins = new Dictionary<string, string>(StringComparer.Ordinal);
        internal CitationStyle Style { get { return library == null ? CitationStyle.Original : library.Style; } }

        internal string MissingOrigin(string key)
        {
            string origin;
            return missingOrigins.TryGetValue(key, out origin) ? origin : null;
        }

        internal IList<CitationReference> References()
        {
            if (Style != CitationStyle.Apa) return Used;
            var sorted = new List<CitationReference>(Used);
            sorted.Sort(delegate(CitationReference a, CitationReference b)
            {
                int order = StringComparer.OrdinalIgnoreCase.Compare(a.Description, b.Description);
                return order == 0 ? a.Number.CompareTo(b.Number) : order;
            });
            return sorted;
        }

        internal CitationIndex(Bibliography library) { this.library = library; }
        internal bool MayContainReference(string text)
        {
            return !String.IsNullOrEmpty(text) && (text.IndexOf("[@", StringComparison.Ordinal) >= 0
                || text.IndexOf("10.", StringComparison.Ordinal) >= 0);
        }

        internal IEnumerable<ReferenceToken> Read(string text, bool locateMissing = false)
        {
            foreach (Match match in Tokens.Matches(text))
            {
                if (match.Groups["doi"].Success)
                {
                    string doi = DoiReference.TrimTrailingPunctuation(match.Value);
                    if (doi != null) yield return new ReferenceToken { Start = match.Index, Length = doi.Length, Doi = doi, Text = doi };
                    continue;
                }
                string key = match.Groups["key"].Value;
                BibEntry entry = library == null ? null : library.Find(key);
                var token = new ReferenceToken { Start = match.Index, Length = match.Length, Text = match.Value };
                if (entry == null)
                {
                    // Keep unresolved prose verbatim in publications without a library.
                    // A live preview still needs the first location for each diagnostic.
                    bool first = Missing.Add(key);
                    if (first && locateMissing)
                    {
                        token.Origin = "cite:missing:" + Missing.Count.ToString(CultureInfo.InvariantCulture);
                        missingOrigins.Add(key, token.Origin);
                    }
                    if (library == null && token.Origin == null) continue;
                }
                else
                {
                    CitationReference item;
                    if (!numbers.TryGetValue(key, out item))
                    {
                        item = new CitationReference { Number = Used.Count + 1, Entry = entry };
                        item.Description = CitationFormatter.Description(entry, Style);
                        item.CitationText = Style == CitationStyle.Apa ? CitationFormatter.AuthorDate(entry) : item.NumberLabel;
                        item.Preview = CitationFormatter.Shorten(item.Description, 360) +
                            (entry.Doi == null ? "" : " · DOI " + entry.Doi);
                        Used.Add(item);
                        numbers.Add(key, item);
                    }
                    token.Reference = item;
                    token.Text = item.CitationText;
                    token.Origin = item.OriginAt(++item.Occurrences);
                }
                yield return token;
            }
        }
    }
}
