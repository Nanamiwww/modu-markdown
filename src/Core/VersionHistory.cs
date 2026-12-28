using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CodexMarkdownReader.Core
{
    internal enum VersionReason : byte { BeforeSave, Saved, BeforeRefresh, Refreshed, BeforeRestore, Manual }

    internal sealed class HistoryEntry
    {
        internal long Ticks;
        internal int Length, CodePage;
        internal VersionReason Reason;
        internal string Error, Note;
        internal string TimeLabel
        {
            get { return new DateTime(Ticks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }
        }
        internal string Label
        {
            get
            {
                if (Error != null) return "无法读取";
                switch (Reason)
                {
                    case VersionReason.BeforeSave: return "保存前";
                    case VersionReason.Saved: return "已保存";
                    case VersionReason.BeforeRefresh: return "刷新前";
                    case VersionReason.Refreshed: return "已刷新";
                    case VersionReason.BeforeRestore: return "恢复前";
                    default: return "手动备份";
                }
            }
        }
    }

    internal sealed class HistoryContent
    {
        internal HistoryEntry Entry;
        internal byte[] Bytes;
        internal string Digest;

        internal DecodedText Decode()
        {
            // Editor-only snapshots contain precisely the buffer, including any leading U+FEFF.
            if (Entry.CodePage < 0)
                return new DecodedText { Text = new UTF8Encoding(false, true).GetString(Bytes), Format = TextFormat.Default() };
            return TextFileCodec.Decode(Bytes, Entry.CodePage);
        }
    }

    // Immutable, individually checksummed records. No index to repair. The document path
    // is used only as a key, never to decide where to write a backup or fetch an attachment.
    internal static class VersionHistory
    {
        internal const int VersionLimit = 30;
        internal const long ByteLimit = 128L * 1024 * 1024;
        internal static bool WithinBudget(int count, long bytes) { return count <= VersionLimit && bytes <= ByteLimit; }
        private const int MaxTextBytes = 64 * 1024 * 1024;
        private const uint Magic = 0x3156484d; // MHV1
        private const int HeaderSize = 4 + 8 + 32 + 1 + 4 + 4;
        private const int DigestSize = 32;
        private static string Root { get { return Path.Combine(AppSettings.DataDirectory, "versions"); } }
        private static string OptOut { get { return Path.Combine(AppSettings.DataDirectory, "versions.off"); } }

        private static bool Exists(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("版本历史目录或文件是重解析点，已停止访问。");
                return true;
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        // Kept separate from settings.ini so older builds cannot wipe a privacy choice.
        // Recheck at every write, including after another process changed the switch.
        internal static bool Enabled { get { return !AppSettings.PrivateSession && !Exists(OptOut); } }

        internal static void SetEnabled(bool enable)
        {
            RequireProfile();
            using (WriteLock())
            {
                if (enable == Enabled) return;
                if (enable)
                {
                    if (new FileInfo(OptOut).Length != 0) throw new IOException("数据目录中的 versions.off 文件包含其他内容，已保留该文件。");
                    File.Delete(OptOut);
                }
                else using (new FileStream(OptOut, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            }
        }

        private static void RequireProfile()
        {
            if (AppSettings.PrivateSession) throw new InvalidOperationException("临时会话不读写版本历史。");
        }

        private static FileStream WriteLock()
        {
            Exists(Root + ".lock");
            return MetadataFiles.Lock(Root);
        }

        private static byte[] Key(string document)
        {
            if (String.IsNullOrEmpty(document)) throw new InvalidOperationException("请先保存文档。");
            string key = Path.GetFullPath(document).ToUpperInvariant();
            using (var sha = SHA256.Create()) return sha.ComputeHash(new UTF8Encoding(false, true).GetBytes(key));
        }

        internal static string Folder(string document)
        {
            RequireProfile();
            Exists(Root);
            string folder = Path.Combine(Root, BitConverter.ToString(Key(document), 0, 12).Replace("-", ""));
            Exists(folder);
            return folder;
        }

        internal static string FileName(string document, HistoryEntry entry)
        {
            return Path.Combine(Folder(document), "v" + entry.Ticks.ToString("x16", CultureInfo.InvariantCulture) + ".mdv");
        }

        private static byte[] Header(HistoryEntry entry, byte[] key)
        {
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer))
            {
                writer.Write(Magic);
                writer.Write(entry.Ticks);
                writer.Write(key);
                writer.Write((byte)entry.Reason);
                writer.Write(entry.CodePage);
                writer.Write(entry.Length);
                return buffer.ToArray();
            }
        }

        private static HistoryEntry ReadHeader(BinaryReader reader, long ticks, byte[] key)
        {
            if (reader.ReadUInt32() != Magic || reader.ReadInt64() != ticks || !reader.ReadBytes(32).SequenceEqual(key))
                throw new InvalidDataException("版本的文件标识或时间不匹配。");
            var entry = new HistoryEntry { Ticks = ticks, Reason = (VersionReason)reader.ReadByte(),
                CodePage = reader.ReadInt32(), Length = reader.ReadInt32() };
            if (entry.Reason > VersionReason.Manual || entry.CodePage < -1 || entry.CodePage > 65535 ||
                entry.Length < 0 || entry.Length > (entry.CodePage < 0 ? MaxTextBytes : TextFileCodec.MaxDocumentBytes) ||
                reader.BaseStream.Length != HeaderSize + (long)entry.Length + DigestSize)
                throw new InvalidDataException("版本长度或格式异常。");
            return entry;
        }

        private static BinaryReader Open(string path)
        {
            Exists(path);
            return new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
        }

        internal static List<HistoryEntry> List(string document)
        {
            var entries = new List<HistoryEntry>();
            if (AppSettings.PrivateSession || String.IsNullOrEmpty(document)) return entries;
            string folder = Folder(document);
            if (!Exists(folder)) return entries;
            byte[] key = Key(document);
            foreach (string file in Directory.EnumerateFiles(folder, "v*.mdv"))
            {
                long ticks;
                string name = Path.GetFileName(file);
                if (name.Length != 21 || !Int64.TryParse(name.Substring(1, 16), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out ticks) || ticks <= 0 || ticks > DateTime.MaxValue.Ticks ||
                    name != "v" + ticks.ToString("x16", CultureInfo.InvariantCulture) + ".mdv") continue;
                if (entries.Count >= 1024) throw new IOException("此文档的版本记录数量异常，请检查数据目录。");
                try
                {
                    using (var reader = Open(file))
                    {
                        var entry = ReadHeader(reader, ticks, key);
                        if (entry.Reason == VersionReason.Manual)
                        {
                            reader.BaseStream.Seek(-DigestSize, SeekOrigin.End);
                            entry.Note = ReadNote(file, reader.ReadBytes(DigestSize));
                        }
                        entries.Add(entry);
                    }
                }
                catch (Exception ex) { entries.Add(new HistoryEntry { Ticks = ticks, Error = ex.Message }); }
            }
            entries.Sort((a, b) => b.Ticks.CompareTo(a.Ticks));
            return entries;
        }

        private static byte[] Digest(byte[] header, byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                sha.TransformBlock(header, 0, header.Length, null, 0);
                sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
                sha.TransformFinalBlock(new byte[0], 0, 0);
                return sha.Hash;
            }
        }

        internal static HistoryContent Read(string document, HistoryEntry entry, string expectedDigest = null)
        {
            RequireProfile();
            byte[] key = Key(document);
            using (var reader = Open(FileName(document, entry)))
            {
                var actual = ReadHeader(reader, entry.Ticks, key);
                byte[] bytes = reader.ReadBytes(actual.Length);
                byte[] digest = Digest(Header(actual, key), bytes);
                if (bytes.Length != actual.Length || !reader.ReadBytes(DigestSize).SequenceEqual(digest))
                    throw new InvalidDataException("版本校验失败，已保留原记录。请选择其他版本。");
                string id = Convert.ToBase64String(digest);
                if (expectedDigest != null && id != expectedDigest) throw new IOException("预览后该版本已更改，请重新打开版本历史。");
                if (actual.Reason == VersionReason.Manual) actual.Note = ReadNote(FileName(document, entry), digest);
                return new HistoryContent { Entry = actual, Bytes = bytes, Digest = id };
            }
        }

        // The .mdv format is unchanged, so earlier readers can still recover the
        // text. A small optional sibling binds its UTF-8 note to the exact record.
        // An orphaned, malformed, or mismatched note never blocks text recovery.
        internal const int MaxNoteLength = 64;

        private static string NotePath(string record) { return Path.ChangeExtension(record, ".mdn"); }

        private static string NormalizeNote(string note)
        {
            string value = (note ?? "").Trim();
            if (value.Length > MaxNoteLength || value.Any(c => Char.IsControl(c) || c == '\u2028' || c == '\u2029'))
                throw new InvalidDataException("请将快照备注限制在单行 64 个字符内。");
            return value;
        }

        private static string ReadNote(string record, byte[] digest)
        {
            try
            {
                string name = NotePath(record);
                if (!Exists(name)) return null;
                using (var input = Open(name))
                {
                    long length = input.BaseStream.Length - 2 * DigestSize;
                    if (length <= 0 || length > MaxNoteLength * 3 || !input.ReadBytes(DigestSize).SequenceEqual(digest)) return null;
                    byte[] bytes = input.ReadBytes((int)length);
                    if (!input.ReadBytes(DigestSize).SequenceEqual(Digest(digest, bytes))) return null;
                    return NormalizeNote(new UTF8Encoding(false, true).GetString(bytes));
                }
            }
            catch (IOException) { return null; }
            catch (InvalidDataException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
        }

        private static void RemoveRecord(string record, HistoryEntry entry)
        {
            // Never delete an unrelated file sharing the note suffix.
            bool hasNote = false;
            if (!String.IsNullOrEmpty(entry.Note))
            {
                using (var reader = Open(record))
                {
                    reader.BaseStream.Seek(-DigestSize, SeekOrigin.End);
                    hasNote = ReadNote(record, reader.ReadBytes(DigestSize)) == entry.Note;
                }
            }
            File.Delete(record);
            if (hasNote) File.Delete(NotePath(record));
        }

        internal static bool CaptureText(string document, VersionReason reason, string text)
        {
            return CaptureTextInternal(document, reason, text, null);
        }

        internal static bool CaptureSnapshot(string document, string text, string note)
        {
            return CaptureTextInternal(document, VersionReason.Manual, text, note);
        }

        private static bool CaptureTextInternal(string document, VersionReason reason, string text, string note)
        {
            if (!Enabled || String.IsNullOrEmpty(document)) return false;
            var utf8 = new UTF8Encoding(false, true);
            if (utf8.GetByteCount(text) > MaxTextBytes) throw new IOException("当前编辑内容超过 64 MiB 的文本备份上限。");
            return CaptureInternal(document, reason, utf8.GetBytes(text), -1, note);
        }

        private static bool SameBytes(byte[] x, byte[] y)
        {
            if (x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
            return true;
        }

        internal static bool Capture(string document, VersionReason reason, byte[] bytes, int codePage)
        {
            return CaptureInternal(document, reason, bytes, codePage, null);
        }

        private static bool CaptureInternal(string document, VersionReason reason, byte[] bytes, int codePage, string note)
        {
            if (!Enabled || String.IsNullOrEmpty(document)) return false;
            note = NormalizeNote(note);
            if (note.Length != 0 && reason != VersionReason.Manual) throw new InvalidOperationException("仅手动快照支持备注。");
            byte[] noteBytes = new UTF8Encoding(false, true).GetBytes(note);
            if (bytes.Length > (codePage < 0 ? MaxTextBytes : TextFileCodec.MaxDocumentBytes))
                throw new IOException("文档超过版本备份的大小上限。");
            using (WriteLock())
            {
                if (!Enabled) return false;
                string folder = Folder(document);
                Directory.CreateDirectory(folder);
                var entries = List(document);
                var latest = entries.FirstOrDefault(e => e.Error == null);
                if (latest != null && latest.Length == bytes.Length && latest.CodePage == codePage &&
                    (reason != VersionReason.Manual || (latest.Reason == reason && (latest.Note ?? "") == note)))
                {
                    try
                    {
                        // A damaged duplicate must never suppress a fresh recovery point.
                        if (SameBytes(Read(document, latest).Bytes, bytes)) return true;
                    }
                    catch (IOException) { }
                    catch (InvalidDataException) { }
                }
                long ticks = DateTime.UtcNow.Ticks;
                if (latest != null && latest.Ticks >= ticks && latest.Ticks - ticks < TimeSpan.TicksPerMinute)
                    ticks = latest.Ticks + 1;
                while (entries.Exists(e => e.Ticks == ticks)) ticks++;
                var entry = new HistoryEntry { Ticks = ticks, Length = bytes.Length, Reason = reason, CodePage = codePage };
                byte[] header = Header(entry, Key(document));
                byte[] digest = Digest(header, bytes);
                string temporary = Path.Combine(folder, Path.GetRandomFileName());
                string record = FileName(document, entry);
                bool created = false, createdNote = false;
                try
                {
                    using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created = true;
                        file.Write(header, 0, header.Length);
                        file.Write(bytes, 0, bytes.Length);
                        file.Write(digest, 0, DigestSize);
                        file.Flush(true);
                    }
                    if (noteBytes.Length != 0)
                    {
                        using (var file = new FileStream(NotePath(record), FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            createdNote = true;
                            file.Write(digest, 0, DigestSize);
                            file.Write(noteBytes, 0, noteBytes.Length);
                            file.Write(Digest(digest, noteBytes), 0, DigestSize);
                            file.Flush(true);
                        }
                    }
                    File.Move(temporary, record);
                    created = createdNote = false;
                }
                finally
                {
                    if (created) try { File.Delete(temporary); } catch (IOException) { }
                    if (createdNote) try { File.Delete(NotePath(record)); } catch (IOException) { }
                }

                // Publish before pruning. Incomplete or unverified records are not deleted automatically.
                int count = 1;
                long total = bytes.Length;
                foreach (var older in entries)
                {
                    if (older.Error != null) continue;
                    count++;
                    total += older.Length;
                    if (WithinBudget(count, total)) continue;
                    try { Read(document, older); }
                    catch (InvalidDataException) { continue; }
                    RemoveRecord(FileName(document, older), older);
                }
                return true;
            }
        }

        // Only remove the versions shown in the confirmation. Concurrent additions survive.
        internal static void Clear(string document, IList<HistoryEntry> shown)
        {
            RequireProfile();
            using (WriteLock())
                foreach (var entry in shown)
                {
                    string path = FileName(document, entry);
                    if (Exists(path)) RemoveRecord(path, entry);
                }
        }

        internal static void CopyToNewFile(string document, HistoryEntry entry, string digest, string target)
        {
            byte[] bytes = Read(document, entry, digest).Bytes;
            string full = Path.GetFullPath(target);
            if (String.Equals(Path.GetFullPath(document), full, StringComparison.OrdinalIgnoreCase) || File.Exists(full))
                throw new IOException("请为副本指定新的文件名。");
            string temporary = TextFileCodec.TemporaryBeside(full);
            bool created = false;
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    file.Write(bytes, 0, bytes.Length);
                    file.Flush(true);
                }
                File.Move(temporary, full);
                created = false;
            }
            finally { if (created) try { File.Delete(temporary); } catch (IOException) { } }
        }
    }
}
