using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CodexMarkdownReader.Core
{
    // These numeric values are part of the 3.1 file format.
    internal enum ReviewHue { Amber, Green, Blue, Violet, Red }

    internal sealed class ReviewMark
    {
        internal string Id = Guid.NewGuid().ToString("N");
        internal bool Bookmark;
        internal ReviewHue Hue;
        internal bool Underline;
        internal LineReference Anchor;
        internal string Note = "";
        internal string Quote = "";
        internal int Occurrence;
        internal int Line = -1; // Resolved against the open revision, not serialized.

        internal string Serialize()
        {
            string row = String.Join("\t", Id, Bookmark ? "B" : "N", Anchor.Serialize(),
                Occurrence.ToString(CultureInfo.InvariantCulture), AppSettings.Encode(Quote), AppSettings.Encode(Note));
            if (!Underline && Hue == ReviewHue.Amber) return row;
            return row + (Underline ? "\tU" : "\tH") + ((int)Hue).ToString(CultureInfo.InvariantCulture);
        }

        internal static ReviewMark Read(string row)
        {
            string[] fields = row.Split('\t');
            Guid id;
            int occurrence;
            if ((fields.Length != 6 && fields.Length != 7) || !Guid.TryParseExact(fields[0], "N", out id) ||
                (fields[1] != "B" && fields[1] != "N") ||
                !int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out occurrence))
                throw new InvalidDataException("标记记录不完整。");
            var mark = new ReviewMark
            {
                Id = id.ToString("N"), Bookmark = fields[1] == "B", Anchor = LineReference.Read(fields[2]), Occurrence = occurrence,
                Quote = AppSettings.Decode(fields[4]), Note = AppSettings.Decode(fields[5])
            };
            if (mark.Anchor == null || mark.Quote.Length > 512 || mark.Note.Length > 8192 ||
                AppSettings.Encode(mark.Quote) != fields[4] || AppSettings.Encode(mark.Note) != fields[5])
                throw new InvalidDataException("书签或批注记录损坏。");
            if (fields.Length == 7)
            {
                string style = fields[6];
                if (mark.Bookmark || style.Length != 2 || (style[0] != 'U' && style[0] != 'H') ||
                    style[1] < '0' || style[1] > '0' + (int)ReviewHue.Red)
                    throw new InvalidDataException("无法识别批注样式。");
                mark.Underline = style[0] == 'U';
                mark.Hue = (ReviewHue)(style[1] - '0');
            }
            return mark;
        }
    }

    // The document is only used to derive a key. No write ever targets its directory.
    internal static class ReviewMarks
    {
        private const string LegacyHeader = "ModuMarks 1";
        private const string Header = "ModuMarks 2";
        private const int SizeLimit = 16 * 1024 * 1024;

        internal static string StorePath(string path)
        {
            return LegacyStorePath(path) + "31";
        }

        internal static string LegacyStorePath(string path)
        {
            string key = TextFileCodec.Hash(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant()));
            return Path.Combine(AppSettings.DataDirectory, "annotations", key.TrimEnd('=').Replace('/', '_').Replace('+', '-') + ".marks");
        }

        internal static List<ReviewMark> Load(string path)
        {
            if (AppSettings.PrivateSession || String.IsNullOrEmpty(path)) return new List<ReviewMark>();
            string file;
            return LoadCurrent(path, out file);
        }

        // Fork on first write. Older readers can still use their untouched .marks
        // files. An empty or unreadable 3.1 store must never resurrect legacy marks.
        private static List<ReviewMark> LoadCurrent(string path, out string file)
        {
            file = StorePath(path);
            List<ReviewMark> current = ReadFile(file);
            if (current != null) return current;
            file = LegacyStorePath(path);
            return ReadFile(file) ?? new List<ReviewMark>();
        }

        private static List<ReviewMark> ReadFile(string file)
        {
            List<ReviewMark> marks = new List<ReviewMark>();
            try
            {
                using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(input, new UTF8Encoding(true, true), false))
                {
                    if (input.Length > SizeLimit) throw new IOException("标记记录超过 16 MB，未改写原文件。");
                    string header;
                    do { header = reader.ReadLine(); } while (header != null && String.IsNullOrWhiteSpace(header));
                    if (header != Header && header != LegacyHeader) throw new InvalidDataException("无法识别书签和批注文件。");
                    HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
                    string row;
                    while ((row = reader.ReadLine()) != null)
                    {
                        if (String.IsNullOrWhiteSpace(row)) continue;
                        ReviewMark mark = ReviewMark.Read(row);
                        if (!ids.Add(mark.Id)) throw new InvalidDataException("批注文件包含重复记录。");
                        marks.Add(mark);
                    }
                }
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (DecoderFallbackException ex) { throw new InvalidDataException("标记记录编码损坏。", ex); }
            return marks;
        }

        // Coordinate the first snapshot with running 3.0 instances.
        private static IDisposable LockLegacy(string path, string file)
        {
            if (File.Exists(file)) return null;
            string legacy = LegacyStorePath(path);
            return File.Exists(legacy) ? MetadataFiles.Lock(legacy) : null;
        }

        internal static string BackupAndRebuild(string path)
        {
            if (AppSettings.PrivateSession || String.IsNullOrEmpty(path)) throw new InvalidOperationException("当前文档仅支持临时标记。");
            string file = StorePath(path);
            using (MetadataFiles.Lock(file))
            using (LockLegacy(path, file))
            {
                string damaged = null;
                try { LoadCurrent(path, out damaged); return null; }
                catch (InvalidDataException)
                {
                    string backup = MetadataFiles.Backup(damaged);
                    try { TextFileCodec.WriteAtomic(file, Encoding.UTF8.GetBytes(Header + Environment.NewLine), false); }
                    catch (Exception ex) { throw new IOException(ex.Message + "\n原文件备份位于 " + backup, ex); }
                    return backup;
                }
            }
        }

        // Re-read under the lock so independent edits in multiple windows compose.
        // A divergent edit to the same mark is never silently overwritten.
        internal static List<ReviewMark> Save(string path, ReviewMark original, params ReviewMark[] additions)
        {
            if (AppSettings.PrivateSession || String.IsNullOrEmpty(path)) throw new InvalidOperationException("当前文档仅支持临时标记。");
            string file = StorePath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            using (MetadataFiles.Lock(file))
            using (LockLegacy(path, file))
            {
                List<ReviewMark> marks = Load(path);
                if (original != null)
                {
                    var stored = marks.Find(m => m.Id == original.Id);
                    if (stored == null || stored.Serialize() != original.Serialize())
                        throw new IOException("另一窗口已修改该标记。请重新打开标记列表后再试。");
                    marks.Remove(stored);
                }
                if (additions != null)
                {
                    var ids = new HashSet<string>(StringComparer.Ordinal);
                    foreach (ReviewMark mark in marks) ids.Add(mark.Id);
                    foreach (ReviewMark mark in additions)
                    {
                        var checkedMark = ReviewMark.Read(mark.Serialize());
                        if (checkedMark.Quote != mark.Quote || checkedMark.Note != mark.Note || checkedMark.Id != mark.Id)
                            throw new InvalidDataException("标记包含无法完整保存的字符。");
                        if (!ids.Add(mark.Id)) throw new InvalidDataException("同一标记已保存。");
                        if (mark.Bookmark && marks.Exists(m => m.Bookmark && m.Anchor.Serialize() == mark.Anchor.Serialize()))
                            throw new IOException("此行已有书签，请先刷新标记列表。");
                        marks.Add(mark);
                    }
                }
                StringBuilder text = new StringBuilder(Header).AppendLine();
                foreach (ReviewMark mark in marks) text.AppendLine(mark.Serialize());
                byte[] data = Encoding.UTF8.GetBytes(text.ToString());
                if (data.Length > SizeLimit) throw new IOException("当前文档的标记文件已达 16 MB，请先移除不需要的标记。");
                TextFileCodec.WriteAtomic(file, data, false);
                return marks;
            }
        }
    }
}
