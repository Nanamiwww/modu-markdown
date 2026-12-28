using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CodexMarkdownReader.Core
{
    // Only stable releases from the built-in repository. A release is never a source of
    // commands, destination paths or download URLs.
    internal sealed class ReleaseUpdate
    {
        internal const string Releases = "https://github.com/Nanamiwww/modu-markdown/releases";
        internal const string Latest = "https://api.github.com/repos/Nanamiwww/modu-markdown/releases/latest";
        internal const int MaxArchive = 48 * 1024 * 1024;
        private const string Sums = "SHA256SUMS.txt";
        private const string ProgramName = "ModuMarkdown.exe";
        internal string Version, ZipDigest, SumsDigest;
        internal long ZipSize;
        internal string Archive { get { return "ModuMarkdown-" + Version + "-win.zip"; } }
        internal bool Complete { get { return ZipDigest != null && SumsDigest != null; } }

        [DataContract] private class Feed
        {
            [DataMember(IsRequired=true)] public string tag_name = null;
            [DataMember(IsRequired=true)] public bool draft = false;
            [DataMember(IsRequired=true)] public bool prerelease = false;
            [DataMember] public Asset[] assets = null;
        }
        [DataContract] private class Asset
        {
            [DataMember] public string name = null;
            [DataMember] public string digest = null;
            [DataMember] public long size = 0;
            [DataMember] public string state = null;
        }

        private const string Stable = @"(?:0|[1-9][0-9]{0,4})\.(?:0|[1-9][0-9]{0,4})\.(?:0|[1-9][0-9]{0,4})";
        internal bool IsNewer(string installed)
        {
            if (!Regex.IsMatch(Version ?? "", @"\A" + Stable + @"\z")) return false;
            Match m = Regex.Match(installed ?? "", @"\A(" + Stable + @")(-rc\.[1-9][0-9]*)?\z");
            if (!m.Success) return false;
            int order = new Version(Version).CompareTo(new Version(m.Groups[1].Value));
            return order > 0 || order == 0 && m.Groups[2].Success;
        }

        internal static ReleaseUpdate Parse(byte[] json)
        {
            if (json == null || json.Length > 1024 * 1024) throw new InvalidDataException("版本信息无效。");
            Feed feed;
            using (var stream = new MemoryStream(json))
                feed = (Feed)new DataContractJsonSerializer(typeof(Feed)).ReadObject(stream);
            if (feed == null || feed.draft || feed.prerelease || !Regex.IsMatch(feed.tag_name ?? "", @"\Av" + Stable + @"\z"))
                throw new InvalidDataException("没有可用的正式版信息。");
            var item = new ReleaseUpdate { Version = feed.tag_name.Substring(1) };
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Asset asset in feed.assets ?? new Asset[0])
            {
                if (asset == null || !names.Add(asset.name)) throw new InvalidDataException("发布文件列表有重复。");
                if (asset.state != "uploaded" || !Regex.IsMatch(asset.digest ?? "", @"\Asha256:[0-9A-Fa-f]{64}\z") || asset.size <= 0) continue;
                if (asset.name == item.Archive && asset.size <= MaxArchive)
                { item.ZipDigest = asset.digest.Substring(7); item.ZipSize = asset.size; }
                if (asset.name == Sums && asset.size <= 65536) item.SumsDigest = asset.digest.Substring(7);
            }
            return item;
        }

        internal static bool ValidRedirect(Uri uri)
        {
            return uri != null && uri.IsAbsoluteUri && uri.Scheme == "https" && uri.IsDefaultPort && String.IsNullOrEmpty(uri.UserInfo)
                && (uri.Host == "release-assets.githubusercontent.com" || uri.Host == "objects.githubusercontent.com");
        }

        private static byte[] Fetch(string url, int limit, CancellationToken token)
        {
            Uri uri = new Uri(url);
            for (int count=0; count<4; count++)
            {
                token.ThrowIfCancellationRequested();
                // The inbox framework compiler can otherwise default to obsolete protocols.
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                var request = (HttpWebRequest)WebRequest.Create(uri);
                request.AllowAutoRedirect = false;
                request.UserAgent = "ModuMarkdown-ReleaseCheck";
                request.Timeout = 15000;
                request.ReadWriteTimeout = 15000;
                request.KeepAlive = false;
                request.UseDefaultCredentials = false;
                using (token.Register(request.Abort))
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400)
                    {
                        Uri next;
                        if (url == Latest || !Uri.TryCreate(response.Headers["Location"], UriKind.Absolute, out next) || !ValidRedirect(next))
                            throw new InvalidDataException("下载地址未通过检查。");
                        uri = next;
                        continue;
                    }
                    if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > limit)
                        throw new InvalidDataException("更新文件过大或下载不完整。");
                    using (Stream input = response.GetResponseStream()) return ReadBounded(input, limit, token);
                }
            }
            throw new InvalidDataException("下载重定向次数过多。");
        }

        private static byte[] ReadBounded(Stream input, int limit, CancellationToken token)
        {
            using (var output = new MemoryStream())
            {
                byte[] buffer = new byte[32768];
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (output.Length + n > limit) throw new InvalidDataException("文件尺寸超过限制。");
                    output.Write(buffer, 0, n);
                }
                return output.ToArray();
            }
        }
        internal static ReleaseUpdate Check(CancellationToken token)
        {
            return Parse(Fetch(Latest, 1024 * 1024, token));
        }
        internal byte[] Download(CancellationToken token)
        {
            if (!Complete) throw new InvalidDataException("正式版缺少完整校验信息，请前往发布页核对。");
            string root = Releases + "/download/v" + Version + "/";
            byte[] list = Fetch(root + Sums, 65536, token);
            return Verify(Fetch(root + Archive, (int)ZipSize, token), list, token);
        }

        internal static string Hash(byte[] data)
        {
            using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        // Read exactly one file into memory. No archive entry is ever extracted to its own path.
        internal byte[] Verify(byte[] zip, byte[] sums, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Complete || zip.LongLength != ZipSize || zip.Length > MaxArchive || sums.Length > 65536 ||
                !String.Equals(Hash(sums), SumsDigest, StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(Hash(zip), ZipDigest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("GitHub SHA-256 校验失败，已保留现有版本。");
            int matches = 0;
            foreach (string line in Encoding.ASCII.GetString(sums).Split('\n'))
            {
                string s = line.TrimEnd('\r');
                if (!s.EndsWith("  " + Archive, StringComparison.Ordinal)) continue;
                if (!String.Equals(s, ZipDigest + "  " + Archive, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("发布清单与安装包不一致。");
                matches++;
            }
            if (matches != 1) throw new InvalidDataException("发布清单缺少唯一匹配项。");
            using (var input = new MemoryStream(zip))
            using (var archive = new ZipArchive(input, ZipArchiveMode.Read))
            {
                // Early public packages used a flat root, newer ones use one versioned folder.
                string root = archive.GetEntry(ProgramName) == null ? "墨读-" + Version + "/" : "";
                ZipArchiveEntry exe = null;
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long total = 0;
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string name = entry.FullName;
                    if (!name.StartsWith(root, StringComparison.Ordinal) || name.StartsWith("/",StringComparison.Ordinal) || name.StartsWith("../",StringComparison.Ordinal) || name.StartsWith("./",StringComparison.Ordinal) ||
                        !names.Add(name) || names.Count > 1024 ||
                        name.Length > 240 || name.IndexOfAny(new char[]{ ':','\\','\0' }) >= 0 ||
                        name.Contains("/../") || name.Contains("/./") || name.Contains("//") ||
                        entry.Length > MaxArchive || (total += entry.Length) > 128L*1024*1024)
                        throw new InvalidDataException("安装包目录或大小不符合要求。");
                    if (name == root + ProgramName) exe = entry;
                }
                if (exe == null || exe.Length == 0) throw new InvalidDataException("找不到墨读主程序。");
                using (Stream stream = exe.Open())
                {
                    byte[] result = ReadBounded(stream, (int)exe.Length, token);
                    if (result.Length != exe.Length) throw new InvalidDataException("主程序读取不完整。");
                    return result;
                }
            }
        }

        // A package manager owns both the executable and its uninstall hash.
        // Match directory boundaries, including Scoop's version folders and WinGet aliases.
        internal static string PackageManager(string path)
        {
            string folder = (Path.GetDirectoryName(path) ?? "").Replace('/', '\\') + "\\";
            if (Regex.IsMatch(folder, @"\\apps\\modu-markdown\\(?:current|[0-9]+(?:\.[0-9]+){2})\\\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return "Scoop";
            if (Regex.IsMatch(folder, @"\\Nanamiwww\.ModuMarkdown_[^\\]+\\(?:墨读-[0-9.]+\\)?\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
                folder.EndsWith(@"\WinGet\Links\", StringComparison.OrdinalIgnoreCase)) return "WinGet";
            return null;
        }

        internal string Install(string path, string installed, byte[] program, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            path = Path.GetFullPath(path);
            string manager = PackageManager(path);
            if (manager != null) throw new InvalidOperationException("请通过 " + manager + " 管理此处的墨读版本。");
            string directory = Path.GetDirectoryName(path);
            if (!IsNewer(installed) || Path.GetFileName(path) != ProgramName || new Uri(path).IsUnc ||
                (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(path) & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) != 0)
                throw new InvalidOperationException("请在本地可写文件夹中运行原名主程序，或从发布页下载新版。");
            string id = Guid.NewGuid().ToString("N").Substring(0,12);
            string stage = Path.Combine(directory, ".modu-" + id + ".tmp");
            string prior = Path.Combine(directory, "ModuMarkdown-" + installed + "-" + id + ".previous.exe");
            string gate = Path.Combine(directory, ".modu-updating.lock");
            using (var guard = new FileStream(gate, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                bool created = false;
                try
                {
                    // Windows can report the version resource of a still-loaded image
                    // after another process has already replaced its path. Inspect a fresh
                    // name under the same cross-process gate, never the mapped name.
                    string snapshot = stage + ".check";
                    File.Copy(path, snapshot, false);
                    try
                    {
                        var actual = FileVersionInfo.GetVersionInfo(snapshot);
                        if (actual.ProductVersion != installed || actual.ProductName != "墨读 Markdown")
                            throw new InvalidOperationException("程序文件已经更新或不匹配，请重新打开墨读。");
                    }
                    finally { File.Delete(snapshot); }
                    using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created = true;
                        output.Write(program, 0, program.Length);
                        output.Flush(true);
                    }
                    var info = FileVersionInfo.GetVersionInfo(stage);
                    if (info.ProductVersion != Version || info.ProductName != "墨读 Markdown" || Hash(File.ReadAllBytes(stage)) != Hash(program))
                        throw new InvalidDataException("主程序标识或版本不匹配。");
                    token.ThrowIfCancellationRequested();
                    // A single file-system replacement, with a rollback copy. Do not run a
                    // helper, close editors or touch the portable data and examples.
                    File.Replace(stage, path, prior, true);
                    created = false;
                    return prior;
                }
                finally { if (created) try { File.Delete(stage); } catch (IOException) { } }
            }
        }
    }
}
