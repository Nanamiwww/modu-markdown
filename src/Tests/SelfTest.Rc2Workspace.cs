using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal void Rc2RestoreDraft(DraftInfo draft) { RestoreDraftTab(draft); }
        internal void Rc2History(bool backwards) { NavigateHistory(backwards); }
        internal void Rc2Visit() { PushHistory(); }
        internal void Rc2Style() { RefreshReadingStyle(); }
        internal void Rc2RetryTimer(int milliseconds)
        {
            fullRenderDelayMs = milliseconds;
            renderTimer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        }
        internal double Rc2Delay { get { return renderTimer.Interval.TotalMilliseconds; } }
        internal bool Rc2HasAnchor(string text) { return FindAnchor(text) != null; }
        internal int Rc2Line(int index) { return LogicalLineOf(index); }
        internal string Rc2LineText(int line)
        {
            int start = LogicalLineStart(line);
            return source.Text.Substring(start, LogicalLineEnd(line) - start);
        }
        internal bool Rc2NoPreview { get { return indexedPreview == null && preview.Document.Blocks.Count == 0 &&
            activePreviewOptions == null && paragraphElements.Count == 0; } }
        internal bool Rc2FailPreview()
        {
            EnsurePreviewIndex();
            var invalid = new MarkdownDocument();
            invalid.Blocks.Add(null);
            RenderNow(false, invalid);
            return viewMode == ViewMode.Split && sourcePanel.Visibility == Visibility.Visible && previewFailure != null &&
                normalStatus.Contains("预览失败") && indexedPreview == null && findMatches.Count == 0 &&
                lastRender == null && lastMarkdown == null && activePreviewOptions == null && outlineList.Items.Count == 0;
        }
        internal bool Rc2CurrentPreview
        {
            get { return previewFailure == null && activePreviewOptions != null && lastRender != null &&
                lastRender.Document == preview.Document && lastMarkdownText == source.Text && !previewStale &&
                !normalStatus.Contains("预览失败"); }
        }
        internal bool Rc2WatchDeferred()
        {
            if (externalCheckTimer != null) externalCheckTimer.Stop();
            ++reviewModalDepth;
            bool paused;
            try
            {
                CheckDiskState();
                paused = externalCheckDeferred && (externalCheckTimer == null || !externalCheckTimer.IsEnabled);
            }
            finally { --reviewModalDepth; ResumeExternalCheck(); }
            return paused && !externalCheckDeferred && externalCheckTimer.IsEnabled;
        }
        internal bool Rc2WatchRetried { get { return diskReadRetries > 0 && externalCheckTimer.IsEnabled; } }
        internal bool Rc2WatchReady { get { return watcher != null && watcher.EnableRaisingEvents && diskReadRetries == 0; } }
        internal bool Rc2ManualOnly()
        {
            string path = currentPath;
            try
            {
                currentPath = Path.Combine(Path.GetDirectoryName(path), "sample\u202e.md");
                SetupWatcher();
                CheckDiskState();
                return watcher == null && !checkpoint.Missing && monitorWarning == ManualReloadHint &&
                    infoBar.Visibility == Visibility.Visible && infoText.Text.Contains("F5");
            }
            finally { currentPath = path; SetupWatcher(); HideInfoBar(); }
        }
        internal bool Rc2SimulateWatcherError()
        {
            var old = watcher;
            WatcherSignal(old, true);
            Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            return old != null && old != watcher && Rc2WatchReady;
        }
        internal bool Rc2Stopped
        {
            get { return windowClosed && watcher == null && !draftTimer.IsEnabled && !draftDeadlineTimer.IsEnabled &&
                !metricsTimer.IsEnabled && !renderTimer.IsEnabled && !statusTimer.IsEnabled &&
                (formulaMarkerTimer == null || !formulaMarkerTimer.IsEnabled) &&
                (externalCheckTimer == null || !externalCheckTimer.IsEnabled) &&
                (readingHintTimer == null || !readingHintTimer.IsEnabled); }
        }
    }
}

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static string Rc2PreviewText(MainWindow page)
        {
            var doc = page.PreviewDocumentForTest;
            return new TextRange(doc.ContentStart, doc.ContentEnd).Text;
        }

        private static void Rc2Workspace(string temp)
        {
            string folder = Path.Combine(temp, "workspace");
            Directory.CreateDirectory(folder);
            string a = WriteText(folder, "A.md", "# 20%20浓度\r\n\r\n第一份");
            string b = WriteText(folder, "B.md", "# 第二份\r\n\r\n正常文档");
            string c = WriteText(folder, "C.md", "# 第三份\r\n\r\n当前文档");
            var previous = ReaderApp.Settings;
            MainWindow host = null;
            try
            {
                var settings = new AppSettings { View = ViewMode.Preview, ReopenTabs = true, OpenLastFileOnStartup = true };
                ReaderApp.InitializeForTests(settings);
                ThemedDialog.TestResponder = AuditResponder;
                host = new MainWindow(a, null, true);
                LayoutReadingWindow(host);
                Check("字面百分号标题可直接定位", host.Rc2HasAnchor("20%20浓度"));
                host.SourceBoxForTest.Text = "# 新文档\r\n\r\n仅保留我的源码";
                Check("预览抛错时清空旧视图和索引，直接显示本篇源码及错误", host.Rc2FailPreview() &&
                    host.SourceBoxForTest.Text.Contains("仅保留我的源码") && Rc2PreviewText(host).Contains("预览失败") &&
                    !Rc2PreviewText(host).Contains("第一份"));
                host.RenderForTest();
                Check("预览失败后正常渲染和大纲恢复", host.Rc2CurrentPreview &&
                    Rc2PreviewText(host).Contains("仅保留我的源码") && host.OutlineListForTest.Items.Count == 1);
                host.SetViewMode(ViewMode.Source);
                host.LoadFileForTest(a);
                Check("纯源码换档移除旧预览及查找索引", host.Rc2NoPreview && host.OutlineListForTest.Items.Count == 1);
                host.SetViewMode(ViewMode.Split);
                Check("回到分栏显示当前文档", host.Rc2CurrentPreview && Rc2PreviewText(host).Contains("第一份"));

                host.OpenAfterConfirmForTest(c);
                host.OpenStartupTab(a);
                var other = host.ActiveTabForTest;
                other.SourceBoxForTest.AppendText("待保存");
                host.OpenStartupTab(c);
                host.Rc2History(true);
                Check("后退复用同窗口已打开的目标并保留修改", host.ActiveTabForTest == other &&
                    other.IsDirtyForTest && host.TabCountForTest == 2 && host.CurrentPath == c);
                other.Rc2History(false);
                Check("前进返回原标签", host.ActiveTabForTest == host && host.TabCountForTest == 2);
                var old = other.PreviewDocumentForTest;
                other.Rc2Style();
                bool delayed = old == other.PreviewDocumentForTest;
                host.SourceBoxForTest.AppendText("另一处编辑");
                bool blocked = !host.SaveToSelectedPath(Path.Combine(folder, ".", "a.MD"), delegate { return null; });
                Check("另存到已打开路径时保留两页内容，允许切换而不覆盖", blocked &&
                    host.ActiveTabForTest == other && other.CurrentPath == a && host.CurrentPath == c &&
                    !File.ReadAllText(a).Contains("另一处编辑") && other.IsDirtyForTest && host.IsDirtyForTest);
                Check("隐藏页排版推迟到激活", delayed && old != other.PreviewDocumentForTest && other.Rc2CurrentPreview);
                Check("两边的编辑均仍可撤销", host.SourceBoxForTest.Undo() && other.SourceBoxForTest.Undo() &&
                    !host.IsDirtyForTest && !other.IsDirtyForTest);
                other.TogglePinForTest();
                other.CloseTabForTest();
                Check("固定标签须先取消固定才能单独关闭", other.PinnedForTest && host.TabCountForTest == 2);
                other.OpenAfterConfirmForTest(b);
                Check("固定标签打开链接不会覆盖本页", other.CurrentPath == a && host.ActiveTabForTest.CurrentPath == b);
                host.ActiveTabForTest.CloseTabForTest();
                other.TogglePinForTest();
                other.CloseTabForTest();
                host.Rc2Visit();
                host.NewDocumentForTest();
                bool clear = host.HistoryCountForTest == 0;
                host.Rc2Visit();
                bool pushed = host.HistoryCountForTest == 1;
                host.Rc2History(true);
                host.Rc2History(false);
                Check("新文档清旧历史，未命名文档可前进和后退", clear && pushed &&
                    host.HistoryCountForTest == 1 && host.CurrentPath == null);
                Rc2SourceChecks(host);
                host.LoadFileForTest(a);
                Check("非普通路径不自动监控或读取，保留手动重载入口", host.Rc2ManualOnly());
                Check("对比弹窗挂起监控且关闭后只安排一次复查", host.Rc2WatchDeferred());
                Check("监控错误后重建监控器", host.Rc2SimulateWatcherError());
                using (File.Open(a, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    host.CheckDiskStateForTest();
                    Check("占用时安排重试且保留当前内容", host.Rc2WatchRetried && host.SourceBoxForTest.Text.Contains("第一份"));
                }
                host.LoadFileForTest(b);
                Check("切换文档不继承上次重试计数", host.Rc2WatchReady);
                host.SourceBoxForTest.AppendText("正在输入");
                host.Close();
                Check("关闭过程中停止监控、预览和标记定时器", host.Rc2Stopped);
                host = null;

                string entries = "+" + AppSettings.Encode(a) + "\n-" + AppSettings.Encode(b) + "\n-" + AppSettings.Encode(c);
                settings.SessionTabs = entries;
                settings.SetLastDocument(c);
                string recent = String.Join("|", settings.RecentFiles);
                host = new MainWindow(null, null, true);
                host.RestoreTabsForTest();
                Check("还原会话保留最近记录、上次文件及顺序", host.TabCountForTest == 3 &&
                    host.ActiveTabForTest.CurrentPath == c && String.Join("|", settings.RecentFiles) == recent);
                host.Rc2RestoreDraft(new DraftInfo { Text = "尚未保存", SavedUtc = DateTime.UtcNow });
                Check("恢复未命名草稿时会话共存", host.TabCountForTest == 4 && host.ActiveTabForTest.IsDirtyForTest &&
                    host.ActiveTabForTest.CurrentPath == null && host.ActiveTabForTest.SourceBoxForTest.Text == "尚未保存");
                host.Rc2RestoreDraft(new DraftInfo { DocumentPath = a, Text = "第一份的草稿", SavedUtc = DateTime.UtcNow });
                Check("同路径草稿恢复到固定标签", host.TabCountForTest == 4 && host.ActiveTabForTest.PinnedForTest &&
                    host.ActiveTabForTest.CurrentPath == a && host.ActiveTabForTest.SourceBoxForTest.Text == "第一份的草稿");
                ThemedDialog.TestResponder = delegate { return 2; };
                host.Close();
                Check("取消退出后保留会话和草稿", host.TabCountForTest == 4 && !host.Rc2Stopped &&
                    File.Exists(host.ActiveTabForTest.DraftPathForTest));
                ThemedDialog.TestResponder = AuditResponder;
                host.Close();
                Check("放弃草稿退出时固定顺序和原文件均保留", settings.SessionTabs == entries &&
                    File.ReadAllText(a).Contains("20%20浓度") && !File.ReadAllText(a).Contains("草稿"));
                host = new MainWindow(null, null, true);
                host.Close();
                Check("会话未恢复完成就退出，仍保留有效清单", settings.SessionTabs == entries);
                host = null;
                Rc2StorageTransitions(folder, settings, b);
            }
            finally
            {
                ThemedDialog.TestResponder = AuditResponder;
                CloseQuietly(host);
                ThemedDialog.TestResponder = null;
                ReaderApp.InitializeForTests(previous);
            }
        }

        private static void Rc2StorageTransitions(string folder, AppSettings settings, string other)
        {
            string path = WriteText(folder, "snapshot.md", "原始版本");
            string destination = Path.Combine(folder, "copy.md");
            string rejected = Path.Combine(folder, "rejected.md");
            MainWindow page = null;
            try
            {
                page = new MainWindow(path, null, true);
                page.OpenStartupTab(other);
                page.OpenStartupTab(path);
                ThemedDialog.TestResponder = delegate(string title)
                {
                    if (title != "目标文件已打开") return 2;
                    File.WriteAllText(path, "外部更新", new UTF8Encoding(false));
                    page.CheckDiskStateForTest();
                    return 1;
                };
                bool saved = page.SaveToSelectedPath(other, delegate { return destination; });
                Check("另存确认期间暂停自动刷新，界面与新文件采用同一快照", saved &&
                    page.CurrentPath == destination && !page.IsDirtyForTest && page.SourceBoxForTest.Text == "原始版本" &&
                    File.ReadAllText(destination) == page.SourceBoxForTest.Text && File.ReadAllText(path) == "外部更新");
                ThemedDialog.TestResponder = delegate(string title) { return title == "目标文件已打开" ? 1 : 2; };
                bool stale = page.SaveToSelectedPath(other, delegate
                {
                    page.SourceBoxForTest.AppendText("新输入");
                    return rejected;
                });
                Check("确认期间正文变化时不写过期字节", !stale && !File.Exists(rejected) && page.IsDirtyForTest);
                bool altered = page.SaveToSelectedPath(other, delegate
                {
                    page.SetLineEndingForTest(LineEnding.Lf);
                    return rejected;
                });
                Check("确认期间编码或换行变化时不写过期字节", !altered && !File.Exists(rejected) && page.IsDirtyForTest);
                string link = WriteText(folder, "下一篇.md", "下一篇");
                ThemedDialog.TestResponder = delegate(string title)
                {
                    if (!title.StartsWith("是否保存", StringComparison.Ordinal)) return 2;
                    File.Move(link, Path.Combine(folder, "已移动.md"));
                    return 1;
                };
                page.OpenAfterConfirmForTest(link);
                Check("确认期间链接目标失效，保留原文档和未保存草稿", page.CurrentPath == destination &&
                    page.IsDirtyForTest && File.Exists(page.DraftPathForTest) && page.SourceBoxForTest.Text.Contains("新输入"));
                bool protectedWhileShowingError = false;
                string busy = WriteText(folder, "占用.md", "占用期间不可读取");
                ThemedDialog.TestResponder = delegate(string title)
                {
                    if (title.StartsWith("是否保存", StringComparison.Ordinal)) return 1;
                    if (title == "无法打开文件")
                    {
                        page.SaveDraftForTest();
                        protectedWhileShowingError = File.Exists(page.DraftPathForTest);
                    }
                    return 0;
                };
                using (File.Open(busy, FileMode.Open, FileAccess.Read, FileShare.None)) page.OpenAfterConfirmForTest(busy);
                Check("链接文件被占用时，错误弹窗显示期间即恢复草稿保护", protectedWhileShowingError && page.IsDirtyForTest);
                ThemedDialog.TestResponder = AuditResponder;
                page.Close();
                string session = "+" + AppSettings.Encode(path) + "\n-" + AppSettings.Encode(other);
                settings.SessionTabs = session;
                settings.SetLastDocument(other);
                string hidden = Path.Combine(folder, "暂时移走.md");
                File.Move(path, hidden);
                page = new MainWindow(null, null, true);
                page.RestoreTabsForTest();
                page.Close();
                File.Move(hidden, path);
                Check("文件暂时不可用时保留原固定位置", settings.SessionTabs == session);
                page = new MainWindow(null, null, true);
                page.RestoreTabsForTest();
                page.OpenStartupTab(path);
                Check("原文件回来后仍按固定标签恢复", page.ActiveTabForTest.PinnedForTest && page.TabCountForTest == 2);
                page.Close();

                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    page = new MainWindow(null, new DraftInfo { DocumentPath = path, Text = "", SavedUtc = DateTime.UtcNow }, true);
                    int prompts = 0;
                    ThemedDialog.TestResponder = delegate { ++prompts; return 2; };
                    page.Close();
                    Check("原件被占用时保留全选删除的空草稿，取消关闭仍可恢复", prompts > 0 &&
                        page.IsDirtyForTest && !page.Rc2Stopped && File.Exists(page.DraftPathForTest));
                }
                ThemedDialog.TestResponder = AuditResponder;
                page.Close();
                string oldFolder = Directory.CreateDirectory(Path.Combine(folder, "old")).FullName;
                string movedFolder = Path.Combine(folder, "moved");
                string child = WriteText(oldFolder, "moved.md", "保留本地正文");
                page = new MainWindow(child, null, true);
                Directory.Move(oldFolder, movedFolder);
                page.CheckDiskStateForTest();
                Check("父目录移走时保护本地正文并保留草稿", page.IsDirtyForTest &&
                    File.Exists(page.DraftPathForTest) && page.SourceBoxForTest.Text == "保留本地正文");
                Directory.Move(movedFolder, oldFolder);
                page.CheckDiskStateForTest();
                Check("目录恢复且磁盘版本一致后清理临时草稿", !page.IsDirtyForTest &&
                    page.Rc2WatchReady && !File.Exists(page.DraftPathForTest));
            }
            finally
            {
                ThemedDialog.TestResponder = AuditResponder;
                CloseQuietly(page);
            }
        }

        private static void Rc2SourceChecks(MainWindow host)
        {
            var source = host.SourceBoxForTest;
            source.Text = "零\r一\r\n二\n末\r";
            Check("源码逻辑行支持单独回车、换行、回车换行和末尾空行",
                host.Rc2Line(source.Text.Length) == 4 && host.Rc2Line(5) == 2 &&
                String.Join("|", Enumerable.Range(0,5).Select(host.Rc2LineText)) == "零|一|二|末|");
            string[] tasks = { "前\r文\r\n\r\n- [ ] 第一\r\n- [ ] 第二", "- - [ ] 嵌套", "\uFEFF- [ ] 首行",
                "说明[^n]\r\n\r\n[^n]: - [ ] 脚注", "> -\t[ ] 引用", "- [ ] - [ ] 同行" };
            foreach (string text in tasks)
            {
                source.Text = text;
                host.RenderForTest();
                var target = FindLogical<Button>(host.PreviewDocumentForTest);
                if (target != null) target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                int column = text.IndexOf("[ ]", StringComparison.Ordinal) + 1;
                Check("任务仅改指定字符 " + text.Substring(text.LastIndexOf(' ') + 1),
                    source.Text == text.Remove(column,1).Insert(column,"x") && source.Undo() && source.Text == text);
            }
            string body = String.Concat(Enumerable.Range(0,30).Select(i => i + new string('a',80) + "\r\n\r\n"));
            foreach (var pair in new[] { new[] {"字段", "字段: 值", "---"}, new[] {"字段: 值", "字段: 值", "结束"} })
            {
                source.Text = "---\r\n\r\n" + pair[0] + "\r\n\r\n" + pair[2] + "\r\n\r\n" + body;
                host.RenderForTest();
                string closing = pair[2] == "---" ? "---" : "...";
                source.Text = "---\r\n\r\n" + pair[1] + "\r\n\r\n" + closing + "\r\n\r\n" + body;
                bool full = !host.PatchForTest();
                host.RenderForTest();
                Check("候选 YAML 头变化触发完整解析 " + pair[0], full && !Rc2PreviewText(host).Contains("字段"));
            }
            source.Text = "一\r二\r三\r\n\r\n重复\r\n\r\n重复\r\n\r\n" + body;
            host.RenderForTest();
            host.Rc2RetryTimer(900);
            source.Text = source.Text.Replace("重复\r\n\r\n重复", "重复\r\n\r\n已更新");
            Check("耗时的完整排版后首次编辑仍及时尝试增量预览", host.Rc2Delay <= 150);
            bool changed = host.PatchForTest();
            var updated = Rc2PreviewText(host);
            Check("增量命中后恢复短防抖", changed && host.Rc2Delay <= 150);
            host.RenderForTest();
            Check("单独回车后的重复段落只更新目标，增量与全量相同", updated.Contains("已更新") && updated == Rc2PreviewText(host));
        }
    }
}
