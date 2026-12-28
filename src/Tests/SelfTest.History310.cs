using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void History310(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, "history310")).FullName;
            string profile = AppSettings.TestDataDirectory;
            bool ephemeral = AppSettings.PrivateSession, background = AppSettings.BackgroundWrites;
            var settings = ReaderApp.Settings;
            var responder = ThemedDialog.TestResponder;
            try
            {
                AppSettings.TestDataDirectory = Directory.CreateDirectory(Path.Combine(folder, "data")).FullName;
                AppSettings.PrivateSession = AppSettings.BackgroundWrites = false;
                ReaderApp.InitializeForTests(new AppSettings { View = ViewMode.Source, SuppressDefaultAppReminder = true });
                ThemedDialog.TestResponder = AuditResponder;
                History310Records(folder);
                History310Editor(folder);
                History310Refresh(folder);
                History310Races(folder);
                History310LargePreview(folder);
            }
            finally
            {
                AppSettings.TestDataDirectory = profile;
                AppSettings.PrivateSession = ephemeral;
                AppSettings.BackgroundWrites = background;
                ThemedDialog.TestResponder = responder;
                ReaderApp.InitializeForTests(settings);
            }
        }

        private static void History310Records(string folder)
        {
            string a = Path.Combine(folder, "private-name.md"), b = Path.Combine(folder, "other.md");
            Check("未保存文档不建历史；普通读取空列表不创建目录",
                !VersionHistory.CaptureText(null, VersionReason.Manual, "") && VersionHistory.List(a).Count == 0 &&
                !Directory.Exists(Path.Combine(AppSettings.DataDirectory, "versions")));
            string text = "\uFEFF首行\n中文 ☘\r第二段";
            VersionHistory.CaptureText(a, VersionReason.Manual, text);
            var only = VersionHistory.List(a.ToUpperInvariant()).Single();
            var sample = VersionHistory.Read(a, only);
            string file = VersionHistory.FileName(a, only);
            Check("历史按规范化路径分组，编辑快照保留首字符及原始换行",
                sample.Decode().Text == text && !file.Contains("private-name") &&
                !Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("private-name"));
            byte[] original = File.ReadAllBytes(file);
            byte[] altered = (byte[])original.Clone();
            altered[altered.Length - 33] ^= 1;
            File.WriteAllBytes(file, altered);
            bool rejected = false;
            try { VersionHistory.Read(a, only); } catch (InvalidDataException) { rejected = true; }
            VersionHistory.CaptureText(a, VersionReason.Manual, text);
            Check("损坏的同内容版本不会抑制新备份，旧记录保留", rejected && VersionHistory.List(a).Count == 2 &&
                File.ReadAllBytes(file).SequenceEqual(altered) && VersionHistory.Read(a, VersionHistory.List(a)[0]).Decode().Text == text);
            Directory.CreateDirectory(VersionHistory.Folder(b));
            string foreign = VersionHistory.FileName(b, only);
            File.WriteAllBytes(foreign, original);
            var misplaced = VersionHistory.List(b).Single();
            Check("其他文档的备份即使文件名相同也不能套用", misplaced.Error != null);
            File.WriteAllBytes(foreign, new byte[3]);
            Check("截断头不会被当作空文档", VersionHistory.List(b).Single().Error != null);
            var shown = VersionHistory.List(a);
            string unrelated = WriteText(VersionHistory.Folder(a), "readme.mdv", "leave");
            VersionHistory.CaptureText(a, VersionReason.Manual, "");
            VersionHistory.Clear(a, shown);
            Check("清除历史仅删除已展示的版本，保留其他文件与并发新增的空版本",
                VersionHistory.Read(a, VersionHistory.List(a).Single()).Decode().Text == "" && File.ReadAllText(unrelated) == "leave" && File.Exists(foreign));
            for (int i = 0; i < VersionHistory.VersionLimit + 2; i++)
                VersionHistory.CaptureText(a, VersionReason.Manual, i.ToString());
            var kept = VersionHistory.List(a);
            Check("每文档保留最新 30 版，累计正文 128 MiB 以内", kept.Count == 30 &&
                VersionHistory.Read(a, kept.First()).Decode().Text == "31" && VersionHistory.Read(a, kept.Last()).Decode().Text == "2" &&
                VersionHistory.WithinBudget(30, 134217728) && !VersionHistory.WithinBudget(30, 134217729));
            Check("超长单行或大量空行不交给逐行并排控件",
                !VersionHistoryWindow.CanCompare(new string('x', 17000)) && !VersionHistoryWindow.CanCompare(new string('\n', 51000)) &&
                VersionHistoryWindow.CanCompare("第一行\r\n第二行"));
            string deep = AppSettings.TestDataDirectory;
            try
            {
                AppSettings.TestDataDirectory = Directory.CreateDirectory(Path.Combine(folder, new string('d', Math.Max(8, 195 - folder.Length)))).FullName;
                VersionHistory.CaptureText(a, VersionReason.Manual, "deep");
                Check("接近旧版 Win32 路径长度限制的数据目录仍能备份", VersionHistory.Read(a, VersionHistory.List(a).Single()).Decode().Text == "deep");
            }
            finally { AppSettings.TestDataDirectory = deep; }
        }

        private static void History310Editor(string folder)
        {
            string file = Path.Combine(folder, new string('试', Math.Max(8, 227 - folder.Length)) + ".md");
            byte[] raw = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes("# A\n首版\r\n")).ToArray();
            File.WriteAllBytes(file, raw);
            var page = new MainWindow(file, null, false);
            try
            {
                Check("仅读取原件不在配置目录复制正文", VersionHistory.List(file).Count == 0);
                string original = page.SourceBoxForTest.Text;
                page.SourceBoxForTest.Text = "# B\r\n新版";
                bool saved = page.SaveForTest();
                var entries = VersionHistory.List(file);
                var old = VersionHistory.Read(file, entries.Last());
                string disk = File.ReadAllText(file);
                Check("长路径真实保存记录替换前的 BOM 及混合换行原始字节和保存后的内容",
                    saved && entries.Count == 2 && entries[0].Reason == VersionReason.Saved && old.Entry.Reason == VersionReason.BeforeSave &&
                    old.Bytes.SequenceEqual(raw) && disk.Contains("新版") && VersionHistory.Read(file, entries[0]).Bytes.SequenceEqual(File.ReadAllBytes(file)));
                Check("连续保存相同版本不重复占用历史", page.SaveForTest() && VersionHistory.List(file).Count == 2);
                string duplicate = Path.Combine(folder, "原始副本.md");
                VersionHistory.CopyToNewFile(file, old.Entry, old.Digest, duplicate);
                bool denied = false;
                try { VersionHistory.CopyToNewFile(file, old.Entry, old.Digest, file); } catch (IOException) { denied = true; }
                Check("原始副本精确恢复磁盘字节并拒绝覆盖现用文档", denied && File.ReadAllBytes(duplicate).SequenceEqual(raw) &&
                    File.ReadAllText(file) == disk);
                page.SourceBoxForTest.AppendText("，我的编辑");
                page.SetLineEndingForTest(LineEnding.Cr);
                string edited = page.SourceBoxForTest.Text;
                page.TestHistory310(delegate(VersionHistoryWindow dialog)
                {
                    Check("离屏历史窗口展示可读摘要和对比入口", dialog.CheckLayout310(1));
                    Check("真实并排对比按钮打开带行级差异的审阅窗口", dialog.Compare310());
                    ThemedDialog.TestResponder = title => title == "恢复此版本的正文？" ? 1 : AuditResponder(title);
                    dialog.Restore310();
                    Check("取消恢复不更改编辑器也不额外保存", page.SourceBoxForTest.Text == edited && VersionHistory.List(file).Count == 2);
                    ThemedDialog.TestResponder = AuditResponder;
                    dialog.Restore310();
                });
                var safety = VersionHistory.Read(file, VersionHistory.List(file).First());
                Check("恢复仅替换编辑区，预先备份未保存编辑，保留磁盘、当前换行设置和自动草稿",
                    page.SourceBoxForTest.Text == original && page.IsDirtyForTest && page.FormatForTest.LineEnding == LineEnding.Cr &&
                    File.ReadAllText(file) == disk && safety.Entry.Reason == VersionReason.BeforeRestore &&
                    safety.Decode().Text == edited && File.Exists(page.DraftPathForTest));
                bool undo = page.SourceBoxForTest.Undo();
                Check("一次 Ctrl+Z 恢复原有未保存正文", undo && page.SourceBoxForTest.Text == edited);
                page.TestHistory310(delegate(VersionHistoryWindow dialog)
                {
                    dialog.Choose310(2);
                    string path = VersionHistory.FileName(file, old.Entry);
                    byte[] valid = File.ReadAllBytes(path);
                    try
                    {
                        File.WriteAllBytes(path, new byte[3]);
                        dialog.Restore310();
                        Check("预览后记录被截断，点击恢复重新校验并保护当前编辑", page.SourceBoxForTest.Text == edited);
                    }
                    finally { File.WriteAllBytes(path, valid); }
                    dialog.Restore310();
                });
                File.WriteAllText(file, "外部修改");
                Check("恢复后保存仍沿用原检查点，检测外部写入并允许取消",
                    !page.SaveForTest() && page.IsDirtyForTest && File.ReadAllText(file) == "外部修改");
            }
            finally { ThemedDialog.TestResponder = AuditResponder; CloseQuietly(page); }
        }

        private static void History310Refresh(string folder)
        {
            string file = WriteText(folder, "refresh.md", "第一次");
            var page = new MainWindow(file, null, false);
            try
            {
                File.WriteAllText(file, "第二次");
                page.CheckDiskStateForTest();
                var versions = VersionHistory.List(file);
                Check("真实自动刷新保存前后版本", page.SourceBoxForTest.Text == "第二次" && versions.Count == 2 &&
                    VersionHistory.Read(file, versions[1]).Decode().Text == "第一次" && VersionHistory.Read(file, versions[0]).Decode().Text == "第二次");
                page.SourceBoxForTest.Text = "";
                File.WriteAllText(file, "第三次");
                page.ReloadForTest();
                versions = VersionHistory.List(file);
                Check("F5 重新载入保留全选删除产生的未保存空正文", page.SourceBoxForTest.Text == "第三次" &&
                    VersionHistory.Read(file, versions[1]).Decode().Text == "");
                page.TestHistory310(delegate(VersionHistoryWindow dialog)
                {
                    dialog.Manual310();
                    dialog.Toggle310(false);
                    Check("历史窗口手动备份并关闭自动备份", !VersionHistory.Enabled &&
                        VersionHistory.List(file)[0].Reason == VersionReason.Manual);
                });
                int count = VersionHistory.List(file).Count;
                page.SourceBoxForTest.AppendText("编辑");
                bool saved = page.SaveForTest();
                File.WriteAllText(file, "关闭后");
                page.CheckDiskStateForTest();
                Check("隐私开关跨保存与刷新生效，关闭不清除旧版本", saved && VersionHistory.List(file).Count == count &&
                    page.SourceBoxForTest.Text == "关闭后");
                page.SourceBoxForTest.AppendText("未保存");
                page.TestHistory310(delegate(VersionHistoryWindow dialog) { dialog.Restore310(); dialog.Toggle310(true); });
                Check("备份关闭时不擅自写入历史，也不会丢弃未保存编辑", page.SourceBoxForTest.Text == "关闭后未保存" &&
                    VersionHistory.Enabled && VersionHistory.List(file).Count == count);
                using (new FileStream(Path.Combine(AppSettings.DataDirectory, "versions.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
                {
                    page.TestHistory310(dialog => dialog.Restore310());
                    Check("备份锁冲突时中止恢复并保留原文和未保存正文", page.SourceBoxForTest.Text == "关闭后未保存" &&
                        File.ReadAllText(file) == "关闭后");
                    Check("备份失败时不覆盖原文件，仍可另存新文件", !page.SaveForTest() && page.IsDirtyForTest &&
                        File.ReadAllText(file) == "关闭后" && page.SaveToSelectedPath(Path.Combine(folder, "备用.md"), () => null) && page.InfoBarVisibleForTest);
                }
                string alternate = page.CurrentPath;
                File.WriteAllText(alternate, "外部");
                using (new FileStream(Path.Combine(AppSettings.DataDirectory, "versions.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
                    page.CheckDiskStateForTest();
                bool retained = page.SourceBoxForTest.Text == "关闭后未保存";
                page.CheckDiskStateForTest();
                Check("历史锁定时本次自动刷新暂停，解锁后重试成功", retained && page.SourceBoxForTest.Text == "外部" &&
                    VersionHistory.List(alternate).Count == 2);
                using (var writer = new FileStream(alternate, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                {
                    writer.WriteByte((byte)'x');
                    writer.Flush(true);
                    page.CheckDiskStateForTest();
                    Check("自动刷新不会读取正在写入的中间状态或为它建立历史",
                        page.SourceBoxForTest.Text == "外部" && VersionHistory.List(alternate).Count == 2);
                    writer.WriteByte((byte)'y');
                }
                page.CheckDiskStateForTest();
                Check("写入句柄关闭后刷新完整版本", page.SourceBoxForTest.Text == "xy" &&
                    VersionHistory.Read(alternate, VersionHistory.List(alternate)[0]).Decode().Text == "xy");
                page.SourceBoxForTest.AppendText("新编辑");
                Check("保存字节超出读取上限时保护草稿和原文，恰好等于上限时允许写入",
                    page.SizeGuard310() && page.IsDirtyForTest && File.Exists(page.DraftPathForTest) && File.ReadAllText(alternate) == "xy");
            }
            finally { VersionHistory.SetEnabled(true); CloseQuietly(page); }
            var existing = VersionHistory.List(file);
            AppSettings.PrivateSession = true;
            try
            {
                var privatePage = new MainWindow(file, null, false);
                try
                {
                    bool opened = false;
                    privatePage.TestHistory310(dialog => { opened = true; });
                    privatePage.SourceBoxForTest.Text = "可手动保存，禁止历史";
                    Check("临时会话不读取历史列表，不显示正文，不自动记录", !opened && !VersionHistory.Enabled &&
                        VersionHistory.List(file).Count == 0 && !VersionHistory.CaptureText(file, VersionReason.Manual, "私密") && privatePage.SaveForTest());
                    privatePage.SourceBoxForTest.AppendText("勿留副本");
                    using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        Check("临时会话保存受阻不遗留含编辑内容的暂存文件", !privatePage.SaveForTest() && privatePage.IsDirtyForTest &&
                            !Directory.EnumerateFiles(folder, ".refresh.md.*.tmp").Any() && !File.ReadAllText(file).Contains("勿留副本"));
                }
                finally { CloseQuietly(privatePage); }
            }
            finally { AppSettings.PrivateSession = false; }
            Check("临时会话前后常规历史清单一致", existing.Select(e => e.Ticks).SequenceEqual(VersionHistory.List(file).Select(e => e.Ticks)));
        }

        private static void History310Races(string folder)
        {
            string busy = WriteText(folder, "held.md", new string('a', 1200000));
            string stamp = FileRevision.Fingerprint(busy, 1200000);
            var date = File.GetLastWriteTimeUtc(busy);
            int checks = 0;
            bool stopped = false;
            using (var held = new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                try
                {
                    TextFileCodec.WriteAtomic(busy, new byte[] { 1 }, false, null, delegate
                    {
                        if (++checks == 2)
                        {
                            held.Dispose();
                            using (var writer = File.OpenWrite(busy)) { writer.Position = 1199887; writer.WriteByte(88); }
                            File.SetLastWriteTimeUtc(busy, date);
                        }
                        if (FileRevision.Fingerprint(busy, 1200000) != stamp) throw new IOException("目标已替换");
                    });
                }
                catch (IOException) { stopped = true; }
            }
            Check("禁删句柄导致替换重试时重验全文件，保留等长且同时间的外部写入",
                stopped && checks == 2 && File.ReadAllBytes(busy)[1199887] == 88 && !Directory.EnumerateFiles(folder, ".held.md.*.tmp").Any());
            string file = WriteText(folder, "save-as.md", "source");
            string target = WriteText(folder, "target.md", "old");
            var page = new MainWindow(file, null, false);
            try
            {
                page.SetSaveEncodingForTest(936, false);
                page.SourceBoxForTest.AppendText(" \U0001F600");
                var originalDate = File.GetLastWriteTimeUtc(target);
                ThemedDialog.TestResponder = delegate(string title)
                {
                    if (title == "无法用当前编码保存")
                    {
                        File.WriteAllText(target, "new", new UTF8Encoding(false));
                        File.SetLastWriteTimeUtc(target, originalDate);
                    }
                    return AuditResponder(title);
                };
                Check("另存为目标在编码确认期间被等长改写且回写原时间，最终复核拒绝覆盖",
                    !page.SaveToSelectedPath(target, () => null) && File.ReadAllText(target) == "new" &&
                    page.IsDirtyForTest && page.CurrentPath == file && !Directory.EnumerateFiles(folder, ".target.md.*.tmp").Any());
                ThemedDialog.TestResponder = AuditResponder;
                Check("用户重新选定另存为后，历史归属目标路径并保留目标原内容",
                    page.SaveToSelectedPath(target, () => null) && VersionHistory.List(file).Count == 0 &&
                    VersionHistory.Read(target, VersionHistory.List(target)[1]).Decode().Text == "new");
                string unchanged = File.ReadAllText(target);
                ThemedDialog.TestLog.Clear();
                page.SourceBoxForTest.Text = "\ud800";
                Check("不完整代理字符不能编码为 UTF-8 时原文件不变且保留编辑", !page.SaveForTest() &&
                    ThemedDialog.TestLog.Contains("正文中有不完整的 Unicode 字符") && page.IsDirtyForTest && File.ReadAllText(target) == unchanged);
            }
            finally { ThemedDialog.TestResponder = AuditResponder; CloseQuietly(page); }
        }

        private static void History310LargePreview(string folder)
        {
            string path = WriteText(folder, "large-preview.md", "当前正文末段");
            string line = new string('a', 384 * 1024);
            VersionHistory.CaptureText(path, VersionReason.Manual, line + "旧版甲");
            VersionHistory.CaptureText(path, VersionReason.Manual, line + "旧版乙");
            var page = new MainWindow(path, null, false);
            try
            {
                page.TestHistory310(dialog => Check("大版本快速切换仅展示最终选择的差异节选", dialog.LargePreview310(line)));
                var profile = AppSettings.TestDataDirectory;
                try
                {
                    AppSettings.TestDataDirectory = Directory.CreateDirectory(Path.Combine(folder, "blocked-profile")).FullName;
                    WriteText(AppSettings.TestDataDirectory, "versions", "unrelated");
                    bool visited = false;
                    page.TestHistory310(delegate(VersionHistoryWindow dialog) { visited = true; dialog.Toggle310(false); });
                    Check("版本目录损坏时仍可关闭自动备份，并且保留冲突文件", visited && !VersionHistory.Enabled &&
                        File.ReadAllText(Path.Combine(AppSettings.DataDirectory, "versions")) == "unrelated");
                }
                finally { AppSettings.TestDataDirectory = profile; }
            }
            finally { CloseQuietly(page); }
        }
    }
}

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal bool SizeGuard310()
        {
            return CheckSavedDocumentSize(TextFileCodec.MaxDocumentBytes) &&
                !CheckSavedDocumentSize(TextFileCodec.MaxDocumentBytes + 4);
        }
        internal void TestHistory310(Action<VersionHistoryWindow> action)
        {
            Exception error = null;
            bool opened = false;
            PresentHistoryForTest = delegate(VersionHistoryWindow window)
            {
                opened = true;
                try { action(window); }
                catch (Exception ex) { error = ex; }
                finally { window.Close(); }
            };
            try { ShowVersionHistory(); }
            finally { PresentHistoryForTest = null; }
            if (error != null) throw new InvalidOperationException(error.ToString(), error);
            if (!opened && !AppSettings.PrivateSession) throw new InvalidOperationException("历史窗口未打开。");
        }
    }

    internal sealed partial class VersionHistoryWindow
    {
        internal void Choose310(int index) { list.SelectedIndex = index; }
        internal bool LargePreview310(string line)
        {
            Choose310(1);
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            while (!copy.IsEnabled && elapsed.ElapsedMilliseconds < 4000)
            {
                Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                System.Threading.Thread.Sleep(2);
            }
            return !compare.IsEnabled && recover.IsEnabled && previous == line + "旧版甲" &&
                preview.Text.Contains("当前正文末段") && preview.Text.Contains("【历史正文】") && preview.Text.Length < 800;
        }
        internal void Restore310() { recover.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        internal void Toggle310(bool value) { enabled.IsChecked = value; enabled.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent)); }
        internal void Manual310() { manual.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        internal bool CheckLayout310(int index)
        {
            Choose310(index);
            var size = new Size(674, 330);
            Layout.Measure(size);
            Layout.Arrange(new Rect(size));
            return compare.IsEnabled && recover.IsEnabled && preview.Text.Contains("首版") &&
                summary.Text.Contains("首处差异") && Actions.DesiredSize.Width <= size.Width && preview.ActualWidth > 200;
        }
        internal bool Compare310()
        {
            bool shown = false;
            PresentComparisonForTest = delegate(ReviewComparison window)
            {
                shown = window.Layout.Children.OfType<TextBlock>().Any(label => label.Text.Contains("处变更"));
                window.Close();
            };
            compare.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return shown;
        }
    }
}
