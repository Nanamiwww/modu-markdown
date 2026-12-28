using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.Rendering
{
    internal sealed class BibName
    {
        internal readonly string Name;
        internal readonly bool Corporate;
        internal BibName(string name, bool corporate) { Name = name; Corporate = corporate; }
    }

    internal sealed class BibEntry
    {
        internal readonly string Key, Description, Doi, Type, SourceName;
        internal readonly string Title, Journal, Book, Publisher, Place, Year, Volume, Issue, Pages, Edition;
        internal readonly BibName[] Authors, Editors;
        internal readonly bool EditorsOnly;
        internal string Citation { get { return "[@" + Key + "]"; } }
        public override string ToString() { return Citation + "    " + CitationFormatter.Shorten(Description, 160); }

        internal BibEntry(string key, string type, string sourceName, Dictionary<string, string> fields, BibName[] authors, BibName[] editors)
        {
            Key = key;
            Type = type;
            SourceName = sourceName;
            EditorsOnly = authors.Length == 0 && editors.Length > 0;
            Authors = EditorsOnly ? editors : authors;
            Editors = editors;
            var values = new List<string>();
            if (Authors.Length > 0) values.Add(String.Join(", ", Array.ConvertAll(Authors, person => person.Name)));
            Title = First(fields, "title");
            string subtitle = First(fields, "subtitle");
            if (subtitle != null) Title = Title == null ? subtitle : Title + ": " + subtitle;
            if (Title != null) values.Add(Title);
            Journal = First(fields, "journal", "journaltitle");
            Book = First(fields, "booktitle");
            Publisher = First(fields, "publisher", "institution", "school", "organization");
            Place = First(fields, "address", "location");
            Edition = First(fields, "edition");
            string journal = First(fields, "journal", "journaltitle", "booktitle", "publisher", "institution");
            if (journal != null) values.Add(journal);
            string year = First(fields, "year", "date");
            if (year != null) values.Add(year);
            Year = year == null ? null : Regex.Replace(year, @"^([0-9]{4})[-/].*$", "$1");
            Volume = First(fields, "volume");
            Issue = First(fields, "number", "issue");
            if (Volume != null) values.Add(Volume + (Issue == null ? "" : "(" + Issue + ")"));
            Pages = First(fields, "pages", "eid", "articleno", "articlenumber");
            if (Pages != null) { Pages = Pages.Replace("--", "–"); values.Add(Pages); }
            Doi = DoiReference.FromField(First(fields, "doi"));
            if (Doi == null)
            {
                string url = First(fields, "url");
                if (url != null && url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) Doi = DoiReference.FromField(url);
            }
            Description = values.Count == 0 ? key : String.Join(". ", values.ToArray());
        }

        internal bool SamePublicationFields(BibEntry other)
        {
            if (Authors.Length != other.Authors.Length || EditorsOnly != other.EditorsOnly || Editors.Length != other.Editors.Length ||
                Edition != other.Edition) return false;
            for (int i = 0; i < Authors.Length; i++)
                if (Authors[i].Name != other.Authors[i].Name || Authors[i].Corporate != other.Authors[i].Corporate) return false;
            for (int i = 0; i < Editors.Length; i++)
                if (Editors[i].Name != other.Editors[i].Name || Editors[i].Corporate != other.Editors[i].Corporate) return false;
            return Type == other.Type && Title == other.Title && Journal == other.Journal && Book == other.Book
                && Publisher == other.Publisher && Place == other.Place && Year == other.Year
                && Volume == other.Volume && Issue == other.Issue && Pages == other.Pages
                && String.Equals(Doi, other.Doi, StringComparison.OrdinalIgnoreCase);
        }

        private static string First(Dictionary<string, string> fields, params string[] keys)
        {
            string value;
            foreach (string key in keys)
                if (fields.TryGetValue(key, out value) && !String.IsNullOrWhiteSpace(value)) return value;
            return null;
        }
    }

    // A session-local snapshot created by explicit selection or a remembered local association.
    // Parse data only: no expansion of TeX, file references, string macros or crossrefs.
    internal sealed class Bibliography
    {
        private const int Limit = 8 * 1024 * 1024;
        private const int MaxEntries = 30000;
        private const int MaxLibraries = 16, TotalLimit = 32 * 1024 * 1024;
        // A source holds only publication metadata. Never keep the original export, attachments
        // or notes. Appending a file can reuse the old sources without reopening them.
        private sealed class Source
        {
            internal string Path, Name, Label, EncodingLabel, Fingerprint;
            internal int Bytes, Ignored, Incomplete, CodePage;
            internal readonly List<BibEntry> Entries = new List<BibEntry>();
            internal readonly List<string> ProblemKeys = new List<string>();
        }
        private readonly List<Source> sources = new List<Source>();
        private readonly Dictionary<string, BibEntry> byKey = new Dictionary<string, BibEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<BibEntry>> duplicates = new Dictionary<string, List<BibEntry>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<BibEntry>> byDoi = new Dictionary<string, List<BibEntry>>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> conflicts = new HashSet<string>(StringComparer.Ordinal);
        internal readonly List<BibEntry> Entries = new List<BibEntry>();
        internal readonly List<string> ProblemKeys = new List<string>();
        internal int Ignored { get; private set; }
        internal int Incomplete { get; private set; }
        internal int DuplicateCount { get { return duplicates.Count; } }
        internal int ConflictCount { get { return conflicts.Count; } }
        internal int RepeatedDoiCount { get; private set; }
        internal int LibraryCount { get { return sources.Count; } }
        internal string FileName { get { return LibraryCount == 1 ? sources[0].Name : LibraryCount + " 个文献库"; } }
        internal string EncodingLabel { get { return LibraryCount == 1 ? sources[0].EncodingLabel : FileName; } }
        internal CitationStyle Style { get; private set; }

        internal string[] Paths()
        {
            return sources.ConvertAll(source => source.Path).ToArray();
        }

        internal int SourcePage(int index) { return sources[index].CodePage; }
        internal string SourceHash(int index) { return sources[index].Fingerprint; }

        internal Bibliography WithStyle(CitationStyle style)
        {
            var copy = (Bibliography)MemberwiseClone();
            copy.Style = style;
            return copy;
        }

        internal IList<BibEntry> Duplicates(string key)
        {
            List<BibEntry> list;
            return duplicates.TryGetValue(key, out list) ? list : null;
        }

        internal bool IsConflict(string key) { return conflicts.Contains(key); }

        internal IList<BibEntry> SameDoi(BibEntry entry)
        {
            List<BibEntry> list;
            return entry.Doi != null && byDoi.TryGetValue(entry.Doi, out list) && list.Count > 1 ? list : null;
        }

        internal BibEntry Find(string key)
        {
            BibEntry entry;
            return byKey.TryGetValue(key, out entry) ? entry : null;
        }

        internal static Bibliography Load(string path)
        {
            return LoadChecked(path, null);
        }

        internal static Bibliography LoadChecked(string path, Func<DecodedText, int> chooseEncoding)
        {
            Func<string, DecodedText, int> chooser = null;
            if (chooseEncoding != null) chooser = (name, proposed) => chooseEncoding(proposed);
            return LoadFiles(new[] { path }, null, chooser);
        }

        internal static Bibliography LoadFiles(IList<string> paths, Bibliography appendTo, Func<string, DecodedText, int> chooseEncoding)
        {
            return LoadGroup(paths, appendTo, chooseEncoding, null);
        }

        internal static Bibliography RestoreFiles(BibliographyLink link)
        {
            return LoadGroup(link.Paths, null, null, link);
        }

        private static FileShare SourceSharing(BibliographyLink link)
        {
            // A deliberate file selection may read a shared editor buffer. An
            // unattended reopen must never consume an in-progress Zotero write.
            return link == null ? FileShare.ReadWrite | FileShare.Delete : FileShare.Read;
        }

        private static Bibliography LoadGroup(IList<string> paths, Bibliography appendTo, Func<string, DecodedText, int> chooseEncoding,
            BibliographyLink link)
        {
            if (paths == null || paths.Count == 0 || paths.Count + (appendTo == null ? 0 : appendTo.LibraryCount) > MaxLibraries)
                throw new IOException("请选择文献库，每篇文档可同时载入最多 16 个。");
            var candidate = new Bibliography();
            if (appendTo != null)
            {
                candidate.sources.AddRange(appendTo.sources);
                candidate.Style = appendTo.Style;
            }
            int bytes = 0, records = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Source item in candidate.sources)
            {
                seen.Add(item.Path);
                bytes += item.Bytes;
                records += item.Entries.Count;
            }
            int start = candidate.sources.Count;
            foreach (string path in paths)
            {
                Source source = ReadSource(path, seen, TotalLimit - bytes, MaxEntries - records, chooseEncoding, link);
                if (source == null) return null;
                bytes += source.Bytes;
                records += source.Entries.Count;
                candidate.sources.Add(source);
            }
            candidate.Index();
            // Other selected exports can change while an encoding prompt is open. Verify
            // every new source again before publishing the candidate, including same-size edits.
            for (int i = start; i < candidate.sources.Count; i++)
            {
                Source item = candidate.sources[i];
                if (!LinkPolicy.IsOrdinaryPath(item.Path)) throw new IOException("无法复核文献库，请重新选择本地文件。");
                using (var input = new FileStream(item.Path, FileMode.Open, FileAccess.Read, SourceSharing(link)))
                    if (FileRevision.Digest(input, item.Bytes, null, null) != item.Fingerprint)
                        throw new IOException(item.Name + " 在载入期间已更改，请待保存完成后重试。");
            }
            return candidate;
        }

        private static Source ReadSource(string path, HashSet<string> seen, int remainingBytes, int remainingEntries,
            Func<string, DecodedText, int> chooseEncoding, BibliographyLink link)
        {
            if (LinkPolicy.IsDevicePath(path)) throw new IOException("请选择本地的 BibTeX 文件。");
            string full = Path.GetFullPath(path);
            if (!LinkPolicy.IsOrdinaryPath(full) || !Regex.IsMatch(full, @"\.(?:bib|bibtex)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                throw new IOException("请选择本地的 .bib 或 .bibtex 文件。");
            if (!seen.Add(full)) throw new IOException("同一个文献库只能载入一次。更新已有文件时请选择“刷新全部文献库”。");
            byte[] bytes;
            DateTime stamp = File.GetLastWriteTimeUtc(full);
            long changed = FileRevision.ChangeTime(full);
            using (var stream = new FileStream(full, FileMode.Open, FileAccess.Read, SourceSharing(link)))
            {
                long length = stream.Length;
                if (length > Limit) throw new IOException("文献库超过 8 MiB，请按项目拆分后载入。");
                if (length > remainingBytes) throw new IOException("文献库合计超过 32 MiB，请减少文件数量。");
                using (var reader = new BinaryReader(stream, Encoding.UTF8, true)) bytes = reader.ReadBytes((int)length);
                if (bytes.Length != length || stream.Length != length || !LinkPolicy.IsOrdinaryPath(full)
                    || File.GetLastWriteTimeUtc(full) != stamp || FileRevision.ChangeTime(full) != changed || new FileInfo(full).Length != length)
                    throw new IOException("文献库正在被其他程序更改，请待保存完成后重试。");
            }
            string hash = TextFileCodec.Hash(bytes);
            DecodedText decoded = TextFileCodec.Decode(bytes, 0);
            if (decoded.Format.DecodedWithFallback)
            {
                // Never apply a previous guess to a changed Zotero export. A user
                // can explicitly restore again and select the current encoding.
                int index = seen.Count - 1;
                int codePage;
                if (link != null && link.Hashes[index] == hash) codePage = link.CodePages[index];
                else if (chooseEncoding != null) codePage = chooseEncoding(Path.GetFileName(full), decoded);
                else throw new IOException("未能确认文献库编码，请选择原始编码或将文件另存为 UTF-8。");
                if (codePage <= 0) return null;
                decoded = TextFileCodec.Decode(bytes, codePage);
            }
            if (decoded.Format.LossyDecode) throw new IOException("文件编码不完整，请将文献库保存为 UTF-8 后重试。");
            var result = new Source { Path = full, Name = Path.GetFileName(full), EncodingLabel = decoded.Format.EncodingLabel,
                Label = "库 " + seen.Count + " · " + Path.GetFileName(full), Bytes = bytes.Length, Fingerprint = hash, CodePage = decoded.Format.CodePage };
            new Reader(decoded.Text, result, remainingEntries).Read();
            if (result.Entries.Count == 0) throw new FormatException(result.Name + " 没有可用的 BibTeX 条目。请检查引用键、括号和字段格式。");
            if (!LinkPolicy.IsOrdinaryPath(full) || File.GetLastWriteTimeUtc(full) != stamp || FileRevision.ChangeTime(full) != changed)
                throw new IOException("文献库在解析期间已被更改，请待保存完成后重试。");
            return result;
        }

        internal static Bibliography Parse(string text)
        {
            if (text == null || text.Length > Limit) throw new FormatException("文献库过大或内容为空。");
            var library = new Bibliography();
            var source = new Source { Name = "BibTeX", EncodingLabel = "Unicode", Bytes = text.Length };
            new Reader(text, source, MaxEntries).Read();
            library.sources.Add(source);
            library.Index();
            return library;
        }

        private void Index()
        {
            foreach (Source source in sources)
            {
                Ignored += source.Ignored;
                Incomplete += source.Incomplete;
                foreach (string key in source.ProblemKeys) if (ProblemKeys.Count < 6) ProblemKeys.Add(key);
                foreach (BibEntry item in source.Entries)
                {
                    BibEntry first = Find(item.Key);
                    List<BibEntry> group;
                    if (first != null)
                    {
                        if (!duplicates.TryGetValue(item.Key, out group)) duplicates.Add(item.Key, group = new List<BibEntry>());
                        group.Add(item);
                        if (!first.SamePublicationFields(item)) conflicts.Add(item.Key);
                        Ignored++;
                        if (ProblemKeys.Count < 6) ProblemKeys.Add(item.Key);
                        continue;
                    }
                    Entries.Add(item);
                    byKey.Add(item.Key, item);
                    if (item.Doi == null) continue;
                    if (!byDoi.TryGetValue(item.Doi, out group)) byDoi.Add(item.Doi, group = new List<BibEntry>());
                    group.Add(item);
                    if (group.Count == 2) RepeatedDoiCount++;
                }
            }
        }

        private sealed class Reader
        {
            private readonly string text;
            private readonly Source library;
            private readonly int remainingEntries;
            private int pos, recoveryBudget;
            private static readonly Regex KeyPattern = new Regex(@"\A" + CitationIndex.KeyPattern + @"\z", RegexOptions.CultureInvariant);
            private static readonly Regex Whitespace = new Regex(@"\s+");
            private string currentKey;
            private bool truncated;
            private static readonly Regex Accent = new Regex(@"\\(?<accent>[""'^~=.´\x60]|[uvHckr](?=\{|\s))\s*(?:\{(?<letter>[A-Za-z])\}|(?<letter>[A-Za-z]))");
            private static readonly Regex DirectionControls = new Regex(@"[\u061c\u200e\u200f\u202a-\u202e\u2066-\u2069]");

            internal Reader(string text, Source library, int remainingEntries)
            {
                this.text = text;
                this.library = library;
                this.remainingEntries = remainingEntries;
                recoveryBudget = 4 * text.Length;
            }
            private char Current { get { return pos < text.Length ? text[pos] : '\0'; } }

            internal void Read()
            {
                // Only an unterminated value can rewind to a candidate record. Bound
                // that work across the file, even for deeply malformed exports.
                while (pos < text.Length)
                {
                    SkipSpace();
                    if (pos >= text.Length) break;
                    if (text[pos++] != '@') continue;
                    string type = ReadName();
                    SkipSpace();
                    if (type.Length == 0 || (Current != '{' && Current != '(')) continue;
                    char close = text[pos++] == '{' ? '}' : ')';
                    if (type == "comment" || type == "preamble" || type == "string")
                    {
                        if (!SkipBody(close, type == "comment", false)) library.Ignored++;
                        continue;
                    }
                    currentKey = null;
                    truncated = false;
                    bool complete = ReadEntry(type, close);
                    if (!complete) library.Ignored++;
                    else if (truncated) library.Incomplete++;
                    if ((!complete || truncated) && currentKey != null && library.ProblemKeys.Count < 6)
                        library.ProblemKeys.Add(currentKey);
                }
            }

            private void SkipSpace()
            {
                while (pos < text.Length)
                {
                    if (Char.IsWhiteSpace(Current)) { pos++; continue; }
                    if (Current != '%') break;
                    int newline = text.IndexOf('\n', pos);
                    pos = newline < 0 ? text.Length : newline + 1;
                }
            }

            private string ReadName()
            {
                int start = pos;
                while (pos < text.Length && (Char.IsLetterOrDigit(Current) || Current == '_' || Current == '-')) pos++;
                return text.Substring(start, pos - start).ToLowerInvariant();
            }

            // Resume after an unfinished field only at a plausible record header on
            // a new line. Do not reinterpret entries inside an explicit comment.
            private bool RecordStart()
            {
                if (Current != '@') return false;
                int before = pos - 1;
                while (before >= 0 && (text[before] == ' ' || text[before] == '\t')) before--;
                if (before >= 0 && text[before] != '\n' && text[before] != '\r') return false;
                int p = pos + 1;
                while (p < text.Length && Char.IsLetter(text[p])) p++;
                if (p == pos + 1) return false;
                while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) p++;
                return p < text.Length && (text[p] == '{' || text[p] == '(');
            }

            private bool SkipBody(char close, bool comment = false, bool recover = true)
            {
                int depth = 0, parentheses = 0;
                bool quoted = false;
                while (pos < text.Length)
                {
                    if (recover && depth == 0 && !quoted && parentheses == 0 && RecordStart()) return false;
                    char c = text[pos++];
                    if (c == '\\' && pos < text.Length) { pos++; continue; }
                    if (!comment && c == '"' && depth == 0) quoted = !quoted;
                    if (depth == 0 && !quoted && c == close && parentheses == 0) return true;
                    if (c == '{') depth++;
                    else if (c == '}' && depth > 0) depth--;
                    else if (depth == 0 && !quoted && close == ')' && c == '(') parentheses++;
                    else if (depth == 0 && !quoted && close == ')' && c == ')' && parentheses > 0) parentheses--;
                }
                return false;
            }

            private bool ReadEntry(string type, char close)
            {
                SkipSpace();
                int start = pos;
                while (pos < text.Length && Current != ',' && Current != close && Current != '@') pos++;
                string key = text.Substring(start, pos - start).Trim();
                if (Current != ',' || !KeyPattern.IsMatch(key))
                {
                    if (Current != '@') SkipBody(close);
                    return false;
                }
                currentKey = key;
                pos++;
                var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string author = null, editor = null;
                for (;;)
                {
                    SkipSpace();
                    if (Current == close) { pos++; break; }
                    if (pos >= text.Length || Current == '@') return false;
                    string name = ReadName();
                    SkipSpace();
                    if (name.Length == 0 || Current != '=') { SkipBody(close); return false; }
                    pos++;
                    SkipSpace();
                    string value = ReadValue(close);
                    if (value == null) return false;
                    SkipSpace();
                    if (Current != ',' && Current != close) { SkipBody(close); return false; }
                    if (Current == ',') pos++;
                    if (value.Length == 0) continue;
                    if (value.Length > 16384) { truncated = true; continue; }
                    if (name == "author") author = value;
                    else if (name == "editor") editor = value;
                    else fields[name] = CleanField(value);
                }
                var authors = ReadNames(author);
                var editors = ReadNames(editor);
                if (fields.Count == 0 && authors.Length == 0 && editors.Length == 0) return false;
                if (library.Entries.Count >= remainingEntries) throw new FormatException("文献库合计超过 30,000 条，请拆分后载入。");
                var entry = new BibEntry(key, type, library.Label ?? library.Name, fields, authors, editors);
                library.Entries.Add(entry);
                return true;
            }

            // Split before removing protective braces. An institutional author can
            // contain both commas and "and", even when followed by personal names.
            private static BibName[] ReadNames(string field)
            {
                if (String.IsNullOrWhiteSpace(field)) return new BibName[0];
                int first = 0, depth = 0, firstClose = -1;
                var result = new List<BibName>();
                for (int i = 0; i <= field.Length; i++)
                {
                    if (i < field.Length)
                    {
                        char c = field[i];
                        if (c == '\\' && i + 1 < field.Length) { i++; continue; }
                        if (c == '{') depth++;
                        else if (c == '}' && depth > 0)
                        {
                            depth--;
                            if (depth == 0 && firstClose < 0) firstClose = i;
                        }
                        if (depth != 0 || (c != 'a' && c != 'A') || i <= first || i + 3 >= field.Length ||
                            !Char.IsWhiteSpace(field[i - 1]) || !Char.IsWhiteSpace(field[i + 3]) ||
                            String.Compare(field, i, "and", 0, 3, StringComparison.OrdinalIgnoreCase) != 0) continue;
                    }
                    string raw = field.Substring(first, i - first).TrimEnd();
                    bool corporate = firstClose == first + raw.Length - 1 && raw.TrimStart().StartsWith("{", StringComparison.Ordinal);
                    string name = CleanField(raw);
                    if (name.Length != 0) result.Add(new BibName(name, corporate));
                    firstClose = -1;
                    i += 2;
                    first = i + 1;
                }
                return result.ToArray();
            }

            private string ReadValue(char close)
            {
                var result = new StringBuilder();
                bool overLimit = false;
                for (;;)
                {
                    int first = pos;
                    string part = ReadFragment(close);
                    if (part == null || first == pos) return null;
                    if (part.Length > 16384 - result.Length) overLimit = true;
                    if (!overLimit) result.Append(part);
                    SkipSpace();
                    if (Current != '#') break;
                    pos++;
                    SkipSpace();
                }
                if (overLimit) { truncated = true; return ""; }
                return result.ToString();
            }

            private static string CleanField(string value)
            {
                value = DirectionControls.Replace(value, "");
                if (value.IndexOf('\\') >= 0)
                    value = Accent.Replace(value, delegate(Match match)
                    {
                        const string keys = "\"'^~=.´\x60uvHckr";
                        const string marks = "\u0308\u0301\u0302\u0303\u0304\u0307\u0301\u0300\u0306\u030c\u030b\u0327\u0328\u030a";
                        int index = keys.IndexOf(match.Groups["accent"].Value[0]);
                        return (match.Groups["letter"].Value + marks[index]).Normalize(NormalizationForm.FormC);
                    });
                var plain = new StringBuilder();
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    if (c == '\\' && i + 1 < value.Length && "{}&_%#$".IndexOf(value[i + 1]) >= 0)
                        plain.Append(value[++i]);
                    else if (c != '{' && c != '}') plain.Append(c);
                }
                return Whitespace.Replace(plain.ToString(), " ").Trim();
            }

            private string ReadFragment(char close)
            {
                if (Current != '{' && Current != '"')
                {
                    int first = pos;
                    while (pos < text.Length && Current != ',' && Current != close && Current != '@'
                        && Current != '%' && Current != '#' && !Char.IsWhiteSpace(Current)) pos++;
                    return text.Substring(first, pos - first);
                }
                char end = text[pos++] == '"' ? '"' : '}';
                int start = pos, depth = 0, recovery = -1;
                while (pos < text.Length)
                {
                    // A valid note, attachment or abstract can include a complete
                    // BibTeX example. The true field terminator always wins.
                    if (recovery < 0 && RecordStart()) recovery = pos;
                    char c = text[pos++];
                    if (c == '\\' && pos < text.Length) { pos++; continue; }
                    if (c == end && depth == 0) return text.Substring(start, pos - start - 1);
                    if (c == '{') depth++;
                    else if (c == '}' && depth > 0) depth--;
                }
                if (recovery >= 0)
                {
                    recoveryBudget -= pos - recovery;
                    if (recoveryBudget < 0) throw new FormatException("文献库中有多处未闭合字段，无法可靠恢复。请修正括号或引号后重试。");
                    pos = recovery;
                }
                return null;
            }
        }
    }
}
