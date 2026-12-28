using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.Core
{
    internal enum LibraryScope { All, Headings, Body }

    internal sealed class LibraryHit
    {
        internal LibraryDocument Document;
        internal string Kind, Context;
        internal int Line;
    }

    internal sealed class LibraryFolder
    {
        internal string Name, FullPath;
        internal readonly List<LibraryFolder> Folders = new List<LibraryFolder>();
        internal readonly List<LibraryDocument> Files = new List<LibraryDocument>();
    }

    // Build on a worker, then publish the complete, immutable snapshot in a single dispatcher turn.
    // Neither search nor backlink resolution calls the shell or resolves network resources.
    internal sealed partial class LibraryIndex
    {
        internal const int MaxHits = 300;
        private const int MaxFiles = 10000, MaxEntries = 100000;
        private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        internal readonly Dictionary<string,LibraryDocument> ByPath = new Dictionary<string,LibraryDocument>(Names);
        private readonly Dictionary<string,LibraryDocument> byName = new Dictionary<string,LibraryDocument>(Names);
        private readonly Dictionary<string,LibraryDocument> byStem = new Dictionary<string,LibraryDocument>(Names);
        internal readonly Dictionary<string,List<LibraryHit>> Incoming = new Dictionary<string,List<LibraryHit>>(Names);
        internal readonly List<LibraryDocument> Files = new List<LibraryDocument>();
        internal readonly List<LibraryDocument> ByTime = new List<LibraryDocument>();
        internal LibraryFolder Tree;
        internal string Root { get { return Tree.FullPath; } }
        internal int Skipped, Partial;
        internal bool Truncated;
        private int inspected, charsLeft = 24 * 1024 * 1024, metadataLeft = 12 * 1024 * 1024, recordsLeft = 75000;
        private readonly Dictionary<string,string> searchCache = new Dictionary<string,string>(Names);
        private int searchCharsLeft = 4 * 1024 * 1024;
        internal bool HasUncachedText { get; private set; }
        private ISet<string> changed;

        internal static LibraryIndex Build(string folder, CancellationToken cancel, LibraryIndex previous = null,
            Action<int> progress = null, ISet<string> changed = null)
        {
            cancel.ThrowIfCancellationRequested();
            string root = LibraryFiles.Folder(folder);
            if (root == null) throw new IOException("请选择可读取的本机文件夹。网络路径、联接和符号链接不能作为资料库。");
            var index = new LibraryIndex { changed = changed };
            index.Tree = new LibraryFolder { Name = LibraryFiles.DisplayName(root), FullPath = root };
            index.Scan(index.Tree, previous, cancel, progress, 0);
            index.changed = null;
            cancel.ThrowIfCancellationRequested();
            index.Files.Sort((x, y) => Names.Compare(x.Relative, y.Relative));
            index.ByTime.AddRange(index.Files);
            index.ByTime.Sort((x, y) => x.Modified != y.Modified ? y.Modified.CompareTo(x.Modified) : Names.Compare(x.Relative, y.Relative));
            foreach (var doc in index.Files)
            {
                cancel.ThrowIfCancellationRequested();
                index.AllTags.UnionWith(doc.Tags);
                index.PropertyKeys.UnionWith(doc.Properties.Keys);
                var seen = new HashSet<string>(Names);
                foreach (var link in doc.Outgoing)
                {
                    cancel.ThrowIfCancellationRequested();
                    var target = index.CheckReference(doc, link);
                    if (target == null || target == doc || !seen.Add(target.FullPath + "|" + link.Line)) continue;
                    index.AddOutgoing(doc, target, link);
                    List<LibraryHit> hits;
                    if (!index.Incoming.TryGetValue(target.FullPath, out hits))
                        index.Incoming.Add(target.FullPath, hits = new List<LibraryHit>());
                    hits.Add(new LibraryHit { Document = doc, Line = link.Line, Kind = "引用", Context = link.Context });
                }
            }
            return index;
        }

        private void Scan(LibraryFolder folder, LibraryIndex previous, CancellationToken cancel, Action<int> progress, int depth)
        {
            if (depth > 64) { Skipped++; return; }
            var subdirs = new List<LibraryFolder>();
            try
            {
                if (!LibraryFiles.Local(folder.FullPath)) { Skipped++; return; }
                foreach (var entry in new DirectoryInfo(folder.FullPath).EnumerateFileSystemInfos())
                {
                    cancel.ThrowIfCancellationRequested();
                    if (++inspected > MaxEntries || Files.Count >= MaxFiles) { Truncated = true; break; }
                    try
                    {
                        if (entry.Name.StartsWith(".", StringComparison.Ordinal) ||
                            (entry.Attributes & LibraryFiles.Excluded) != 0) continue;
                        if (entry is DirectoryInfo)
                        {
                            if (!Names.Equals(entry.Name, "node_modules"))
                                subdirs.Add(new LibraryFolder { Name = entry.Name, FullPath = entry.FullName });
                        }
                        else if (LinkPolicy.IsMarkdownPath(entry.Name))
                        {
                            var doc = Read((FileInfo)entry, previous, cancel);
                            if (doc == null) continue;
                            Files.Add(doc);
                            folder.Files.Add(doc);
                            ByPath[doc.FullPath] = doc;
                            Register(byName, doc.Name, doc);
                            Register(byStem, Path.GetFileNameWithoutExtension(doc.Name), doc);
                            Register(byStem, Path.ChangeExtension(doc.FullPath, null), doc);
                            if (progress != null && Files.Count % 100 == 0) progress(Files.Count);
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception) { Skipped++; }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                if (depth == 0) throw;
                Skipped++;
            }
            folder.Files.Sort((x, y) => Names.Compare(x.Name, y.Name));
            subdirs.Sort((x, y) => Names.Compare(x.Name, y.Name));
            foreach (var sub in subdirs)
            {
                if (Truncated) break;
                cancel.ThrowIfCancellationRequested();
                Scan(sub, previous, cancel, progress, depth + 1);
                if (sub.Files.Count > 0 || sub.Folders.Count > 0) folder.Folders.Add(sub);
            }
        }

        private LibraryDocument Read(FileInfo file, LibraryIndex previous, CancellationToken cancel)
        {
            var path = file.FullName;
            if (ByPath.ContainsKey(path)) return null;
            LibraryDocument cached;
            if (previous != null && Names.Equals(Root, previous.Root) && (changed == null || !changed.Contains(path)) &&
                previous.ByPath.TryGetValue(path, out cached) && cached.MetadataChars <= metadataLeft &&
                cached.HasText && !cached.Partial && cached.Bytes == file.Length && cached.Modified == file.LastWriteTimeUtc &&
                (cached.Content == null || cached.Content.Length <= charsLeft) && cached.RecordCount <= recordsLeft)
            {
                if (cached.Content != null) charsLeft -= cached.Content.Length;
                else HasUncachedText = true;
                metadataLeft -= cached.MetadataChars;
                recordsLeft -= cached.RecordCount;
                return cached;
            }
            var doc = new LibraryDocument { Name = file.Name, FullPath = path,
                Relative = path.Substring(Root.TrimEnd('\\').Length + 1), Modified = file.LastWriteTimeUtc, Bytes = file.Length };
            doc.Load(cancel, ref charsLeft, ref recordsLeft, Root, metadataLeft);
            metadataLeft -= doc.MetadataChars;
            if (doc.Content == null && doc.HasText) HasUncachedText = true;
            if (!doc.HasText || doc.Partial) Partial++;
            return doc;
        }

        private static void Register(Dictionary<string,LibraryDocument> map, string name, LibraryDocument doc)
        {
            // A missing value denotes a collision. Never silently open the first duplicate.
            map[name] = map.ContainsKey(name) ? null : doc;
        }

        private LibraryDocument Match(string path, bool extension, out bool ambiguous)
        {
            ambiguous = false;
            LibraryDocument file;
            if (extension) return ByPath.TryGetValue(path, out file) ? file : null;
            if (byStem.TryGetValue(path, out file)) ambiguous = file == null;
            return file;
        }

        internal LibraryDocument Resolve(string source, string target, out string fragment, out bool ambiguous)
        {
            string path;
            fragment = null;
            ambiguous = false;
            if (!LibraryFiles.Inside(Root, source) || !WikiLinks.Parts(target, out path, out fragment)) return null;
            try
            {
                if (path.Length == 0) return Match(source, true, out ambiguous);
                bool extension = LinkPolicy.IsMarkdownPath(path);
                string local = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source), path));
                if (!LibraryFiles.Inside(Root, local)) return null;
                LibraryDocument match = Match(local, extension, out ambiguous);
                if (match != null || ambiguous) return match;
                if (path.IndexOf('\\') >= 0)
                {
                    if (path.StartsWith(".", StringComparison.Ordinal)) return null;
                    string rooted = Path.GetFullPath(Path.Combine(Root, path));
                    return LibraryFiles.Inside(Root, rooted) ? Match(rooted, extension, out ambiguous) : null;
                }
                if ((extension ? byName : byStem).TryGetValue(path, out match)) ambiguous = match == null;
                return match;
            }
            catch (Exception) { return null; }
        }

        private LibraryDocument MarkdownTarget(string source, string raw, out string fragment, out bool local)
        {
            fragment = null;
            local = false;
            try
            {
                int hash = raw.IndexOf('#');
                if (hash >= 0) fragment = raw.Substring(hash + 1);
                if (hash == 0) { local = true; return ByPath[source]; }
                int suffix = raw.IndexOfAny(new[] { '#', '?' });
                string path = Uri.UnescapeDataString(suffix < 0 ? raw : raw.Substring(0, suffix)).Replace('/', '\\');
                if (String.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains(":") ||
                    !LinkPolicy.IsMarkdownPath(path)) return null;
                string full = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source), path));
                if (!LibraryFiles.Inside(Root, full)) return null;
                local = true;
                LibraryDocument doc;
                return ByPath.TryGetValue(full, out doc) ? doc : null;
            }
            catch (Exception) { return null; }
        }

        private string SearchText(LibraryDocument doc, CancellationToken cancel)
        {
            if (doc.Content != null) return doc.Content;
            string text;
            lock (searchCache) if (searchCache.TryGetValue(doc.FullPath, out text)) return text;
            text = LibraryFiles.ReadText(doc.FullPath, cancel, Root);
            if (text == null) return null;
            text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            lock (searchCache)
            {
                if (text.Length <= searchCharsLeft && !searchCache.ContainsKey(doc.FullPath))
                {
                    searchCache.Add(doc.FullPath, text);
                    searchCharsLeft -= text.Length;
                }
            }
            return text;
        }

        private static int BodyMatch(string text, string query, int start, int end, CancellationToken cancel,
            StringComparison comparison)
        {
            int stride = Math.Max(32768, query.Length);
            while (start <= end - query.Length)
            {
                cancel.ThrowIfCancellationRequested();
                int at = text.IndexOf(query, start, Math.Min(end - start, stride + query.Length - 1), comparison);
                if (at >= 0) return at;
                start += stride;
            }
            return -1;
        }

        internal static int CompareRecent(LibraryHit x, LibraryHit y)
        {
            int time = y.Document.Modified.CompareTo(x.Document.Modified);
            if (time != 0) return time;
            int name = Names.Compare(x.Document.Relative, y.Document.Relative);
            return name != 0 ? name : x.Line.CompareTo(y.Line);
        }

        private static void SearchHeadings(LibraryDocument doc, string query, StringComparison comparison, List<LibraryHit> results)
        {
            if (doc.Name.IndexOf(query, comparison) >= 0)
                results.Add(new LibraryHit { Document = doc, Line = -1, Kind = "文件名", Context = doc.Title ?? doc.Relative });
            if (results.Count > MaxHits) return;
            foreach (var heading in doc.Headings)
            {
                int at = heading.Text.IndexOf(query, comparison);
                if (at < 0) continue;
                results.Add(new LibraryHit { Document = doc, Line = heading.Line, Kind = "标题",
                    Context = LibraryDocument.Excerpt(heading.Text, at, 115, 24) });
                if (results.Count > MaxHits) return;
            }
        }

        internal List<LibraryHit> Search(string query, LibraryScope scope, bool recentFirst, CancellationToken cancel,
            LibraryFilter filter = null)
        {
            var results = new List<LibraryHit>();
            query = (query ?? "").Trim();
            if (query.Length == 0 && filter == null) return results;
            var comparison = filter != null && filter.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var files = recentFirst ? ByTime : Files;
            if (filter != null)
            {
                files = files.FindAll(delegate(LibraryDocument doc)
                {
                    cancel.ThrowIfCancellationRequested();
                    return filter.Includes(this, doc);
                });
                if (filter.Kind == LibrarySelection.Problems || query.Length == 0)
                    return BrowseLibrary(files, query, filter.Kind == LibrarySelection.Problems, comparison, cancel);
            }
            // For recent-first queries, examine each file in full before considering older
            // titles. Sorting after the result cap could otherwise hide the newest body hit.
            bool byDocument = recentFirst && scope == LibraryScope.All;
            if (!byDocument && scope != LibraryScope.Body)
            {
                foreach (var doc in files)
                {
                    cancel.ThrowIfCancellationRequested();
                    SearchHeadings(doc, query, comparison, results);
                    if (results.Count > MaxHits) return results;
                }
            }
            if (scope == LibraryScope.Headings) return results;
            foreach (var doc in files)
            {
                cancel.ThrowIfCancellationRequested();
                if (byDocument)
                {
                    SearchHeadings(doc, query, comparison, results);
                    if (results.Count > MaxHits) return results;
                }
                if (!doc.HasText) continue;
                string text;
                try { text = SearchText(doc, cancel); }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { continue; }
                if (text == null) continue;
                int start = 0, line = 0, heading = 0;
                while (start < text.Length)
                {
                    if ((line & 255) == 0) cancel.ThrowIfCancellationRequested();
                    int end = text.IndexOf('\n', start);
                    if (end < 0) end = text.Length;
                    if (heading < doc.Headings.Count && doc.Headings[heading].Line == line) heading++;
                    else
                    {
                        int at = BodyMatch(text, query, start, end, cancel, comparison);
                        if (at >= 0)
                        {
                            string excerpt = LibraryDocument.Excerpt(text, Math.Max(start + 24, at), 115, 24, end);
                            results.Add(new LibraryHit { Document = doc, Kind = "正文", Line = line, Context = excerpt });
                            if (results.Count > MaxHits) return results;
                        }
                    }
                    start = end + 1;
                    ++line;
                }
            }
            return results;
        }
    }
}
