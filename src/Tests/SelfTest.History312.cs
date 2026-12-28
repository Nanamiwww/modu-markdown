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
        private static void History312(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, "history312")).FullName;
            string profile = AppSettings.TestDataDirectory;
            var settings = ReaderApp.Settings;
            var responder = ThemedDialog.TestResponder;
            bool ephemeral = AppSettings.PrivateSession, background = AppSettings.BackgroundWrites;
            try
            {
                AppSettings.TestDataDirectory = Directory.CreateDirectory(Path.Combine(folder, "data")).FullName;
                AppSettings.PrivateSession = AppSettings.BackgroundWrites = false;
                ReaderApp.InitializeForTests(new AppSettings { View = ViewMode.Source, SuppressDefaultAppReminder = true });
                ThemedDialog.TestResponder = AuditResponder;
                History312Storage(folder);
                History312Dialog(folder);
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

        private static void History312Storage(string folder)
        {
            string path = WriteText(folder, "history.md", "Disk");
            const string edit = "编辑区\r\n😀", note = "保留原图 ①  /  PRIVATE_NOTE";
            VersionHistory.CaptureSnapshot(path, edit, note);
            VersionHistory.CaptureSnapshot(path, edit, "  " + note + " ");
            var first = VersionHistory.List(path).Single();
            var stored = VersionHistory.Read(path, first);
            string file = VersionHistory.FileName(path, first);
            string sibling = Path.ChangeExtension(file, ".mdn");
            Check("快照备注独立保存，原有 MHV1 正文记录、未保存内容和磁盘文件各自保持原样",
                stored.Entry.Note == note && first.Note == note && stored.Entry.Reason == VersionReason.Manual &&
                stored.Decode().Text == edit && File.ReadAllText(path) == "Disk" &&
                Encoding.ASCII.GetString(File.ReadAllBytes(file), 0, 4) == "MHV1" &&
                !Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("PRIVATE_NOTE") &&
                !Encoding.UTF8.GetString(File.ReadAllBytes(sibling)).Contains("history.md"));
            string duplicate = Path.Combine(folder, "duplicate.md");
            VersionHistory.CopyToNewFile(path, first, stored.Digest, duplicate);
            Check("另存副本只含正文，备注不会混进文件", File.ReadAllText(duplicate) == edit);
            VersionHistory.CaptureSnapshot(path, edit, "实验后");
            var second = VersionHistory.List(path).First();
            Check("相同正文配不同备注会生成新的手动快照，同备注同正文只保留一份", second.Note == "实验后" && VersionHistory.List(path).Count == 2);
            Check("超限、换行和不完整 Unicode 备注在写入前失败，不损坏已有快照", delegate
            {
                foreach (string invalid in new[] { new string('a', 65), "a\nb", "a\0b", "\ud800" })
                {
                    try { VersionHistory.CaptureSnapshot(path, "other", invalid); return false; }
                    catch (InvalidDataException) { }
                    catch (EncoderFallbackException) { }
                }
                return VersionHistory.List(path).Count == 2;
            });
            var original = File.ReadAllBytes(sibling);
            string unrelated = Path.ChangeExtension(VersionHistory.FileName(path, second), ".mdn");
            File.WriteAllBytes(sibling, File.ReadAllBytes(unrelated));
            Check("调换备注文件不会为另一个版本显示错误备注，也不阻止旧版正文恢复",
                VersionHistory.List(path).Last().Note == null && VersionHistory.Read(path, first, stored.Digest).Decode().Text == edit);
            File.WriteAllBytes(sibling, original);
            var shown = VersionHistory.List(path);
            File.WriteAllText(unrelated, "other file");
            VersionHistory.Clear(path, shown);
            Check("清除仅移除匹配的备注和已展示的正文，保留同名无关文件", !File.Exists(sibling) &&
                File.ReadAllText(unrelated) == "other file" && VersionHistory.List(path).Count == 0);
            string pruning = WriteText(folder, "limited.md", "");
            for (int i = 0; i < VersionHistory.VersionLimit + 2; i++)
                VersionHistory.CaptureSnapshot(pruning, "相同正文", "阶段 " + i);
            var retained = VersionHistory.List(pruning);
            Check("命名快照仍受 30 版预算限制，自动清理同时移除已过期的备注", retained.Count == VersionHistory.VersionLimit &&
                retained.Last().Note == "阶段 2" && retained.First().Note == "阶段 31" &&
                Directory.GetFiles(VersionHistory.Folder(pruning), "*.mdn").Length == retained.Count);
            Check("对比换行数按 CRLF 一行统计，单独 CR 和 LF 仍有上限", VersionHistoryWindow.CanCompare(
                String.Concat(Enumerable.Repeat("x\r\n", 26000))) && !VersionHistoryWindow.CanCompare(new string('\r', 50001)));
        }

        private static void History312Dialog(string folder)
        {
            string file = WriteText(folder, "versions.md", "原始");
            var page = new MainWindow(file, null, false);
            try
            {
                page.SourceBoxForTest.Text = "A\r\n一版";
                page.TestSnapshot312(dialog => dialog.Snapshot312("标定前"));
                page.SourceBoxForTest.Text = "A\r\n二版";
                page.TestHistory310(dialog => dialog.Snapshot312("标定后"));
                page.SourceBoxForTest.Text = "当前编辑";
                var versions = VersionHistory.List(file);
                Check("新建快照和版本窗口均可记录未保存编辑，未写回原文或重置脏标记",
                    versions.Count == 2 && versions[0].Note == "标定后" && versions[1].Note == "标定前" &&
                    File.ReadAllText(file) == "原始" && page.IsDirtyForTest);
                page.TestHistory310(delegate(VersionHistoryWindow dialog)
                {
                    Check("不同历史版可并排审阅，不将旧行号定位到当前稿", dialog.ComparePair312());
                    string right = VersionHistory.FileName(file, versions[0]);
                    byte[] valid = File.ReadAllBytes(right);
                    try
                    {
                        File.WriteAllBytes(right, new byte[3]);
                        Check("对比前重新校验右侧历史，损坏后不会打开旧缓存或影响编辑区",
                            !dialog.Compare310() && page.SourceBoxForTest.Text == "当前编辑");
                    }
                    finally { File.WriteAllBytes(right, valid); }
                    dialog.Restore310();
                });
                var safety = VersionHistory.Read(file, VersionHistory.List(file).First());
                Check("对比两版后恢复明确选定的左栏版本，并备份原编辑区，Ctrl+Z 可以撤回",
                    page.SourceBoxForTest.Text == "A\r\n一版" && File.ReadAllText(file) == "原始" &&
                    safety.Entry.Reason == VersionReason.BeforeRestore && safety.Decode().Text == "当前编辑" &&
                    page.SourceBoxForTest.Undo() && page.SourceBoxForTest.Text == "当前编辑");
                page.TestHistory310(delegate(VersionHistoryWindow dialog)
                {
                    dialog.Choose310(2);
                    ThemedDialog.TestResponder = delegate(string heading)
                    {
                        if (heading == "恢复此版本的正文？") dialog.Choose310(1);
                        return AuditResponder(heading);
                    };
                    try { dialog.Restore310(); }
                    finally { ThemedDialog.TestResponder = AuditResponder; }
                    Check("确认期间切换左栏选择会中止恢复", page.SourceBoxForTest.Text == "当前编辑" && VersionHistory.List(file).Count == 3);
                    dialog.Toggle310(false);
                    Check("关闭自动备份后禁用带备注的快照，且保留现有记录",
                        !dialog.SnapshotEnabled312 && !VersionHistory.CaptureSnapshot(file, "private", "private") && VersionHistory.List(file).Count == 3);
                    dialog.Toggle310(true);
                });
                string huge = new string('a', 320000);
                VersionHistory.CaptureSnapshot(file, huge + "长期A", "长单行");
                page.TestHistory310(dialog => Check("过大对比对象异步显示两版节选，切换后以最终版本为准", dialog.LargePair312()));
                AppSettings.PrivateSession = true;
                try
                {
                    bool visited = false;
                    page.TestSnapshot312(delegate { visited = true; });
                    Check("临时会话不显示快照备注，不新建版本", !visited && VersionHistory.List(file).Count == 0 &&
                        !VersionHistory.CaptureSnapshot(file, "private", "note"));
                }
                finally { AppSettings.PrivateSession = false; }
            }
            finally { CloseQuietly(page); }
        }
    }
}

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal void TestSnapshot312(Action<VersionHistoryWindow> action)
        {
            Exception failure = null;
            PresentHistoryForTest = delegate(VersionHistoryWindow window)
            {
                try { action(window); }
                catch (Exception ex) { failure = ex; }
                finally { window.Close(); }
            };
            try { ShowSnapshot(); }
            finally { PresentHistoryForTest = null; }
            if (failure != null) throw new InvalidOperationException(failure.ToString(), failure);
        }
    }

    internal sealed partial class VersionHistoryWindow
    {
        internal bool SnapshotEnabled312 { get { return manual.IsEnabled && note.IsEnabled; } }
        internal void Snapshot312(string value)
        {
            if (!SnapshotEnabled312) throw new InvalidOperationException("快照按钮不可用。");
            note.Text = value;
            Manual310();
        }

        internal bool ComparePair312()
        {
            Choose310(1);
            target.SelectedIndex = 2;
            if (compare.IsEnabled) return false;
            target.SelectedIndex = 1;
            if (!compare.IsEnabled || !preview.Text.Contains("一版") || !preview.Text.Contains("二版") || preview.Text.Contains("当前编辑")) return false;
            bool shown = false;
            PresentComparisonForTest = delegate(ReviewComparison view)
            {
                shown = view.Layout.Children.OfType<TextBlock>().Any(t => t.Text.Contains("1 处变更")) &&
                    !view.Actions.Children.OfType<Button>().Any(b => b.Content.ToString() == "定位到正文");
                view.Close();
            };
            compare.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return shown && TargetLine == -1;
        }

        internal bool LargePair312()
        {
            Choose310(1);
            target.SelectedIndex = 1;
            Choose310(2);
            Choose310(3);
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            while (!copy.IsEnabled && elapsed.ElapsedMilliseconds < 5000)
            {
                Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                System.Threading.Thread.Sleep(2);
            }
            return !compare.IsEnabled && recover.IsEnabled && previous.Contains("一版") &&
                preview.Text.Contains("【对比版本】") && preview.Text.Contains("aaaa") && preview.Text.Length < 800;
        }
    }
}
