using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media.Imaging;
using CodexMarkdownReader.Markdown;

namespace CodexMarkdownReader.Rendering
{
    internal sealed class DocumentImage
    {
        public string Path;
        public bool Inside;
        public long Length;
        public int Occurrences;
        public DateTime Written;

        internal bool Current()
        {
            try
            {
                FileInfo info = new FileInfo(Path);
                return LinkPolicy.IsOrdinaryPath(Path) && info.Exists && info.Length == Length && info.LastWriteTimeUtc == Written;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }

    // Walk exactly the document tree being exported, including table cells and referenced footnotes.
    internal static class DocumentImages
    {
        internal static List<DocumentImage> Collect(MarkdownDocument document, string directory)
        {
            var list = new List<DocumentImage>();
            var byPath = new Dictionary<string, DocumentImage>(StringComparer.OrdinalIgnoreCase);
            string root = String.IsNullOrEmpty(directory) ? null : Path.GetFullPath(directory).TrimEnd('\\') + "\\";
            Action<Inline> visit = delegate(Inline node)
            {
                LinkTarget link = LinkPolicy.Resolve(node.Href, directory);
                if (link.Kind != LinkKind.LocalFile) return;
                DocumentImage item;
                if (!byPath.TryGetValue(link.Path, out item))
                {
                    FileInfo info = new FileInfo(link.Path);
                    if (!info.Exists) return;
                    item = new DocumentImage { Path = link.Path, Length = info.Length, Written = info.LastWriteTimeUtc,
                        Inside = root != null && link.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && LinkPolicy.IsOrdinaryPath(link.Path) };
                    list.Add(item);
                    byPath.Add(item.Path, item);
                }
                item.Occurrences++;
            };
            Visit(document.Blocks, visit);
            foreach (var footnote in document.UsedFootnotes) Visit(footnote.Blocks, visit);
            return list;
        }

        private static void Visit(List<Block> blocks, Action<Inline> visit)
        {
            if (blocks == null) return;
            foreach (Block block in blocks)
            {
                Visit(block.Inlines, visit);
                if (block.HeaderCells != null) foreach (var cell in block.HeaderCells) Visit(cell, visit);
                if (block.Rows != null) foreach (var row in block.Rows) foreach (var cell in row) Visit(cell, visit);
                Visit(block.Children, visit);
            }
        }

        private static void Visit(List<Inline> nodes, Action<Inline> visit)
        {
            if (nodes == null) return;
            foreach (Inline node in nodes)
            {
                if (node.Kind == InlineKind.Image) visit(node);
                else Visit(node.Children, visit);
            }
        }
    }
}
