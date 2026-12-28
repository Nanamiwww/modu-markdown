using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace CodexMarkdownReader.Rendering
{
    internal enum CitationStyle { Original, Gb, Apa, Acs }

    // Plain-text previews for common BibTeX records. No external style processor or network.
    internal static class CitationFormatter
    {
        private static readonly Regex Chinese = new Regex(@"[\u3400-\u9fff]");

        internal static string Name(CitationStyle style)
        {
            switch (style)
            {
                case CitationStyle.Gb: return "GB/T 7714 · 顺序编码（近似）";
                case CitationStyle.Apa: return "APA · 作者与年份（近似）";
                case CitationStyle.Acs: return "ACS · 顺序编码（近似）";
                default: return "简明 · 顺序编码";
            }
        }

        private static string Join(string separator, params string[] fields)
        {
            var list = new List<string>();
            foreach (string field in fields) if (!String.IsNullOrWhiteSpace(field)) list.Add(field);
            return String.Join(separator, list);
        }

        private static string Sentence(string value)
        {
            if (String.IsNullOrEmpty(value)) return "";
            return ".!?。！？".IndexOf(value[value.Length - 1]) < 0 ? value + "." : value;
        }

        private static string Author(BibName person, bool shortName, bool gb)
        {
            string name = person.Name;
            if (person.Corporate || Chinese.IsMatch(name)) return name;
            int comma = name.IndexOf(',');
            int split = comma < 0 ? name.LastIndexOf(' ') : comma;
            if (split < 0) return gb ? name.ToUpperInvariant() : name;
            string family = comma < 0 ? name.Substring(split + 1) : name.Substring(0, split).Trim();
            if (shortName) return family;
            string given = comma < 0 ? name.Substring(0, split) : name.Substring(name.LastIndexOf(',') + 1);
            var initials = new StringBuilder();
            bool start = true;
            foreach (char c in given)
            {
                if (Char.IsWhiteSpace(c) || c == '.' || c == '-') start = true;
                else if (start && Char.IsLetter(c))
                {
                    if (initials.Length != 0) initials.Append(' ');
                    initials.Append(Char.ToUpperInvariant(c));
                    if (!gb) initials.Append('.');
                    start = false;
                }
            }
            return Join(gb ? " " : ", ", gb ? family.ToUpperInvariant() : family, initials.ToString());
        }

        internal static string Shorten(string text, int limit)
        {
            if (text.Length <= limit) return text;
            return text.Substring(0, Char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit) + "…";
        }

        internal static string AuthorDate(BibEntry entry)
        {
            BibName[] names = entry.Authors;
            string author = names.Length == 0 ? entry.Title ?? entry.Key : Author(names[0], true, false);
            if (names.Length == 2) author += " & " + Author(names[1], true, false);
            else if (names.Length >= 3) author += " et al.";
            return "(" + Shorten(author, 120) + ", " + Shorten(entry.Year ?? "n.d.", 20) + ")";
        }

        private static string Byline(BibName[] people, CitationStyle style)
        {
            bool gb = style == CitationStyle.Gb;
            bool truncate = gb && people.Length > 3;
            bool ellipsis = style == CitationStyle.Apa && people.Length > 20;
            string[] names = new string[truncate ? 4 : ellipsis ? 20 : people.Length];
            for (int i = 0; i < (truncate ? 3 : ellipsis ? 19 : names.Length); i++) names[i] = Author(people[i], false, gb);
            if (truncate) names[3] = Chinese.IsMatch(names[0]) ? "等" : "et al.";
            if (ellipsis) names[19] = "… " + Author(people[people.Length - 1], false, false);
            else if (style == CitationStyle.Apa && names.Length > 1)
                names[names.Length - 1] = "& " + names[names.Length - 1];
            return Join(style == CitationStyle.Acs ? "; " : ", ", names);
        }

        internal static string CopyText(BibEntry entry, CitationStyle style)
        {
            string body = Description(entry, style);
            return entry.Doi == null ? body : Join(" ", body, DoiReference.Url(entry.Doi));
        }

        private static string Edition(string value, CitationStyle style)
        {
            if (String.IsNullOrEmpty(value)) return "";
            if (!Regex.IsMatch(value, @"^[1-9][0-9]{0,2}$")) return value;
            if (style == CitationStyle.Gb) return value + " 版";
            int n = Int32.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            string suffix = n % 100 >= 11 && n % 100 <= 13 ? "th" :
                n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th";
            return value + suffix + " ed.";
        }

        internal static string Description(BibEntry entry, CitationStyle style)
        {
            if (style == CitationStyle.Original) return entry.Description;
            bool article = entry.Type == "article" || entry.Journal != null;
            bool conference = entry.Type == "conference" || entry.Type == "inproceedings" || entry.Type == "proceedings";
            bool thesis = entry.Type == "phdthesis" || entry.Type == "mastersthesis" || entry.Type == "thesis";
            bool chapter = conference || entry.Type == "incollection" || entry.Type == "inbook";
            string kind = article ? "J" : conference ? "C" : thesis ? "D" : chapter || entry.Type == "book" ? "M"
                : entry.Type == "techreport" || entry.Type == "report" ? "R" : "Z";
            string author = Byline(entry.Authors, style);
            string title = entry.Title ?? (entry.Authors.Length == 0 ? entry.Key : "");
            string journal = entry.Journal ?? entry.Book;
            string volume = (entry.Volume ?? "") + (entry.Issue == null ? "" : "(" + entry.Issue + ")");
            string imprint = Join(": ", entry.Place, entry.Publisher);
            string edition = article ? "" : Edition(entry.Edition, style);
            string role = entry.Editors.Length == 1 ? "Ed." : "Eds.";
            string editors = chapter && !entry.EditorsOnly ? Byline(entry.Editors, style) : "";
            if (entry.EditorsOnly && !article)
                author = style == CitationStyle.Gb ? author + ", 编" : Sentence(author) + " (" + role + ")";
            string details;
            if (style == CitationStyle.Gb)
            {
                title += "[" + kind + "]";
                if (chapter && entry.Book != null) title += "//" + Join(" ", editors.Length == 0 ? "" : editors + ", 编.", entry.Book);
                if (edition.Length > 0) title = Sentence(title) + " " + edition;
                details = Join(", ", article ? journal : imprint, entry.Year, volume);
                return Join(" ", Sentence(author), Sentence(title), Sentence(Join(": ", details, entry.Pages)));
            }
            if (style == CitationStyle.Apa)
            {
                string year = "(" + (entry.Year ?? "n.d.") + ").";
                string lead = author.Length == 0 ? Join(" ", Sentence(title), year) : Join(" ", Sentence(author), year, Sentence(title));
                if (article) details = Join(", ", journal, volume, entry.Pages);
                else
                {
                    string book = chapter && entry.Book != null ? "In " +
                        (editors.Length == 0 ? "" : editors + " (" + role + "), ") + entry.Book : "";
                    string pages = chapter && entry.Pages != null ? "pp. " + entry.Pages : "";
                    string extra = Join(", ", edition, pages);
                    if (extra.Length > 0) extra = "(" + extra + ")";
                    if (!chapter && extra.Length > 0 && title.Length > 0)
                    {
                        string bookTitle = Sentence(Join(" ", title, extra));
                        lead = author.Length == 0 ? Join(" ", bookTitle, year) : Join(" ", Sentence(author), year, bookTitle);
                        extra = "";
                    }
                    details = Join(" ", Sentence(Join(" ", book, extra)), entry.Publisher);
                }
                return Join(" ", lead, Sentence(details));
            }
            if (article) details = Join(" ", journal, Join(", ", entry.Year, volume, entry.Pages));
            else
            {
                string book = chapter && entry.Book != null ? "In " + entry.Book : "";
                string pages = entry.Pages == null ? "" : "pp " + entry.Pages;
                details = Join("; ", Join(", ", book, edition), editors.Length == 0 ? "" : editors + ", " + role,
                    Join(", ", Join(": ", entry.Publisher, entry.Place), entry.Year), pages);
            }
            return Join(" ", Sentence(author), Sentence(title), Sentence(details));
        }
    }
}
