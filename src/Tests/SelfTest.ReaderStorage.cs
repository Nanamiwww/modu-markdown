using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        internal static void ReaderStorageChecks(string temp)
        {
            string folder = Path.Combine(temp, "reader-storage");
            Directory.CreateDirectory(folder);
            CheckSettingsMerge(folder);
            CheckAtomicSave(folder);
            string diagnostic = Program.DiagnosticSummary(new InvalidOperationException("private message",
                new FileNotFoundException("private attachment", Path.Combine(folder, "private-user", "document.md"))));
            Check("诊断摘要保留异常类型并去除消息、文件名与本机路径",
                diagnostic.Contains("InvalidOperationException") && diagnostic.Contains("FileNotFoundException") &&
                !diagnostic.Contains("private") && !diagnostic.Contains("document.md"));
            CheckSaveTargetAndDraft(folder);
        }

        private static void CheckSettingsMerge(string folder)
        {
            string profile = AppSettings.TestDataDirectory;
            AppSettings.TestDataDirectory = Path.Combine(folder, "fresh-profile");
            try
            {
                // Both instances start before the directory or settings file exists.
                AppSettings left = AppSettings.Load(), right = AppSettings.Load();
                left.Zoom = 150;
                left.AddRecent("A.md");
                right.ReadingWidth = 1000;
                right.AddRecent("B.md");
                using (ManualResetEvent start = new ManualResetEvent(false))
                {
                    Thread first = new Thread(new ThreadStart(delegate { start.WaitOne(); left.Save(); }));
                    Thread second = new Thread(new ThreadStart(delegate { start.WaitOne(); right.Save(); }));
                    first.Start(); second.Start(); start.Set(); first.Join(); second.Join();
                }
                AppSettings merged = AppSettings.Load();
                Check("并发首次保存合并两边的设置与最近文件", merged.Zoom == 150 && merged.ReadingWidth == 1000 &&
                    merged.RecentFiles.Count == 2 && merged.RecentFiles.Contains("A.md") && merged.RecentFiles.Contains("B.md"));

                left.RemoveRecent("B.md");
                left.Save();
                right.AddRecent("C.md");
                right.Save();
                merged = AppSettings.Load();
                Check("陈旧窗口打开新文件时不复活已删除的记录", !merged.RecentFiles.Contains("B.md") &&
                    merged.RecentFiles[0] == "C.md" && merged.RecentFiles.Contains("A.md") && merged.Zoom == 150);
                left.ClearRecent();
                left.Save();
                right.Save();
                Check("清空后，无修改的旧窗口退出不会恢复原列表", AppSettings.Load().RecentFiles.Count == 0);
                right.AddRecent("B.md");
                right.Save();
                merged = AppSettings.Load();
                Check("清空后重新打开的文件正常入列", merged.RecentFiles.Count == 1 && merged.RecentFiles[0] == "B.md");
                string one = Path.Combine(folder, "one", "A.md"), two = Path.Combine(folder, "two", "B.md");
                string three = Path.Combine(folder, "one", "C.md");
                left.SetLastDocument(one); left.Save();
                right.SetLastDocument(two); right.Save();
                left.SetLastDocument(three); left.Save();
                merged = AppSettings.Load();
                Check("单次打开同时更新最后文件和默认目录", merged.LastFile == three && merged.LastDirectory == Path.GetDirectoryName(three));
                right.SetLastDocument(two); right.Save();
                merged = AppSettings.Load();
                Check("另一个进程重新打开相同文件会更新最近位置", merged.LastFile == two && merged.LastDirectory == Path.GetDirectoryName(two));
            }
            finally { AppSettings.TestDataDirectory = profile; }
        }

        private static void CheckAtomicSave(string folder)
        {
            string target = WriteText(folder, "locked-original.md", "original");
            byte[] update = Encoding.UTF8.GetBytes("my complete update");
            bool reported = false;
            using (FileStream reader = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                try { TextFileCodec.WriteAtomic(target, update); }
                catch (IOException ex)
                {
                    string[] copies = Directory.GetFiles(folder, ".locked-original.md.*.tmp");
                    reported = copies.Length == 1 && ex.Message.Contains(copies[0]) && SameBytes(File.ReadAllBytes(copies[0]), update);
                }
            }
            Check("不能原子替换时原件完整，错误指向写完整的临时文件", reported && File.ReadAllText(target) == "original");
            TextFileCodec.WriteAtomic(target, update);
            Check("释放占用后重试可写入", SameBytes(File.ReadAllBytes(target), update));

            string replacement = WriteText(folder, "new-version.tmp", "renamed");
            TextFileCodec.RenameOverExisting(replacement, target);
            Check("不支持 ReplaceFile 时可用同卷重命名替换已有文件", !File.Exists(replacement) && File.ReadAllText(target) == "renamed");
        }

        private static void CheckSaveTargetAndDraft(string folder)
        {
            string path = WriteText(folder, "target.md", "old");
            string samePath = Path.Combine(folder, ".", "TARGET.MD");
            string alternate = Path.Combine(folder, "copy.md");
            ThemedDialog.TestResponder = AuditResponder;
            MainWindow window = null;
            try
            {
                window = new MainWindow(path, null, false);
                window.SourceBoxForTest.AppendText(" edited");
                File.WriteAllText(path, "external");
                ThemedDialog.TestLog.Clear();
                bool saved = window.SaveToSelectedPath(samePath, delegate { return null; });
                Check("另存为经规范化的同一路径也检查外部修改", !saved && ThemedDialog.TestLog.Contains("磁盘上的文件已被修改") &&
                    File.ReadAllText(path) == "external" && window.IsDirtyForTest);
                int choices = 0;
                ThemedDialog.TestResponder = delegate(string heading) { return heading == "磁盘上的文件已被修改" ? 1 : AuditResponder(heading); };
                bool cancelled = !window.SaveToSelectedPath(samePath, delegate { return ++choices == 1 ? samePath : null; });
                Check("冲突中多次选择原路径、最后取消仍保留双方内容", cancelled && choices == 2 && File.ReadAllText(path) == "external");
                saved = window.SaveToSelectedPath(samePath, delegate { return alternate; });
                Check("冲突后改存新路径只写新文件", saved && File.ReadAllText(alternate) == "old edited" && File.ReadAllText(path) == "external");

                byte[] damaged = new byte[] { 0xef, 0xbb, 0xbf, 0x41, 0xc3, 0x28 };
                File.WriteAllBytes(path, damaged);
                window.LoadFileForTest(path);
                window.SourceBoxForTest.AppendText("!");
                ThemedDialog.TestResponder = AuditResponder;
                ThemedDialog.TestLog.Clear();
                saved = window.SaveToSelectedPath(samePath, delegate { return alternate; });
                Check("另存为同一路径检查有损解码，取消后原始字节完整", !saved && ThemedDialog.TestLog.Contains("文件中有无法解码的字节") &&
                    SameBytes(File.ReadAllBytes(path), damaged));

                window.LoadFileForTest(alternate);
                Check("连续编辑的草稿最长等待十秒", window.DraftDeadlineForTest.Interval == TimeSpan.FromSeconds(10));
                window.DraftDeadlineForTest.Interval = TimeSpan.FromMilliseconds(160);
                window.SourceBoxForTest.AppendText(" first");
                DispatcherFrame frame = new DispatcherFrame();
                DispatcherTimer typing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
                int edits = 0;
                bool snapshot = false;
                typing.Tick += delegate
                {
                    ++edits;
                    window.SourceBoxForTest.AppendText("x");
                    snapshot = File.Exists(window.DraftPathForTest);
                    if (snapshot || edits >= 60) { typing.Stop(); frame.Continue = false; }
                };
                typing.Start();
                try { Dispatcher.PushFrame(frame); }
                finally { typing.Stop(); }
                Check("连续键入未停顿时也写入草稿", snapshot && File.ReadAllText(window.DraftPathForTest).Contains(" first"));
                saved = window.SaveForTest();
                Check("保存后取消待执行的草稿并清理快照", saved && !window.DraftDeadlineForTest.IsEnabled && !File.Exists(window.DraftPathForTest));
                window.SourceBoxForTest.AppendText(" switch");
                window.LoadFileForTest(path);
                Check("切换文件重置草稿期限，不把旧文档写入新文件", !window.DraftDeadlineForTest.IsEnabled && !File.Exists(window.DraftPathForTest));
                window.LoadFileForTest(alternate);
                string original = window.SourceBoxForTest.Text;
                window.SourceBoxForTest.AppendText(" undo");
                window.SaveDraftForTest();
                window.SourceBoxForTest.Text = original;
                File.WriteAllText(alternate, "external refresh");
                window.CheckDiskStateForTest();
                Check("撤销后磁盘自动刷新，已失效草稿同时清理", window.SourceBoxForTest.Text == "external refresh" &&
                    !window.IsDirtyForTest && !File.Exists(window.DraftPathForTest));
            }
            finally
            {
                ThemedDialog.TestResponder = AuditResponder;
                CloseQuietly(window);
                ThemedDialog.TestResponder = null;
            }
        }
    }
}
