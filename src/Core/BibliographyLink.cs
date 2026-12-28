using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.Core
{
    // Opt-in, document-specific references. Only paths explicitly selected by the
    // user can be remembered; no document text, citation fields or attachments.
    internal sealed class BibliographyLink
    {
        private const int MaxBytes = 65536;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        internal readonly string[] Paths, Hashes;
        internal readonly int[] CodePages;
        internal readonly CitationStyle Style;
        private readonly string documentKey, revision;

        private BibliographyLink(string key, string[] paths, string[] hashes, int[] pages, CitationStyle style, string revision)
        {
            documentKey = key;
            Paths = paths;
            Hashes = hashes;
            CodePages = pages;
            Style = style;
            this.revision = revision;
        }

        internal static bool CanRemember(string path)
        {
            return !AppSettings.PrivateSession && !String.IsNullOrEmpty(path) && LinkPolicy.IsMarkdownPath(path) &&
                LinkPolicy.IsOrdinaryPath(path);
        }

        private static string Key(string document)
        {
            if (!CanRemember(document)) throw new IOException("只能为已保存的本地文档记住文献库关联。");
            return TextFileCodec.Hash(Utf8.GetBytes(Path.GetFullPath(document).ToUpperInvariant()));
        }

        private static void RequireLocal(string path)
        {
            if (!LinkPolicy.IsOrdinaryPath(path)) throw new IOException("路径不在可用的本地磁盘上，或包含重解析点。");
        }

        private static void RequireLibraryPath(string path)
        {
            // Validate the full list before opening the first source. Reject UNC,
            // URLs, drive-relative and alternate stream paths without probing them.
            if (String.IsNullOrWhiteSpace(path) || path.Length < 4 || path.Length > 1024 || path[1] != ':' ||
                path[2] != '\\' || path.IndexOf(':', 2) >= 0 || path.IndexOfAny(new[] { '*', '?', '\0', '\r', '\n', '\t' }) >= 0 ||
                !(path.EndsWith(".bib", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".bibtex", StringComparison.OrdinalIgnoreCase)) ||
                !String.Equals(Path.GetFullPath(path), path, StringComparison.OrdinalIgnoreCase))
                throw new IOException("文献库关联只接受本地 .bib 或 .bibtex 文件的完整路径。");
        }

        private static string Storage(string key, bool create)
        {
            string data = AppSettings.DataDirectory;
            RequireLocal(data);
            if (!Directory.Exists(data))
            {
                if (!create) return null;
                Directory.CreateDirectory(data);
                RequireLocal(data);
            }
            string folder = Path.Combine(data, "bibliographies");
            RequireLocal(folder);
            if (!Directory.Exists(folder))
            {
                if (!create) return null;
                Directory.CreateDirectory(folder);
                RequireLocal(folder);
            }
            string name = BitConverter.ToString(Convert.FromBase64String(key), 0, 12).Replace("-", "");
            string path = Path.Combine(folder, name + ".mbl");
            RequireLocal(path);
            return path;
        }

        private static InvalidDataException Damaged()
        {
            return new InvalidDataException("文献库关联记录校验失败，已保留原记录。请检查数据目录的 bibliographies 文件夹。");
        }

        internal static BibliographyLink Read(string document)
        {
            if (!CanRemember(document)) return null;
            string key = Key(document);
            string file = Storage(key, false);
            if (file == null) return null;
            byte[] bytes;
            try
            {
                using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new BinaryReader(input))
                {
                    if (input.Length > MaxBytes) throw Damaged();
                    bytes = reader.ReadBytes((int)input.Length);
                    if (bytes.Length != input.Length) throw Damaged();
                }
            }
            catch (FileNotFoundException) { return null; }
            string raw = Utf8.GetString(bytes);
            int end = raw.LastIndexOf('\n');
            if (end < 0 || raw.Substring(end + 1) != TextFileCodec.Hash(Utf8.GetBytes(raw.Substring(0, end)))) throw Damaged();
            string[] lines = raw.Substring(0, end).Split('\n');
            int style;
            if (lines.Length < 4 || lines.Length > 19 || lines[0] != "MODU-BIB-1" || lines[1] != key ||
                !Int32.TryParse(lines[2], NumberStyles.None, CultureInfo.InvariantCulture, out style) ||
                !Enum.IsDefined(typeof(CitationStyle), style)) throw Damaged();
            var paths = new string[lines.Length - 3];
            var hashes = new string[paths.Length];
            var pages = new int[paths.Length];
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < paths.Length; i++)
            {
                string[] parts = lines[i + 3].Split('\t');
                if (parts.Length != 3 || !Int32.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out pages[i]) ||
                    pages[i] <= 0 || pages[i] > 65535 || parts[1].Length != 44 || !seen.Add(parts[2])) throw Damaged();
                RequireLibraryPath(parts[2]);
                paths[i] = parts[2];
                hashes[i] = parts[1];
            }
            return new BibliographyLink(key, paths, hashes, pages, (CitationStyle)style, TextFileCodec.Hash(bytes));
        }

        internal Bibliography Restore(string document)
        {
            if (Key(document) != documentKey) throw new IOException("关联记录与当前文档不匹配。");
            foreach (string path in Paths) { RequireLibraryPath(path); RequireLocal(path); }
            return Bibliography.RestoreFiles(this).WithStyle(Style);
        }

        private static void Recheck(string document, BibliographyLink expected)
        {
            var actual = Read(document);
            if ((actual == null ? null : actual.revision) != (expected == null ? null : expected.revision))
                throw new IOException("文献库关联已在其他窗口中更改，请重新打开菜单。");
        }

        internal static void Save(string document, Bibliography library, BibliographyLink expected)
        {
            string key = Key(document);
            string[] paths = library.Paths();
            if (paths.Length == 0 || paths.Length > 16) throw Damaged();
            var text = new StringBuilder("MODU-BIB-1\n" + key + "\n" + ((int)library.Style).ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < paths.Length; i++)
            {
                RequireLibraryPath(paths[i]);
                RequireLocal(paths[i]);
                if (!File.Exists(paths[i])) throw new IOException("文献库文件已移动，未更改原关联。");
                text.Append('\n').Append(library.SourcePage(i).ToString(CultureInfo.InvariantCulture)).Append('\t')
                    .Append(library.SourceHash(i)).Append('\t').Append(paths[i]);
            }
            string record = text.ToString();
            byte[] bytes = Utf8.GetBytes(record + "\n" + TextFileCodec.Hash(Utf8.GetBytes(record)));
            if (bytes.Length > MaxBytes) throw Damaged();
            string file = Storage(key, true);
            RequireLocal(file + ".lock");
            using (MetadataFiles.Lock(file))
            {
                Recheck(document, expected);
                TextFileCodec.WriteAtomic(file, bytes, false, null, delegate
                {
                    if (Key(document) != key || Storage(key, false) != file) throw new IOException("关联保存目标已改变。");
                    Recheck(document, expected);
                });
            }
        }

        internal void Forget(string document)
        {
            if (Key(document) != documentKey) throw new IOException("关联记录与当前文档不匹配。");
            string file = Storage(documentKey, false);
            if (file == null) return;
            RequireLocal(file + ".lock");
            using (MetadataFiles.Lock(file))
            {
                Recheck(document, this);
                RequireLocal(file);
                File.Delete(file);
            }
        }
    }
}
