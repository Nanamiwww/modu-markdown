using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using CodexMarkdownReader.Markdown;

namespace CodexMarkdownReader.Core
{
    internal enum LibrarySelection { All, Isolated, Problems, Incoming, Outgoing, Partial }

    // Captured by value from the controls before starting a search.
    internal sealed class LibraryFilter
    {
        internal LibrarySelection Kind;
        internal string Relative = "", Tag = "", Property = "";
        internal HashSet<string> Favorites;
        internal bool CaseSensitive;

        internal bool Includes(LibraryIndex index, LibraryDocument file)
        {
            if (Favorites != null && !Favorites.Contains(file.FullPath)) return false;
            if (Relative.Length > 0 && file.Relative.IndexOf(Relative.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            if (Tag.Length > 0 && !file.Tags.Contains(Tag)) return false;
            if (Property.Length > 0)
            {
                int separator = Property.IndexOf('=');
                string key = (separator < 0 ? Property : Property.Substring(0, separator)).Trim();
                List<string> values;
                if (!file.Properties.TryGetValue(key, out values)) return false;
                if (separator >= 0)
                {
                    string expected = Property.Substring(separator + 1).Trim();
                    if (!values.Exists(v => String.Equals(v, expected, CaseSensitive ?
                        StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))) return false;
                }
            }
            switch (Kind)
            {
                case LibrarySelection.Isolated: return file.HasText && !file.Partial &&
                    !index.Incoming.ContainsKey(file.FullPath) && !index.Outgoing.ContainsKey(file.FullPath);
                case LibrarySelection.Problems: return index.Problems.ContainsKey(file.FullPath);
                case LibrarySelection.Incoming: return index.Incoming.ContainsKey(file.FullPath);
                case LibrarySelection.Outgoing: return index.Outgoing.ContainsKey(file.FullPath);
                case LibrarySelection.Partial: return !file.HasText || file.Partial;
                default: return true;
            }
        }
    }

    internal sealed partial class LibraryIndex
    {
        internal readonly SortedSet<string> AllTags = new SortedSet<string>(Names);
        internal readonly SortedSet<string> PropertyKeys = new SortedSet<string>(Names);
        internal readonly Dictionary<string,List<LibraryHit>> Outgoing = new Dictionary<string,List<LibraryHit>>(Names);
        internal readonly Dictionary<string,List<LibraryHit>> Problems = new Dictionary<string,List<LibraryHit>>(Names);
        private readonly Dictionary<LibraryDocument,HashSet<string>> anchors = new Dictionary<LibraryDocument,HashSet<string>>();

        private void AddOutgoing(LibraryDocument file, LibraryDocument target, LibraryReference link)
        {
            List<LibraryHit> entries;
            if (!Outgoing.TryGetValue(file.FullPath, out entries)) Outgoing[file.FullPath] = entries = new List<LibraryHit>();
            entries.Add(new LibraryHit { Document = target, Kind = "链接到", Line = link.Line, Context = link.Context });
        }

        private bool HasHeading(LibraryDocument file, string fragment)
        {
            // Dynamic formula, footnote and bibliography anchors are not part of this index.
            if (String.IsNullOrEmpty(fragment) || !file.HasText || file.Partial) return true;
            string decoded;
            try { decoded = Uri.UnescapeDataString(fragment); }
            catch (UriFormatException) { return true; }
            if (decoded.Contains(":") || decoded.StartsWith("fn-", StringComparison.OrdinalIgnoreCase) ||
                decoded.StartsWith("fnref-", StringComparison.OrdinalIgnoreCase)) return true;
            HashSet<string> keys;
            if (!anchors.TryGetValue(file, out keys))
            {
                anchors[file] = keys = new HashSet<string>(Names);
                foreach (var heading in file.Headings) keys.Add(heading.Id);
            }
            return keys.Contains(fragment) || keys.Contains(TextUtil.Slugify(fragment)) ||
                keys.Contains(decoded) || keys.Contains(TextUtil.Slugify(decoded));
        }

        // The graph belongs to this index, not the cached documents: adding or deleting another
        // document can resolve a short name differently without modifying the source file.
        private LibraryDocument CheckReference(LibraryDocument file, LibraryReference link)
        {
            string fragment;
            bool ambiguous = false, local = true;
            LibraryDocument target;
            if (link.Wiki)
            {
                string relative;
                if (!WikiLinks.Parts(link.Target, out relative, out fragment)) return null;
                try
                {
                    if (relative.Length != 0 && !LibraryFiles.Inside(Root,
                        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file.FullPath), relative)))) return null;
                }
                catch (ArgumentException) { return null; }
                catch (IOException) { return null; }
                catch (NotSupportedException) { return null; }
                target = Resolve(file.FullPath, link.Target, out fragment, out ambiguous);
            }
            else target = MarkdownTarget(file.FullPath, link.Target, out fragment, out local);
            if (!local) return null;
            string problem = ambiguous ? "同名歧义" : target == null ? "库中未找到" :
                !HasHeading(target, fragment) ? "标题未找到" : null;
            if (problem != null)
            {
                List<LibraryHit> issues;
                if (!Problems.TryGetValue(file.FullPath, out issues)) Problems[file.FullPath] = issues = new List<LibraryHit>();
                issues.Add(new LibraryHit { Document = file, Line = link.Line, Kind = problem, Context = link.Target });
            }
            return target;
        }

        private List<LibraryHit> BrowseLibrary(List<LibraryDocument> files, string query, bool issues,
            StringComparison comparison, CancellationToken cancel)
        {
            var results = new List<LibraryHit>();
            foreach (var doc in files)
            {
                cancel.ThrowIfCancellationRequested();
                if (!issues)
                {
                    results.Add(new LibraryHit { Document = doc, Line = -1,
                        Kind = !doc.HasText || doc.Partial ? "部分索引" : "文档",
                        Context = String.IsNullOrEmpty(doc.Title) ? doc.Preview : doc.Title });
                    if (results.Count > MaxHits) break;
                    continue;
                }
                foreach (var hit in Problems[doc.FullPath])
                {
                    cancel.ThrowIfCancellationRequested();
                    if (query.Length != 0 && doc.Relative.IndexOf(query, comparison) < 0 &&
                        hit.Context.IndexOf(query, comparison) < 0 && hit.Kind.IndexOf(query, comparison) < 0) continue;
                    results.Add(hit);
                    if (results.Count > MaxHits) return results;
                }
            }
            return results;
        }
    }
}
