using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media.Imaging;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.Rendering
{
    internal sealed class DocumentImage
    {
        public string Path;
        public bool Inside;
        public long Length;
        public int Occurrences;
        public DateTime Written;
        internal long Revision;
        private string fingerprint;

        internal void SealAttachment() { SealChecked(null); }
        internal void SealChecked(Action<long> checkpoint)
        {
            if (!MetadataCurrent()) throw new IOException("附件在确认后发生变化，请重新检查。");
            string hash=FileRevision.FingerprintChecked(Path,Length,checkpoint);
            if (!MetadataCurrent() || (fingerprint!=null && fingerprint!=hash))
                throw new IOException("附件在核对时发生变化，请重新检查。");
            fingerprint=hash;
        }

        internal void CopyVerified(Stream output,Action<long> checkpoint)
        {
            if (fingerprint==null || !MetadataCurrent()) throw new IOException("附件已变更或不可读取。");
            using (var input=new FileStream(Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan))
            {
                if (FileRevision.Digest(input,Length,checkpoint,output)!=fingerprint || !MetadataCurrent())
                    throw new IOException("附件在打包时发生变化，已取消写入。");
            }
        }

        private bool MetadataCurrent()
        {
            FileInfo info=new FileInfo(Path);
            return LinkPolicy.IsOrdinaryPath(Path) && info.Exists && info.Length==Length &&
                info.LastWriteTimeUtc==Written && (Revision==0 || Revision==FileRevision.ChangeTime(Path));
        }

        internal bool SealPicture(Action<long> checkpoint)
        {
            if (Length<=0 || Length>ImageCache.MaxFileBytes) return false;
            try { SealChecked(checkpoint);return true; }
            catch(IOException) { return false; }
            catch(UnauthorizedAccessException) { return false; }
        }

        internal bool IsSelectedImage()
        {
            try { return fingerprint!=null && MetadataCurrent(); }
            catch(IOException) { return false; }
            catch(UnauthorizedAccessException) { return false; }
        }

        internal bool Current()
        {
            try
            {
                return MetadataCurrent() && (fingerprint==null || fingerprint==FileRevision.Fingerprint(Path,Length));
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }

    // Walk exactly the document tree being exported, including table cells and referenced footnotes.
    internal static class DocumentImages
    {
        internal static List<DocumentImage> Collect(MarkdownDocument document, string directory, bool attachments = false)
        {
            var list = new List<DocumentImage>();
            var byPath = new Dictionary<string, DocumentImage>(StringComparer.OrdinalIgnoreCase);
            string root = String.IsNullOrEmpty(directory) ? null : Path.GetFullPath(directory).TrimEnd('\\') + "\\";
            Action<Inline> visit = delegate(Inline node)
            {
                if (node.Kind != (attachments ? InlineKind.Link : InlineKind.Image)) return;
                LinkTarget link = LinkPolicy.Resolve(node.Href, directory);
                if (link.Kind != LinkKind.LocalFile && !(attachments && link.Kind == LinkKind.MarkdownFile)) return;
                if (attachments && (link.Safety != FileSafety.Safe || !LinkPolicy.IsOrdinaryPath(link.Path))) return;
                DocumentImage item;
                if (!byPath.TryGetValue(link.Path, out item))
                {
                    FileInfo info = new FileInfo(link.Path);
                    if (!info.Exists) return;
                    item = new DocumentImage { Path = link.Path, Length = info.Length, Written = info.LastWriteTimeUtc, Revision = FileRevision.ChangeTime(link.Path),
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

        // Include links that require confirmation and cannot be packed as attachments.
        internal static bool References(MarkdownDocument document,string directory,string output)
        {
            bool found=false;
            Action<Inline> check=delegate(Inline item)
            {
                if (found) return;
                LinkTarget target=LinkPolicy.Resolve(item.Href,directory);
                found=target.Path!=null && String.Equals(target.Path,output,StringComparison.OrdinalIgnoreCase);
            };
            Visit(document.Blocks,check);
            foreach(var note in document.UsedFootnotes) Visit(note.Blocks,check);
            return found;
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
                if (node.Kind == InlineKind.Image || node.Kind == InlineKind.Link) visit(node);
                if (node.Kind != InlineKind.Image) Visit(node.Children, visit);
            }
        }
    }
}
