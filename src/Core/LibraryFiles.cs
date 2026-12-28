using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.Core
{
    internal static class LibraryFiles
    {
        internal const int MaxBytes = 2 * 1024 * 1024;
        internal const FileAttributes Excluded = FileAttributes.Hidden | FileAttributes.System |
            FileAttributes.ReparsePoint | FileAttributes.Offline;

        // Do not probe UNC, device or mapped network paths. Re-check parents at use time.
        internal static bool Local(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || LinkPolicy.IsDevicePath(path) ||
                path.Length < 3 || path[1] != ':' || (path[2] != '\\' && path[2] != '/')) return false;
            try
            {
                path = Path.GetFullPath(path);
                if (LinkPolicy.IsDevicePath(path)) return false;
                DriveType drive = new DriveInfo(path.Substring(0, 3)).DriveType;
                return (drive == DriveType.Fixed || drive == DriveType.Removable || drive == DriveType.Ram ||
                    drive == DriveType.CDRom) && LinkPolicy.IsOrdinaryPath(path);
            }
            catch (Exception) { return false; }
        }

        internal static string Folder(string path)
        {
            if (!Local(path)) return null;
            string full = Path.GetFullPath(path);
            if (full.Length > 3) full = full.TrimEnd('\\');
            if (!Directory.Exists(full) || !AllowedDirectory(full)) return null;
            return full;
        }

        private static bool AllowedDirectory(string path)
        {
            if (path.Length == 3) return true;
            string name = Path.GetFileName(path);
            return !name.StartsWith(".", StringComparison.Ordinal) && !String.Equals(name, "node_modules", StringComparison.OrdinalIgnoreCase)
                && (File.GetAttributes(path) & (Excluded | FileAttributes.Directory)) == FileAttributes.Directory;
        }

        internal static bool Inside(string root, string path)
        {
            return !String.IsNullOrEmpty(root) && !String.IsNullOrEmpty(path) &&
                path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        internal static string DisplayName(string folder)
        {
            int pos = folder.LastIndexOf('\\');
            return pos < 0 || pos == folder.Length - 1 ? folder : folder.Substring(pos + 1);
        }

        internal static bool CanOpen(string path, string root = null)
        {
            try
            {
                if (!LinkPolicy.IsMarkdownPath(path) || !Local(path)) return false;
                path = Path.GetFullPath(path);
                if (Path.GetFileName(path).StartsWith(".", StringComparison.Ordinal)) return false;
                root = root == null ? Path.GetDirectoryName(path) : Path.GetFullPath(root);
                if (root.Length > 3) root = root.TrimEnd('\\');
                if (!Inside(root, path) || !AllowedDirectory(root)) return false;
                int next = root.Length;
                while ((next = path.IndexOf('\\', next + 1)) >= 0)
                    if (!AllowedDirectory(path.Substring(0, next))) return false;
                return (File.GetAttributes(path) & (Excluded | FileAttributes.Directory)) == 0;
            }
            catch (Exception) { return false; }
        }

        internal static string ReadText(string path, CancellationToken cancel, string root = null)
        {
            cancel.ThrowIfCancellationRequested();
            if (!CanOpen(path, root)) return null;
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long length = stream.Length;
                if (length > MaxBytes) return null;
                byte[] bytes = new byte[length];
                int pos = 0;
                while (pos < bytes.Length)
                {
                    cancel.ThrowIfCancellationRequested();
                    int read = stream.Read(bytes, pos, Math.Min(65536, bytes.Length - pos));
                    if (read == 0) return null;
                    pos += read;
                }
                if (stream.Length != length) return null;
                string text = TextFileCodec.Decode(bytes, 0).Text;
                return text.IndexOf('\0') >= 0 ? null : text;
            }
        }

        // Without an open library only permit siblings and subfolders of the current document.
        internal static string Beside(string source, string target, out string fragment)
        {
            string path;
            fragment = null;
            if (String.IsNullOrEmpty(source) || !WikiLinks.Parts(target, out path, out fragment)) return null;
            try
            {
                string folder = Path.GetDirectoryName(source);
                if (path.Length == 0) return source;
                if (!LinkPolicy.IsMarkdownPath(path)) path += ".md";
                string full = Path.GetFullPath(Path.Combine(folder, path));
                return Inside(folder, full) && CanOpen(full, folder) ? full : null;
            }
            catch (Exception) { return null; }
        }
    }

    // Serialize updates across processes, with a short bounded retry for transient contention.
    internal static class MetadataFiles
    {
        internal static FileStream Lock(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            for (int attempt = 0; ; attempt++)
            {
                try { return new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException ex)
                {
                    int error = ex.HResult & 65535;
                    if (attempt >= 3 || (error != 32 && error != 33)) throw;
                    Thread.Sleep(12 * (attempt + 1));
                }
            }
        }

        internal static string Backup(string file)
        {
            // Do not append another GUID to an already hashed 49-character mark name.
            string backup = Path.Combine(Path.GetDirectoryName(file), Path.GetRandomFileName() + ".bak");
            File.Copy(file, backup, false);
            return backup;
        }
    }

    // Store user choices only. Neither queries, document text nor the link graph leave memory.
    internal sealed class LibraryPreferences
    {
        private const int Limit = 8 * 1024 * 1024;
        internal readonly List<string> Recent = new List<string>();
        internal readonly HashSet<string> Favorites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static string Storage { get { return Path.Combine(AppSettings.DataDirectory, "library.ini"); } }
        private readonly Dictionary<string, bool> stars = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> remembered = new List<string>();
        private bool clear;
        internal bool Pending { get { return clear || remembered.Count != 0 || stars.Count != 0; } }
        internal string LastError { get; private set; }
        internal bool Damaged { get; private set; }

        private static string ValidPath(string path)
        {
            if (String.IsNullOrEmpty(path) || path.Length < 3 || path.Length > 32767 ||
                !(path[0] >= 'A' && path[0] <= 'Z' || path[0] >= 'a' && path[0] <= 'z') ||
                path[1] != ':' || path[2] != '\\' || path.IndexOf(':', 2) >= 0 ||
                path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.IndexOfAny(new[] { '?', '*' }) >= 0) return null;
            foreach (char c in path)
                if (Char.IsControl(c) || c == '\u061c' || c == '\u200e' || c == '\u200f' ||
                    (c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069')) return null;
            try
            {
                path = Path.GetFullPath(path);
                return path.Length > 3 ? path.TrimEnd('\\') : path;
            }
            catch (Exception) { return null; }
        }

        private static LibraryPreferences ReadCurrent()
        {
            var result = new LibraryPreferences();
            FileStream input;
            try { input = new FileStream(Storage, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
            catch (FileNotFoundException) { return result; }
            catch (DirectoryNotFoundException) { return result; }
            using (input)
            using (var reader = new StreamReader(input, new UTF8Encoding(true, true), false))
            {
                if (input.Length > Limit) throw new IOException("资料库记录超过 8 MB，未改写原文件。");
                try
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (String.IsNullOrWhiteSpace(line)) continue;
                        if (line.Length < 3 || line[1] != '=' || (line[0] != 'R' && line[0] != 'F'))
                            throw new InvalidDataException("资料库记录格式无法识别。");
                        string raw = AppSettings.Decode(line.Substring(2));
                        string path = ValidPath(raw);
                        if (path == null || AppSettings.Encode(raw) != line.Substring(2) ||
                            (line[0] == 'F' && !LinkPolicy.IsMarkdownPath(path)))
                            throw new InvalidDataException("资料库路径记录损坏。");
                        if (line[0] == 'F') result.Favorites.Add(path);
                        else if (result.Recent.Count < 10 && !result.Recent.Exists(p => String.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
                            result.Recent.Add(path);
                    }
                }
                catch (DecoderFallbackException ex) { throw new InvalidDataException("资料库记录编码损坏。", ex); }
            }
            return result;
        }

        private static void Prepend(List<string> list, string path)
        {
            list.RemoveAll(item => String.Equals(path, item, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, path);
            if (list.Count > 10) list.RemoveRange(10, list.Count - 10);
        }

        private void Apply(LibraryPreferences current)
        {
            if (clear) current.Recent.Clear();
            for (int i = remembered.Count - 1; i >= 0; i--) Prepend(current.Recent, remembered[i]);
            foreach (var pair in stars)
                if (pair.Value) current.Favorites.Add(pair.Key); else current.Favorites.Remove(pair.Key);
        }

        private void Show(LibraryPreferences current)
        {
            Recent.Clear();
            Recent.AddRange(current.Recent);
            Favorites.Clear();
            Favorites.UnionWith(current.Favorites);
        }

        internal bool Load()
        {
            if (AppSettings.PrivateSession) return true;
            try
            {
                LibraryPreferences current = ReadCurrent();
                Apply(current);
                Show(current);
                if (!Pending) LastError = null;
                Damaged = false;
                return true;
            }
            catch (Exception ex) { return Failure(ex); }
        }

        internal bool Remember(string path)
        {
            path = ValidPath(path);
            if (path == null) return Failure(new IOException("此路径无法记录。"));
            Prepend(Recent, path);
            if (AppSettings.PrivateSession) return true;
            Prepend(remembered, path);
            return Retry();
        }

        internal void ForgetHistory() { Recent.Clear(); remembered.Clear(); }

        internal bool ClearRecent()
        {
            ForgetHistory();
            if (AppSettings.PrivateSession) return true;
            clear = true;
            return Retry();
        }

        internal bool Star(string path, bool add)
        {
            path = ValidPath(path);
            if (path == null || !LinkPolicy.IsMarkdownPath(path)) return Failure(new IOException("此路径无法收藏。"));
            if (add) Favorites.Add(path); else Favorites.Remove(path);
            if (AppSettings.PrivateSession) return true;
            stars[path] = add;
            return Retry();
        }

        private bool Failure(Exception error)
        {
            Damaged = error is InvalidDataException;
            LastError = error.Message;
            return false;
        }

        internal bool Retry() { string ignored; return Save(false, out ignored); }
        internal bool BackupAndRebuild(out string backup) { return Save(true, out backup); }

        private bool Save(bool rebuild, out string backup)
        {
            backup = null;
            if (AppSettings.PrivateSession) return true;
            if (!Pending && !rebuild) return Load();
            try
            {
                using (MetadataFiles.Lock(Storage))
                {
                    LibraryPreferences current;
                    try { current = ReadCurrent(); }
                    catch (InvalidDataException)
                    {
                        if (!rebuild) throw;
                        backup = MetadataFiles.Backup(Storage);
                        current = new LibraryPreferences();
                    }
                    Apply(current);
                    if (Pending || backup != null)
                    {
                        var text = new StringBuilder();
                        foreach (string path in current.Recent) text.AppendLine("R=" + AppSettings.Encode(path));
                        foreach (string path in current.Favorites) text.AppendLine("F=" + AppSettings.Encode(path));
                        byte[] data = Encoding.UTF8.GetBytes(text.ToString());
                        if (data.Length > Limit) throw new IOException("资料库记录超过 8 MB，未改写原文件。");
                        TextFileCodec.WriteAtomic(Storage, data, false);
                    }
                    Show(current);
                    clear = false;
                    stars.Clear();
                    remembered.Clear();
                    LastError = null;
                    Damaged = false;
                    return true;
                }
            }
            catch (Exception ex) { return Failure(ex); }
        }
    }
}
