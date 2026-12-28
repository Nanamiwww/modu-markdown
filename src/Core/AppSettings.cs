using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Core
{
    public enum ViewMode { Split, Source, Preview }
    public enum SidebarTab { Outline, Recent, Library }

    /// <summary>Per-user settings stored as a small UTF-8 key=value file. Unknown keys are ignored.</summary>
    public sealed class AppSettings
    {
        public const int MaxRecentFiles = 15;

        public ThemeMode Theme = ThemeMode.System;
        public bool SyncScroll = true;
        public bool WrapSource = true;
        public bool LineNumbers;
        public ViewMode View = ViewMode.Split;
        public bool SidebarVisible = true;
        public SidebarTab Sidebar = SidebarTab.Outline;
        public double SidebarWidth = 248;
        public double Width = 1320;
        public double Height = 840;
        public double Left = Double.NaN;
        public double Top = Double.NaN;
        public double SplitRatio = 0.5;
        public bool Maximized;
        public bool SuppressDefaultAppReminder;
        public bool OpenLastFileOnStartup = true;
        public int Zoom = 100;
        public int ReadingWidth = 860;
        public bool ReopenTabs = true;
        public int ReadingTypeface, PageInset = 40, Leading = 170, ParagraphGap = 14;
        internal string AccentColor = "", ReadingFamily = "", SourceFamily = "", ShortcutBindings = "";
        internal double ReadingFontSize = 15.5, SourceFontSize = 14;
        private ShortcutSet shortcuts;
        internal ShortcutSet Shortcuts
        {
            get
            {
                if (shortcuts == null || shortcuts.Original != ShortcutBindings) shortcuts = new ShortcutSet(ShortcutBindings);
                return shortcuts;
            }
        }
        public string SessionTabs = "";
        internal int HistoryEpoch;
        public string LastFile = "";
        public string LastDirectory = "";
        private List<string> recentFiles = new List<string>();
        public IList<string> RecentFiles { get { return recentFiles.AsReadOnly(); } }
        private readonly List<Action<List<string>>> recentEdits = new List<Action<List<string>>>();
        private HashSet<string> originalPreferences;
        private bool lastDocumentSelected, clearSessionRequested;

        public AppSettings()
        {
            originalPreferences = new HashSet<string>(PreferenceLines(), StringComparer.Ordinal);
        }

        // The in-process regression harness redirects settings without touching a user's profile.
        internal static string TestDataDirectory = null;
        internal static string ProfileDirectory;
        internal static bool PrivateSession;
        internal static bool BackgroundWrites;

        internal static void ConfigureStorage(string directory, bool portable, bool ephemeral)
        {
            PrivateSession = ephemeral;
            string home = AppDomain.CurrentDomain.BaseDirectory;
            if (ephemeral) return;
            if (String.IsNullOrWhiteSpace(directory) && (portable || File.Exists(Path.Combine(home, "portable.flag"))))
                directory = Path.Combine(home, "data");
            if (String.IsNullOrWhiteSpace(directory))
                directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexMarkdownReader");
            string target = Path.GetFullPath(directory);
            Directory.CreateDirectory(target);
            string probe = Path.Combine(target, Guid.NewGuid().ToString("N") + ".tmp");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            ProfileDirectory = target;
        }
        public static string DataDirectory { get { return TestDataDirectory ?? ProfileDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexMarkdownReader"); } }
        public static string SettingsPath { get { return Path.Combine(DataDirectory, "settings.ini"); } }

        public static AppSettings Load()
        {
            if (PrivateSession) return new AppSettings();
            try { return ReadCurrent(); }
            catch { return new AppSettings(); }
        }

        private static AppSettings ReadCurrent()
        {
            AppSettings value = new AppSettings();
            try
            {
                using (FileStream file = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader reader = new StreamReader(file, Encoding.UTF8))
                {
                    List<string> lines = new List<string>();
                    string line;
                    while ((line = reader.ReadLine()) != null) lines.Add(line);
                    value.Apply(lines.ToArray());
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            value.Normalize();
            value.originalPreferences = new HashSet<string>(value.PreferenceLines(), StringComparer.Ordinal);
            return value;
        }

        private void Apply(string[] lines)
        {
            bool legacyHideSource = false, sawView = false;
            foreach (string line in lines)
            {
                int p = line.IndexOf('=');
                if (p <= 0) continue;
                string key = line.Substring(0, p).Trim();
                string raw = line.Substring(p + 1).Trim();
                double number;
                bool flag;
                int integer;
                switch (key)
                {
                    case "Theme": { ThemeMode mode; if (Enum.TryParse<ThemeMode>(raw, true, out mode)) Theme = mode; break; }
                    case "View": { ViewMode mode; if (Enum.TryParse<ViewMode>(raw, true, out mode)) { View = mode; sawView = true; } break; }
                    case "Sidebar": { SidebarTab tab; if (Enum.TryParse<SidebarTab>(raw, true, out tab)) Sidebar = tab; break; }
                    case "LineNumbers": if (Boolean.TryParse(raw, out flag)) LineNumbers = flag; break;
                    case "WrapSource": if (Boolean.TryParse(raw, out flag)) WrapSource = flag; break;
                    case "SyncScroll": if (Boolean.TryParse(raw, out flag)) SyncScroll = flag; break;
                    case "HideSource": if (Boolean.TryParse(raw, out flag)) legacyHideSource = flag; break;
                    case "SidebarVisible": if (Boolean.TryParse(raw, out flag)) SidebarVisible = flag; break;
                    case "SidebarWidth": if (TryDouble(raw, out number)) SidebarWidth = number; break;
                    case "Width": if (TryDouble(raw, out number)) Width = number; break;
                    case "Height": if (TryDouble(raw, out number)) Height = number; break;
                    case "Left": if (TryDouble(raw, out number)) Left = number; break;
                    case "Top": if (TryDouble(raw, out number)) Top = number; break;
                    case "SplitRatio": if (TryDouble(raw, out number)) SplitRatio = number; break;
                    case "Maximized": if (Boolean.TryParse(raw, out flag)) Maximized = flag; break;
                    case "SuppressDefaultAppReminder": if (Boolean.TryParse(raw, out flag)) SuppressDefaultAppReminder = flag; break;
                    case "OpenLastFileOnStartup": if (Boolean.TryParse(raw, out flag)) OpenLastFileOnStartup = flag; break;
                    case "Zoom": if (Int32.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out integer)) Zoom = integer; break;
                    case "ReadingWidth": if (Int32.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out integer)) ReadingWidth = integer; break;
                    case "SessionTabs": SessionTabs = Decode(raw); break;
                    case "ReopenTabs": if (Boolean.TryParse(raw, out flag)) ReopenTabs = flag; break;
                    case "ReadingTypeface": if (Int32.TryParse(raw, out integer)) ReadingTypeface = Math.Max(0, Math.Min(3, integer)); break;
                    case "AccentColor": AccentColor = raw.Length <= 7 ? raw : ""; break;
                    case "ReadingFamily": ReadingFamily = raw.Length <= 512 ? Decode(raw) : ""; break;
                    case "SourceFamily": SourceFamily = raw.Length <= 512 ? Decode(raw) : ""; break;
                    case "ReadingFontSize": if (TryDouble(raw, out number)) ReadingFontSize = Clamp(number, 12, 32, 15.5); break;
                    case "SourceFontSize": if (TryDouble(raw, out number)) SourceFontSize = Clamp(number, 10, 28, 14); break;
                    case "ShortcutBindings": ShortcutBindings = raw.Length <= 4096 ? Decode(raw) : ""; break;
                    case "PageInset": if (Int32.TryParse(raw, out integer)) PageInset = Math.Max(8, Math.Min(90, integer)); break;
                    case "Leading": if (Int32.TryParse(raw, out integer)) Leading = Math.Max(120, Math.Min(240, integer)); break;
                    case "ParagraphGap": if (Int32.TryParse(raw, out integer)) ParagraphGap = Math.Max(0, Math.Min(48,integer)); break;
                    case "LastFile": LastFile = Decode(raw); break;
                    case "LastDirectory": LastDirectory = Decode(raw); break;
                    case "Recent": { string path = Decode(raw); if (path.Length > 0) recentFiles.Add(path); break; }
                }
            }
            // v1.11 and earlier stored "HideSource"; map it onto the new view modes.
            if (!sawView && legacyHideSource) View = ViewMode.Preview;
        }

        private static bool TryDouble(string raw, out double value)
        {
            return Double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private void Normalize()
        {
            Width = Clamp(Width, 760, 4000, 1320);
            Height = Clamp(Height, 520, 3000, 840);
            SplitRatio = Clamp(SplitRatio, 0.18, 0.82, 0.5);
            SidebarWidth = Clamp(SidebarWidth, 180, 480, 248);
            if (!IsFinite(Left) || !IsFinite(Top)) { Left = Double.NaN; Top = Double.NaN; }
            Zoom = Math.Max(50, Math.Min(250, Zoom));
            if (ReadingWidth != 0) ReadingWidth = Math.Max(560, Math.Min(1600, ReadingWidth));
            List<string> unique = new List<string>();
            foreach (string path in RecentFiles)
            {
                if (String.IsNullOrWhiteSpace(path)) continue;
                bool exists = false;
                foreach (string item in unique) if (String.Equals(item, path, StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
                if (!exists) unique.Add(path);
                if (unique.Count >= MaxRecentFiles) break;
            }
            recentFiles = unique;
        }

        internal void SetLastDocument(string path)
        {
            LastFile = path;
            LastDirectory = String.IsNullOrEmpty(path) ? "" : Path.GetDirectoryName(path);
            // Reopening the same path is a new action, even when another process chose a file in between.
            lastDocumentSelected = true;
        }

        public void AddRecent(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return;
            EditRecents(delegate(List<string> files)
            {
                files.RemoveAll(delegate(string item) { return String.Equals(item, path, StringComparison.OrdinalIgnoreCase); });
                files.Insert(0, path);
                if (files.Count > MaxRecentFiles) files.RemoveRange(MaxRecentFiles, files.Count - MaxRecentFiles);
            });
        }

        public void RemoveRecent(string path)
        {
            EditRecents(delegate(List<string> files) { files.RemoveAll(delegate(string item) { return String.Equals(item, path, StringComparison.OrdinalIgnoreCase); }); });
        }

        public void ClearRecent()
        {
            HistoryEpoch++;
            clearSessionRequested=true;
            SessionTabs="";
            SetLastDocument("");
            recentEdits.Clear();
            EditRecents(delegate(List<string> files) { files.Clear(); });
        }

        private void EditRecents(Action<List<string>> edit)
        {
            edit(recentFiles);
            recentEdits.Add(edit);
        }

        private List<string> PreferenceLines()
        {
            List<string> lines = new List<string>();
            lines.Add("Theme=" + Theme.ToString());
            lines.Add("View=" + View.ToString());
            lines.Add("HideSource=" + (View == ViewMode.Preview).ToString());
            lines.Add("LineNumbers=" + LineNumbers.ToString());
            lines.Add("WrapSource=" + WrapSource.ToString());
            lines.Add("SyncScroll=" + SyncScroll.ToString());
            lines.Add("SidebarVisible=" + SidebarVisible.ToString());
            lines.Add("Sidebar=" + Sidebar.ToString());
            lines.Add("SidebarWidth=" + SidebarWidth.ToString(CultureInfo.InvariantCulture));
            lines.Add("Width=" + Width.ToString(CultureInfo.InvariantCulture));
            lines.Add("Height=" + Height.ToString(CultureInfo.InvariantCulture));
            lines.Add("Left=" + Left.ToString(CultureInfo.InvariantCulture));
            lines.Add("Top=" + Top.ToString(CultureInfo.InvariantCulture));
            lines.Add("SplitRatio=" + SplitRatio.ToString(CultureInfo.InvariantCulture));
            lines.Add("Maximized=" + Maximized.ToString());
            lines.Add("SuppressDefaultAppReminder=" + SuppressDefaultAppReminder.ToString());
            lines.Add("OpenLastFileOnStartup=" + OpenLastFileOnStartup.ToString());
            lines.Add("Zoom=" + Zoom.ToString(CultureInfo.InvariantCulture));
            lines.Add("ReadingWidth=" + ReadingWidth.ToString(CultureInfo.InvariantCulture));
            lines.Add("SessionTabs=" + Encode(SessionTabs));
            lines.Add("ReopenTabs=" + ReopenTabs);
            lines.Add("ReadingTypeface=" + ReadingTypeface);
            lines.Add("AccentColor=" + AccentColor);
            lines.Add("ReadingFamily=" + Encode(ReadingFamily));
            lines.Add("SourceFamily=" + Encode(SourceFamily));
            lines.Add("ReadingFontSize=" + ReadingFontSize.ToString(CultureInfo.InvariantCulture));
            lines.Add("SourceFontSize=" + SourceFontSize.ToString(CultureInfo.InvariantCulture));
            lines.Add("ShortcutBindings=" + Encode(ShortcutBindings));
            lines.Add("PageInset=" + PageInset);
            lines.Add("Leading=" + Leading);
            lines.Add("ParagraphGap=" + ParagraphGap);
            lines.Add("LastFile=" + Encode(LastFile));
            lines.Add("LastDirectory=" + Encode(LastDirectory));
            return lines;
        }

        private static FileStream AcquireWriteLock()
        {
            string path = Path.Combine(DataDirectory, "settings.lock");
            for (int attempt = 0; ; attempt++)
            {
                try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException ex)
                {
                    int error = ex.HResult & 0xffff;
                    if ((error != 32 && error != 33) || attempt >= 12) throw;
                    Thread.Sleep(25);
                }
            }
        }

        // Only immutable preference values and a copy of the recent-file operations leave the dispatcher.
        private sealed class Changes
        {
            internal readonly Dictionary<string,string> Lines = new Dictionary<string,string>();
            internal readonly List<Action<List<string>>> Edits = new List<Action<List<string>>>();
            internal string File, Directory;
            internal bool Selected;
            internal void Append(Changes next)
            {
                foreach (var pair in next.Lines) Lines[pair.Key] = pair.Value;
                Edits.AddRange(next.Edits);
                if (next.Selected) { File = next.File; Directory = next.Directory; Selected = true; }
            }
        }

        private readonly object writeGate = new object();
        private Changes pending;
        private bool working;
        internal Action WriteFailed;

        public void Save()
        {
            if (PrivateSession) { recentEdits.Clear(); return; }
            var changes = new Changes();
            var local = PreferenceLines();
            foreach (string line in local)
                if (!originalPreferences.Contains(line)) changes.Lines[line.Substring(0, line.IndexOf('='))] = line;
            // The on-disk session may have changed in another process since load.
            if (clearSessionRequested) changes.Lines["SessionTabs"]="SessionTabs="+Encode(SessionTabs);
            changes.Selected = lastDocumentSelected;
            changes.File = LastFile;
            changes.Directory = LastDirectory;
            changes.Edits.AddRange(recentEdits);
            if (!BackgroundWrites)
            {
                try { recentFiles = Persist(changes); } catch { return; }
            }
            originalPreferences = new HashSet<string>(local, StringComparer.Ordinal);
            recentEdits.Clear();
            lastDocumentSelected = false;
            clearSessionRequested = false;
            if (!BackgroundWrites) return;
            lock (writeGate)
            {
                if (pending == null) pending = changes; else pending.Append(changes);
                if (working) return;
                working = true;
                ThreadPool.QueueUserWorkItem(DrainWrites);
            }
        }

        private void DrainWrites(object state)
        {
            Thread.Sleep(50);
            while (true)
            {
                Changes batch;
                lock (writeGate)
                {
                    batch = pending;
                    pending = null;
                    if (batch == null) { working = false; Monitor.PulseAll(writeGate); return; }
                }
                try { Persist(batch); }
                catch
                {
                    lock (writeGate)
                    {
                        if (pending != null) batch.Append(pending);
                        pending = batch;
                        working = false;
                        Monitor.PulseAll(writeGate);
                    }
                    try { if (WriteFailed != null) WriteFailed(); } catch { }
                    return;
                }
            }
        }

        internal bool FinishWrites()
        {
            lock (writeGate)
            {
                if (working) Monitor.Wait(writeGate, 1500);
                if (working) return false;
                if (pending == null) return true;
                // A previous attempt may have failed while another process held the profile.
                // Claim the same queue, including any deltas appended while it was waiting.
                working = true;
            }
            DrainWrites(null);
            lock (writeGate) return !working && pending == null;
        }

        private static List<string> Persist(Changes batch)
        {
            Directory.CreateDirectory(DataDirectory);
            using (AcquireWriteLock())
            {
                AppSettings latest = ReadCurrent();
                if (batch.Lines.Count > 0 || batch.Selected || batch.Edits.Count > 0 || !File.Exists(SettingsPath))
                {
                    latest.Apply(new List<string>(batch.Lines.Values).ToArray());
                    if (batch.Selected) { latest.LastFile = batch.File; latest.LastDirectory = batch.Directory; }
                    foreach (var edit in batch.Edits) edit(latest.recentFiles);
                    latest.Normalize();
                    List<string> lines = latest.PreferenceLines();
                    foreach (string path in latest.recentFiles) lines.Add("Recent=" + Encode(path));
                    string data = String.Join(Environment.NewLine, lines.ToArray()) + Environment.NewLine;
                    TextFileCodec.WriteAtomic(SettingsPath, new UTF8Encoding(false).GetBytes(data), false);
                }
                return latest.recentFiles;
            }
        }

        internal static string Encode(string s) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? "")); }
        internal static string Decode(string s) { try { return Encoding.UTF8.GetString(Convert.FromBase64String(s)); } catch { return ""; } }
        private static bool IsFinite(double value) { return !Double.IsNaN(value) && !Double.IsInfinity(value); }
        private static double Clamp(double value, double min, double max, double fallback) { return IsFinite(value) ? Math.Max(min, Math.Min(max, value)) : fallback; }
    }
}
