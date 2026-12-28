using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using Microsoft.Win32;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private readonly DraftSession draftSession;
        private string currentPath;
        private readonly DocumentCheckpoint checkpoint = new DocumentCheckpoint();
        private TextFormat format = TextFormat.Default();
        private bool suppressChanges;
        private bool allowClose;
        private bool discardedOnClose;
        private FileSystemWatcher watcher;
        private DispatcherTimer externalCheckTimer;
        private bool loadedExplicitFile;
        private bool savingDocument;
        private bool draftBaselineUnknown;
        private string draftOriginalPath;

        private bool IsDirty
        {
            get { return draftBaselineUnknown || checkpoint.Edited(source.Text, format) || (checkpoint.Missing && !String.IsNullOrEmpty(currentPath)); }
        }

        public string CurrentPath { get { return currentPath; } }

        // ------------------------------------------------------------------ startup

        private void LoadInitialDocument(string startupFile, DraftInfo draft, string startupFragment)
        {
            sessionRestorePending = isPrimaryWindow && settings.OpenLastFileOnStartup && settings.ReopenTabs &&
                !AppSettings.PrivateSession && String.IsNullOrEmpty(startupFile) && !String.IsNullOrEmpty(settings.SessionTabs);
            if (draft != null) { RestoreDraft(draft); return; }
            if (!String.IsNullOrEmpty(startupFile))
            {
                loadedExplicitFile = true;
                if (LoadFile(startupFile, 0, startupFragment, null)) return;
            }
            if (isPrimaryWindow && !AppSettings.PrivateSession && settings.OpenLastFileOnStartup &&
                LinkPolicy.IsOrdinaryPath(settings.LastFile) && File.Exists(settings.LastFile))
            {
                if (LoadDocument(settings.LastFile, 0, null, null, false, true, false)) return;
            }
            ResetDocument("", null, TextFormat.Default(), "", null);
            ShowStartPage(true);
        }

        private void WindowLoaded(object sender, RoutedEventArgs e)
        {
            EnsureScrollViewers();
            UpdatePreviewPadding();
            FocusPrimaryPane();
            RefreshRecentLists();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate
            {
                if (windowClosed) return;
                if (!String.IsNullOrEmpty(PendingStartupMessage))
                {
                    ThemedDialog.Inform(Host, "有文件无法打开", PendingStartupMessage, DialogIcon.Warning);
                    PendingStartupMessage = null;
                }
                if (AppSettings.PrivateSession) SetStatus("临时会话，不写入设置、历史和自动草稿。请手动保存文件。", false);
                else if (isPrimaryWindow)
                {
                    RestoreTabs();
                    bool recovered = OfferDraftRecovery();
                    if (!recovered) CheckDefaultAppReminder();
                }
            }));
        }

        private void ShowStartPage(bool show)
        {
            if (show && immersive) ToggleImmersion();
            startPage.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) RefreshRecentLists();
        }

        // ------------------------------------------------------------------ document state

        private void ResetDocument(string text, string path, TextFormat textFormat, string onDiskText, byte[] diskBytes)
        {
            if (!String.Equals(currentPath, path, StringComparison.OrdinalIgnoreCase)) SaveReadingPosition();
            ScienceDocumentReset(path);
            ReviewDocumentReset();
            documentGeneration++;
            CancelPendingLocation();
            if (!keepNavigationHistory && (path == null || !String.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase)))
            {
                history.Clear();
                UpdateNavigationButtons();
            }
            HideInfoBar();
            ClearPreview();
            readingPositionMoved = false;
            restoredSourceOffset = restoredPreviewOffset = double.NaN;
            lastReadingPaneWasSource = viewMode == ViewMode.Source;
            StopDraftTimers();
            suppressChanges = true;
            try
            {
                currentPath = path;
                draftBaselineUnknown = false;
                draftOriginalPath = null;
                monitoredLocalPath = null;
                format = textFormat ?? TextFormat.Default();
                checkpoint.Record(onDiskText, format, diskBytes);
                discardedOnClose = false;
                ReplaceTextWithoutUndo(source, text ?? "");
                source.CaretIndex = 0;
            }
            finally { suppressChanges = false; }
            source.ScrollToHome();
            SetupWatcher();
            RenderNow(false);
            UpdateDirtyState();
            UpdateWordCount();
            UpdatePosition();
            UpdateFormatIndicator();
            LibraryDocumentChanged();
        }

        /// <summary>
        /// Loading another document (or reloading this one) is not an edit: the new text replaces the old one
        /// and the undo history starts empty, so Ctrl+Z can never bring back a different file's content.
        /// </summary>
        internal static void ReplaceTextWithoutUndo(TextBox box, string text)
        {
            int limit = box.UndoLimit;
            box.IsUndoEnabled = false;
            box.Text = text;
            box.IsUndoEnabled = true;
            // Setting UndoLimit empties the undo and redo stacks.
            box.UndoLimit = 0;
            box.UndoLimit = limit;
        }

        private bool keepNavigationHistory;
        private bool LoadFile(string path, int forcedCodePage, string fragment, double? previewOffset)
        {
            return LoadDocument(path, forcedCodePage, fragment, previewOffset, true, true, false);
        }

        private bool LoadDocument(string path, int forcedCodePage, string fragment, double? previewOffset,
            bool rememberFile, bool resumePosition, bool navigating)
        {
            string full;
            byte[] bytes;
            DecodedText decoded;
            try
            {
                full = Path.GetFullPath(path);
                bytes = TextFileCodec.ReadAllBytesShared(full);
                decoded = TextFileCodec.Decode(bytes, forcedCodePage);
                // The review reload path covers both F5 and reopening with another encoding.
                // Normal opening, tab navigation and deliberately discarded drafts do not
                // copy a document to the profile just because it was read.
                if (navigating && !rememberFile && String.Equals(currentPath, full, StringComparison.OrdinalIgnoreCase))
                    BackUpRefresh(bytes, decoded);
            }
            catch (Exception ex)
            {
                // The current document stays open. If the user had just chosen "don't save" to leave it,
                // re-arm the draft before the error dialog pumps the dispatcher.
                if (discardedOnClose)
                {
                    discardedOnClose = false;
                    SaveDraftIfDirty();
                }
                ThemedDialog.Show(Host, "无法打开文件", ex.Message, path, DialogIcon.Warning, new string[] { "确定" }, 0, 0);
                return false;
            }
            keepNavigationHistory = navigating;
            try { ResetDocument(decoded.Text, full, decoded.Format, decoded.Text, bytes); }
            finally { keepNavigationHistory = false; }
            draftSession.Delete();
            ReleaseRecoveredDraft(true);
            historyEpoch = settings.HistoryEpoch;
            Host.unavailableSessionTabs.RemoveAll(record =>
                String.Equals(AppSettings.Decode(record.Value.Substring(1)), full, StringComparison.OrdinalIgnoreCase));
            if (rememberFile)
            {
                if (Host.isPrimaryWindow) settings.SetLastDocument(full);
                settings.AddRecent(full);
                settings.Save();
                ReaderApp.NotifyRecentChanged();
            }
            ShowStartPage(false);

            string message = "已打开 " + Path.GetFileName(full);
            if (decoded.Format.DecodedWithFallback) message += "（不是有效的 UTF-8，已按 " + decoded.Format.EncodingLabel + " 解码）";
            else if (forcedCodePage != 0) message += "（按 " + decoded.Format.EncodingLabel + " 重新解码）";
            if (decoded.Format.MixedLineEndings) message += "；文件混用了多种换行符，保存时将统一为 " + decoded.Format.LineEndingLabel;
            if (previewFailure == null) SetStatus(longFlowPending ? "正在排版全文，可先阅读开头…" : message, true);
            if (decoded.Format.LossyDecode)
                ShowInfoBar(DialogIcon.Warning, "“" + Path.GetFileName(full) + "”中含异常空字符或无法按 " + decoded.Format.EncodingLabel + " 解码的字节，请核对编码或另存。",
                    new InfoAction("更改编码…", delegate { ShowEncodingMenu(); }));

            if (!String.IsNullOrEmpty(fragment)) ScrollToAnchorWhenReady(fragment);
            else if (previewOffset.HasValue) RestorePreviewOffsetWhenReady(previewOffset.Value);
            else if (resumePosition) RestoreReadingPositionWhenReady(ReadingPosition.Load(full));
            return true;
        }

        private void UpdateDirtyState()
        {
            bool dirty = IsDirty;
            string name = String.IsNullOrEmpty(currentPath) ? "未命名.md" : Path.GetFileName(currentPath);
            fileNameText.Text = name;
            dirtyDot.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
            string directory = String.IsNullOrEmpty(currentPath) ? "" : Path.GetDirectoryName(currentPath);
            fileDirectoryText.Text = directory;
            fileDirectoryText.ToolTip = String.IsNullOrEmpty(currentPath) ? null : currentPath;
            tabTitle = (AppSettings.PrivateSession ? "〔临时会话〕" : "") + (dirty ? "• " : "") + name + " — 墨读 Markdown";
            UpdateTabTitle(name, dirty);
            AutomationProperties.SetName(fileNameButton, "文件操作：" + name + (dirty ? "，有未保存的更改" : ""));
            if (!statusTimer.IsEnabled) RefreshDirtyStatus();
        }

        internal void ReportSettingsFailure() { SetStatus("偏好设置暂未写入，下次更改时将重试。", true); }

        private void SourceTextChanged(object sender, TextChangedEventArgs e)
        {
            if (suppressChanges) return;
            // New typing is not part of what the user chose to discard earlier; protect it with a draft again.
            discardedOnClose = false;
            if (startPage.Visibility == Visibility.Visible) ShowStartPage(false);
            UpdateDirtyState();
            ScheduleRender();
            if (!AppSettings.PrivateSession)
            {
                draftTimer.Stop(); draftTimer.Start();
                if (!draftDeadlineTimer.IsEnabled) draftDeadlineTimer.Start();
            }
            metricsTimer.Stop(); metricsTimer.Start();
            if (findBar.Visibility == Visibility.Visible) InvalidateFindResults();
        }

        // ------------------------------------------------------------------ new / open / save

        private void NewDocument()
        {
            if (!ConfirmDiscardOrSave()) return;
            ResetDocument("", null, TextFormat.Default(), "", null);
            draftSession.Delete();
            ReleaseRecoveredDraft(true);
            ShowStartPage(false);
            if (viewMode == ViewMode.Preview) SetViewMode(ViewMode.Split);
            source.Focus();
            SetStatus("新文档", true);
        }

        private void OpenWithDialog()
        {
            OpenFileDialog dialog = new OpenFileDialog();
            dialog.Title = "打开 Markdown";
            dialog.Filter = "Markdown 文件 (*.md;*.markdown;*.mdown;*.mkd;*.mkdn)|*.md;*.markdown;*.mdown;*.mkd;*.mkdn|文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*";
            dialog.Multiselect = true;
            string folder = !String.IsNullOrEmpty(currentPath) ? Path.GetDirectoryName(currentPath) : settings.LastDirectory;
            if (LinkPolicy.IsOrdinaryPath(folder) && Directory.Exists(folder)) dialog.InitialDirectory = folder;
            if (dialog.ShowDialog(Host) != true) return;
            string[] files = dialog.FileNames;
            if (files.Length == 0) return;
            foreach (var path in files) if (!OpenDocumentTab(path)) break;
        }

        private bool SaveDocument(bool saveAs)
        {
            return SaveWithSnapshot(delegate
            {
                return saveAs || String.IsNullOrEmpty(currentPath) ? ChooseSavePath(saveAs) : currentPath;
            }, delegate { return ChooseSavePath(true); });
        }

        private string ChooseSavePath(bool saveAs)
        {
            SaveFileDialog dialog = new SaveFileDialog();
            dialog.Title = saveAs ? "另存为" : "保存 Markdown";
            dialog.Filter = "Markdown 文件 (*.md)|*.md|Markdown 文件 (*.markdown)|*.markdown|文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*";
            dialog.DefaultExt = ".md";
            dialog.AddExtension = true;
            dialog.FileName = String.IsNullOrEmpty(currentPath) ? SuggestFileName() : Path.GetFileName(currentPath);
            string folder = !String.IsNullOrEmpty(currentPath) ? Path.GetDirectoryName(currentPath) : settings.LastDirectory;
            if (LinkPolicy.IsOrdinaryPath(folder) && Directory.Exists(folder)) dialog.InitialDirectory = folder;
            return dialog.ShowDialog(Host) == true ? dialog.FileName : null;
        }

        internal bool SaveToSelectedPath(string target, Func<string> chooseAlternative)
        {
            return SaveWithSnapshot(delegate { return target; }, chooseAlternative);
        }

        private bool SaveWithSnapshot(Func<string> chooseTarget, Func<string> chooseAlternative)
        {
            if (savingDocument || windowClosed) return false;
            savingDocument = true;
            try
            {
                int generation = documentGeneration;
                string text = source.Text;
                TextFormat storage = format.Clone();
                string target = chooseTarget();
                return !String.IsNullOrEmpty(target) && SaveSnapshot(target, chooseAlternative, generation, text, storage);
            }
            finally { savingDocument = false; ResumeExternalCheck(); }
        }

        private bool SaveSnapshot(string target, Func<string> chooseAlternative, int generation, string text, TextFormat storage)
        {
            // A Save As target has already been confirmed by the file picker. Capture
            // it before an encoding question can pump messages or delay this save.
            var destination = new DocumentDestination();
            try { destination.Select(target, currentPath); }
            catch (Exception ex)
            {
                ThemedDialog.Show(Host, "无法确认另存为目标", ex.Message, target, DialogIcon.Warning, new[] { "确定" }, 0, 0);
                return false;
            }
            // Prepare the bytes first: the question about switching to UTF-8 must not sit between
            // the check for changes made by other programs and the actual write.
            byte[] bytes;
            bool switchToUtf8 = false;
            try { bytes = TextFileCodec.Encode(text, storage); }
            catch (UnencodableTextException ex)
            {
                TextFormat utf8 = storage.Clone();
                utf8.CodePage = 65001;
                utf8.Bom = false;
                try { bytes = TextFileCodec.Encode(text, utf8); }
                catch (UnencodableTextException)
                {
                    ThemedDialog.Inform(Host, "正文中有不完整的 Unicode 字符",
                        "无法无损转换为 UTF-8，原文件未改动。请检查最近粘贴或编辑的内容。", DialogIcon.Warning);
                    return false;
                }
                int choice = ThemedDialog.Show(Host, "无法用当前编码保存", ex.Message + "\n改用 UTF-8 保存可以保留所有字符。",
                    DialogIcon.Warning, new string[] { "改用 UTF-8 保存", "取消" }, 0, 1);
                if (choice != 0) return false;
                switchToUtf8 = true;
            }
            if (!CheckSavedDocumentSize(bytes.Length)) return false;

            string full;
            try
            {
                while (true)
                {
                    full = Path.GetFullPath(target);
                    bool same = String.Equals(full, currentPath, StringComparison.OrdinalIgnoreCase);
                    int verdict = same ? ConfirmOverwrite(full, destination) : ConfirmSaveDestination(full);
                    if (verdict == 0 && destination.Bytes != null)
                    {
                        try
                        {
                            VersionHistory.Capture(full, VersionReason.BeforeSave, destination.Bytes,
                                same && checkpoint.Hash == destination.Hash ? checkpoint.Format.CodePage : 0);
                        }
                        catch (Exception ex)
                        {
                            verdict = ThemedDialog.Show(Host, "无法备份原文件",
                                "原文件尚未改动。可另存为新文件，或检查数据目录后再试。", ex.Message,
                                DialogIcon.Warning, new[] { "取消保存", "另存为…" }, 0, 0) == 1 ? 1 : 2;
                        }
                    }
                    if (verdict == 0) break;
                    if (verdict != 1) return false;
                    target = chooseAlternative();
                    if (String.IsNullOrEmpty(target)) return false;
                    destination.Select(target, currentPath);
                }
                // File choosers and confirmation dialogs can run nested dispatcher loops.
                // Never mark a newer revision clean using bytes from an earlier snapshot.
                if (windowClosed || generation != documentGeneration || source.Text != text ||
                    !storage.SameStorage(format) || storage.ReadCodePage != format.ReadCodePage || storage.LossyDecode != format.LossyDecode)
                {
                    SetStatus("文档或编码在确认期间已变更，本次未写入，请重新保存。", true);
                    return false;
                }
                TextFileCodec.WriteAtomic(full, bytes, !AppSettings.PrivateSession, null, delegate { destination.Verify(full); });
                if (switchToUtf8) { format.CodePage = 65001; format.Bom = false; }
            }
            catch (Exception ex)
            {
                // Nothing was written: keep the previous baseline so the next save still detects
                // changes made by other programs in the meantime.
                ThemedDialog.Show(Host, "无法保存文件", ex.Message, target, DialogIcon.Warning, new string[] { "确定" }, 0, 0);
                return false;
            }

            string previousDirectory = String.IsNullOrEmpty(currentPath) ? null : Path.GetDirectoryName(currentPath);
            bool pathChanged = !String.Equals(full, currentPath, StringComparison.OrdinalIgnoreCase);
            if (pathChanged)
            {
                SaveReadingPosition();
                if (currentPath == null) history.NameUntitled(documentGeneration, full);
            }
            currentPath = full;
            // The file is now stored in this encoding. Detect it again next time when that is reliable;
            // otherwise keep reading it with the encoding the user picked (to open it or to save it).
            bool encodingPicked = format.ReadCodePage != 0 || checkpoint.Format == null || format.CodePage != checkpoint.Format.CodePage;
            format.ReadCodePage = format.IsSelfIdentifying || !encodingPicked ? 0 : format.CodePage;
            format.DecodedWithFallback = false;
            format.MixedLineEndings = false;
            format.LossyDecode = false;
            checkpoint.Record(text, format, bytes);
            string historyError = null;
            try { VersionHistory.Capture(full, VersionReason.Saved, bytes, format.CodePage); }
            catch (Exception ex) { historyError = ex.Message; }
            draftBaselineUnknown = false;
            draftOriginalPath = null;
            ReviewSaved(pathChanged);
            LibraryDocumentChanged(true);
            historyEpoch = settings.HistoryEpoch;
            if (Host.isPrimaryWindow) settings.SetLastDocument(full);
            settings.AddRecent(full);
            settings.Save();
            ReaderApp.NotifyRecentChanged();
            StopDraftTimers();
            draftSession.Delete();
            ReleaseRecoveredDraft(true);
            HideInfoBar();
            if (pathChanged) SetupWatcher();
            UpdateDirtyState();
            UpdateFormatIndicator();
            SetStatus("已保存 " + Path.GetFileName(full), true);
            if (historyError != null) ShowInfoBar(DialogIcon.Warning, "文件已保存，但未能完成版本备份。\n" + historyError,
                new InfoAction("版本历史…", ShowVersionHistory));
            if (pathChanged && !String.Equals(previousDirectory, Path.GetDirectoryName(full), StringComparison.OrdinalIgnoreCase)) RenderNow(true);
            return true;
        }

        private bool CheckSavedDocumentSize(int size)
        {
            if (size <= TextFileCodec.MaxDocumentBytes) return true;
            SaveDraftIfDirty();
            ThemedDialog.Inform(Host, "保存后文件会超过读取上限",
                "按所选编码写入后，文档将超过 32 MiB，无法在墨读中重新打开。文件未改动，当前编辑仍在窗口中。请尝试其他编码，或将正文拆分为较小的文档。",
                DialogIcon.Warning);
            return false;
        }

        private int ConfirmSaveDestination(string full)
        {
            MainWindow other = FindOpenTab(full);
            if (other == null)
                foreach (MainWindow page in ReaderApp.MainWindows)
                    if (page != this && !page.windowClosed && String.Equals(full, page.currentPath, StringComparison.OrdinalIgnoreCase))
                    {
                        other = page;
                        break;
                    }
            if (other == null) return 0;
            int choice = ThemedDialog.Show(Host, "目标文件已打开", "“" + Path.GetFileName(full) +
                "”已在其他标签页中打开。为保留两个版本，请选择其他文件名。", full, DialogIcon.Warning,
                new[] { "切换到该标签", "另存为…", "取消" }, 2, 2);
            if (choice == 0)
            {
                other.Host.ActivateTab(other);
                if (other.Host != Host && other.Host.IsVisible)
                {
                    if (other.Host.WindowState == WindowState.Minimized) other.Host.WindowState = WindowState.Normal;
                    other.Host.Activate();
                }
            }
            return choice == 1 ? 1 : 2;
        }

        /// <summary>
        /// Called right before writing over the current file. Makes sure it is still the version this window read or
        /// wrote (or the one the user has just agreed to overwrite) and asks about undecodable bytes. Every answer is
        /// followed by a fresh check, so a change another program makes while a question is open is never overwritten
        /// without asking. Returns 0 to write, 1 for "save as", anything else to cancel.
        /// </summary>
        private int ConfirmOverwrite(string target, DocumentDestination destination)
        {
            string expected = checkpoint.Hash;
            bool lossyConfirmed = false;
            while (File.Exists(target))
            {
                string name = Path.GetFileName(target);
                string current;
                try { destination.Read(target); current = destination.Hash; }
                catch (Exception)
                {
                    // An unknown version is not permission to overwrite.
                    return ThemedDialog.Show(Host, "无法读取磁盘上的文件", "无法核对“" + name + "”的当前内容。请另存为新文件或稍后重试。",
                        DialogIcon.Warning, new[] { "另存为…", "取消" }, 1, 1) == 0 ? 1 : 2;
                }
                if (current != expected)
                {
                    int choice = expected == null
                        ? ThemedDialog.Show(Host, "无法确认磁盘上的文件是否被修改过", "无法确认“" + name + "”是不是这些内容编辑时依据的版本（例如内容来自旧版本留下的草稿）。直接保存会覆盖磁盘上现在的内容。",
                            DialogIcon.Warning, new string[] { "覆盖保存", "另存为…", "取消" }, 1, 2)
                        : ThemedDialog.Show(Host, "磁盘上的文件已被修改", "“" + name + "”在你打开之后被其他程序修改过。直接保存会覆盖那些修改。",
                            DialogIcon.Warning, new string[] { "覆盖保存", "另存为…", "取消" }, 1, 2);
                    if (choice != 0) return choice;
                    expected = current;
                    continue;
                }
                if (format.LossyDecode && !lossyConfirmed)
                {
                    int choice = ConfirmLossyOverwrite();
                    if (choice != 0) return choice;
                    lossyConfirmed = true;
                    continue;
                }
                return 0;
            }
            destination.Clear();
            return 0;
        }

        /// <summary>0 when there are no undecodable bytes or the user agrees to replace them; otherwise 1 (save as) or 2 (cancel).</summary>
        private int ConfirmLossyOverwrite()
        {
            if (!format.LossyDecode) return 0;
            return ThemedDialog.Show(Host, "文件中有无法解码的字节", "文件含异常空字符或无法按 " + format.EncodingLabel + " 解码的字节。直接覆盖可能损坏原文。\n可以先用“用其他编码重新打开”找到正确的编码，或者另存为新文件。",
                DialogIcon.Warning, new string[] { "仍然保存", "另存为…", "取消" }, 2, 2);
        }

        private string SuggestFileName()
        {
            string heading = lastMarkdown == null ? null : lastMarkdown.FirstHeadingText();
            if (String.IsNullOrWhiteSpace(heading)) return "未命名.md";
            char[] invalid = Path.GetInvalidFileNameChars();
            System.Text.StringBuilder builder = new System.Text.StringBuilder();
            foreach (char c in heading.Trim()) builder.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            string name = builder.ToString();
            if (name.Length > 60) name = name.Substring(0, 60);
            name = name.TrimEnd(' ', '.');
            if (name.Length == 0) name = "未命名";
            if (System.Text.RegularExpressions.Regex.IsMatch(name, @"^(?:con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                name = "_" + name;
            return name + ".md";
        }

        /// <summary>Returns false when the user cancels. Choosing "don't save" also removes this window's draft.</summary>
        private bool ConfirmDiscardOrSave(bool deferDiscard = false)
        {
            if (!IsDirty) return ReviewConfirmPending(deferDiscard);
            string name = String.IsNullOrEmpty(currentPath) ? "未命名文档" : Path.GetFileName(currentPath);
            int choice = ThemedDialog.Show(Host, "是否保存对“" + name + "”的更改？", "如果不保存，这些更改会被丢弃。", DialogIcon.Question,
                new string[] { "保存", "不保存", "取消" }, 0, 2);
            if (choice == 0) return SaveDocument(false) && ReviewConfirmPending(deferDiscard);
            if (choice == 1 && ReviewConfirmPending(deferDiscard))
            {
                // Keep the on-disk recovery copy until the replacement or close succeeds.
                if (!deferDiscard) discardedOnClose = true;
                return true;
            }
            return false;
        }

        private void ReloadFromDisk()
        {
            if (String.IsNullOrEmpty(currentPath)) return;
            if (!File.Exists(currentPath)) { ThemedDialog.Inform(Host, "文件不存在", currentPath, DialogIcon.Warning); return; }
            if (IsDirty && ThemedDialog.Show(Host, "重新载入并替换当前编辑？", "将从磁盘重新读取“" + Path.GetFileName(currentPath) +
                "”。启用自动备份时会先保留当前正文，关闭备份或使用临时会话时，未保存的编辑会丢失。", DialogIcon.Warning,
                new string[] { "重新载入", "取消" }, 1, 1) != 0) return;
            if (ReviewConfirmPending(false)) ReloadForReview(format.ReadCodePage);
        }

        private void ReopenWithEncoding(int codePage)
        {
            if (String.IsNullOrEmpty(currentPath) || !File.Exists(currentPath)) return;
            if (IsDirty && ThemedDialog.Show(Host, "重新解码并替换当前编辑？",
                "启用自动备份时会先保留当前正文，关闭备份或使用临时会话时，未保存的编辑会丢失。", DialogIcon.Warning,
                new string[] { "重新打开", "取消" }, 1, 1) != 0) return;
            if (ReviewConfirmPending(false)) ReloadForReview(codePage);
        }

        private void SetSaveEncoding(int codePage, bool bom)
        {
            format.CodePage = codePage;
            format.Bom = bom;
            UpdateFormatIndicator();
            UpdateDirtyState();
            // A changed encoding is an unsaved change like any edit: protect it with a draft.
            SaveDraftIfDirty();
            SetStatus("保存时将使用 " + format.EncodingLabel + " 编码", true);
        }

        private void SetLineEnding(LineEnding ending)
        {
            format.LineEnding = ending;
            UpdateFormatIndicator();
            UpdateDirtyState();
            SaveDraftIfDirty();
            SetStatus("保存时将使用 " + format.LineEndingLabel + " 换行符", true);
        }

        // ------------------------------------------------------------------ drafts

        /// <summary>
        /// Writes this window's draft. It records the file version the edits are based on (and the read encoding and
        /// lossy-decode flag in the format), so a recovered draft is checked against the right version when saved.
        /// </summary>
        private bool WriteDraft()
        {
            return draftSession.Save(currentPath ?? draftOriginalPath, source.Text, format, String.IsNullOrEmpty(currentPath) ? null : checkpoint.Hash);
        }

        private void StopDraftTimers()
        {
            draftTimer.Stop();
            draftDeadlineTimer.Stop();
        }

        private void SaveDraftIfDirty()
        {
            StopDraftTimers();
            if (AppSettings.PrivateSession) return;
            if (IsDirty && !discardedOnClose)
            {
                if (WriteDraft()) ReleaseRecoveredDraft(true);
                else SetStatus("无法写入自动草稿，请尽快保存文件", false);
            }
            else draftSession.Delete();
        }

        /// <summary>
        /// A crash draft this window restored but could not yet replace with its own draft. It stays on disk
        /// (and claimed) until the content is safe elsewhere: in this window's draft, or saved to a file.
        /// </summary>
        private DraftInfo recoveredDraft;

        /// <param name="contentSafe">True: the content is saved elsewhere (or deliberately discarded), so delete the old draft.
        /// False: keep the old draft on disk for the next start.</param>
        private void ReleaseRecoveredDraft(bool contentSafe)
        {
            if (recoveredDraft == null) return;
            DraftInfo draft = recoveredDraft;
            recoveredDraft = null;
            if (contentSafe)
            {
                draft.Discard();
                if (draft.Id == "legacy") TryDeleteLegacyDraft();
            }
            else draft.Dispose();
        }

        public void EmergencySaveDraft()
        {
            try { if (IsDirty) WriteDraft(); }
            catch { }
        }

        /// <summary>Shows drafts left by windows that closed unexpectedly. Returns true when a dialog was shown.</summary>
        private bool OfferDraftRecovery()
        {
            List<DraftInfo> orphans = DraftSession.ClaimOrphans(draftSession.Id);
            if (orphans.Count == 0) return false;

            StackPanel list = new StackPanel();
            List<CheckBox> checks = new List<CheckBox>();
            foreach (DraftInfo draft in orphans)
            {
                CheckBox check = new CheckBox();
                check.IsChecked = true;
                check.Margin = new Thickness(0, 0, 0, 10);
                check.Tag = draft;
                StackPanel text = new StackPanel();
                TextBlock name = new TextBlock();
                name.Text = draft.DisplayName + "　" + draft.SavedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                name.FontWeight = FontWeights.SemiBold;
                text.Children.Add(name);
                string detail = String.IsNullOrEmpty(draft.DocumentPath) ? "尚未保存过的新文档" : draft.DocumentPath;
                string note = RecoveryNote(draft);
                if (note != null) detail += "\n" + note;
                string preview = FirstLine(draft.Text);
                if (preview.Length > 0) detail += "\n“" + preview + "”";
                TextBlock detailText = new TextBlock();
                detailText.Text = detail;
                detailText.FontSize = 12;
                detailText.TextWrapping = TextWrapping.Wrap;
                detailText.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                text.Children.Add(detailText);
                check.Content = text;
                checks.Add(check);
                list.Children.Add(check);
            }
            ScrollViewer scroller = new ScrollViewer();
            scroller.MaxHeight = 280;
            scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroller.Content = list;

            ThemedDialog dialog = new ThemedDialog(Host, "恢复草稿", "发现未保存的内容",
                "上次有窗口在关闭前没有保存（例如程序或系统异常退出）。勾选要恢复的草稿：", null, DialogIcon.Info,
                new string[] { "恢复所选", "丢弃所选", "稍后决定" }, 0, 2, null, scroller);
            dialog.ShowDialog();
            int choice = dialog.Result;

            foreach (CheckBox check in checks)
            {
                DraftInfo draft = (DraftInfo)check.Tag;
                bool selected = check.IsChecked == true;
                if (choice == 0 && selected)
                {
                    RestoreDraftTab(draft);
                }
                else if (choice == 1 && selected)
                {
                    draft.Discard();
                    if (draft.Id == "legacy") TryDeleteLegacyDraft();
                }
                else draft.Dispose();
            }
            return true;
        }

        /// <summary>
        /// What the recovery list says about a draft's original file. With the recorded base version this is exact,
        /// including changes made before the last draft was written; older drafts fall back to the file time.
        /// </summary>
        internal static string RecoveryNote(DraftInfo draft)
        {
            if (draft == null || String.IsNullOrEmpty(draft.DocumentPath)) return null;
            if (!LinkPolicy.IsOrdinaryPath(draft.DocumentPath)) return "原路径不适合自动打开，将恢复到未命名文档";
            try
            {
                if (!File.Exists(draft.DocumentPath)) return "注意：原文件已不存在";
                if (!String.IsNullOrEmpty(draft.BaseHash))
                {
                    string current = TextFileCodec.Hash(TextFileCodec.ReadAllBytesShared(draft.DocumentPath));
                    return current == draft.BaseHash ? null : "注意：原文件在编辑期间被其他程序修改过，恢复后保存时会先确认";
                }
                if (File.GetLastWriteTimeUtc(draft.DocumentPath) > draft.SavedUtc) return "注意：原文件在草稿之后又被修改过";
            }
            catch { }
            return null;
        }

        private static void TryDeleteLegacyDraft()
        {
            try { File.Delete(Path.Combine(AppSettings.DataDirectory, "draft.md~")); } catch { }
        }

        private static string FirstLine(string text)
        {
            if (String.IsNullOrEmpty(text)) return "";
            foreach (string line in text.Split('\n'))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0) continue;
                return trimmed.Length > 60 ? trimmed.Substring(0, 60) + "…" : trimmed;
            }
            return "";
        }

        private void RestoreDraft(DraftInfo draft)
        {
            string path = LinkPolicy.IsOrdinaryPath(draft.DocumentPath) ? Path.GetFullPath(draft.DocumentPath) : null;
            string disk = "";
            byte[] bytes = null;
            TextFormat textFormat = (draft.Format ?? TextFormat.Default()).Clone();
            TextFormat diskFormat = null;
            bool missing = false;
            if (path != null)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        bytes = TextFileCodec.ReadAllBytesShared(path);
                        // Read the file the way the draft's window read it: an encoding the user picked stays in effect.
                        DecodedText decoded = TextFileCodec.Decode(bytes, textFormat.ReadCodePage);
                        disk = decoded.Text;
                        diskFormat = decoded.Format;
                        // Saving would replace bytes that cannot be decoded: ask first, exactly as after opening the file.
                        if (decoded.Format.LossyDecode) textFormat.LossyDecode = true;
                    }
                    else missing = true;
                }
                catch { missing = !File.Exists(path); }
            }
            ResetDocument(draft.Text, path, textFormat, disk, bytes);
            historyEpoch = path == null ? -1 : settings.HistoryEpoch;
            // An empty draft may mean the user deleted every character. Failed reads
            // must not turn the placeholder empty string into a known saved baseline.
            draftBaselineUnknown = diskFormat == null && !String.IsNullOrEmpty(draft.DocumentPath);
            if (draftBaselineUnknown && path == null) draftOriginalPath = draft.DocumentPath;
            // Compare with how the file is stored on disk, so a draft that only changed the encoding or the line
            // endings still counts as unsaved.
            if (diskFormat != null) checkpoint.Format = diskFormat.Clone();
            // The edits are based on the version recorded in the draft, not on whatever is on disk now; a change made
            // by another program in between is then caught when saving. Unknown for drafts from older versions:
            // saving over the file asks first.
            if (path != null) checkpoint.Hash = draft.BaseHash;
            checkpoint.Missing = missing;
            ShowStartPage(false);
            // Take ownership: write this window's draft first, and remove the old one only once that worked.
            ReleaseRecoveredDraft(false);
            recoveredDraft = draft;
            bool persisted = WriteDraft();
            if (persisted) ReleaseRecoveredDraft(true);
            UpdateDirtyState();
            string when = draft.SavedUtc.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
            if (persisted)
                ShowInfoBar(DialogIcon.Info, "已恢复“" + draft.DisplayName + "”的草稿（" + when + "），尚未保存到文件。",
                    new InfoAction("保存", delegate { SaveDocument(false); }),
                    new InfoAction("放弃草稿", delegate { DiscardRecoveredDraft(); }));
            else
                ShowInfoBar(DialogIcon.Warning, "已恢复“" + draft.DisplayName + "”的草稿（" + when + "），但无法写入新的草稿文件，原草稿已保留。请尽快保存到文件。",
                    new InfoAction("保存", delegate { SaveDocument(false); }),
                    new InfoAction("放弃草稿", delegate { DiscardRecoveredDraft(); }));
        }

        private void DiscardRecoveredDraft()
        {
            if (ThemedDialog.Show(Host, "放弃恢复的草稿？", "草稿内容会被丢弃，无法撤销。", DialogIcon.Warning, new string[] { "放弃", "取消" }, 1, 1) != 0) return;
            if (!ReviewConfirmPending(false)) return;
            if (!String.IsNullOrEmpty(currentPath) && File.Exists(currentPath))
            {
                LoadFile(currentPath, format.ReadCodePage, null, null);
                return;
            }
            ResetDocument("", null, TextFormat.Default(), "", null);
            draftSession.Delete();
            ReleaseRecoveredDraft(true);
            ShowStartPage(true);
        }

        // ------------------------------------------------------------------ external changes

        private const string ManualReloadHint = "此位置不支持安全的自动监控。需要更新时请按 F5 手动重新载入。";
        private string monitoredLocalPath;

        private bool AllowAutomaticRead()
        {
            // Explicit Open, F5 and Save are user actions. A later watcher event is not.
            // Revalidate parents too, as a previously local folder can have changed.
            if (LinkPolicy.IsOrdinaryPath(currentPath))
            {
                monitoredLocalPath = currentPath;
                return true;
            }
            if (watcher != null) { watcher.Dispose(); watcher = null; }
            if (externalCheckTimer != null) externalCheckTimer.Stop();
            if (String.Equals(monitoredLocalPath, currentPath, StringComparison.OrdinalIgnoreCase) && !checkpoint.Missing)
            {
                // The directory itself may have vanished. Protect the in-memory copy
                // without probing a parent that can no longer be verified as local.
                checkpoint.Missing = true;
                UpdateDirtyState();
                SaveDraftIfDirty();
                LibraryDocumentChanged(true);
            }
            if (monitorWarning != ManualReloadHint)
            {
                monitorWarning = ManualReloadHint;
                ShowInfoBar(DialogIcon.Warning, monitorWarning, new InfoAction("手动载入", ReloadFromDisk));
            }
            return false;
        }

        private void SetupWatcher()
        {
            if (externalCheckTimer != null) externalCheckTimer.Stop();
            diskReadRetries = 0;
            externalCheckDeferred = false;
            monitorWarning = null;
            if (watcher != null)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
                watcher = null;
            }
            if (String.IsNullOrEmpty(currentPath) || !AllowAutomaticRead()) return;
            try
            {
                string directory = Path.GetDirectoryName(currentPath);
                var current = new FileSystemWatcher(directory, Path.GetFileName(currentPath));
                watcher = current;
                watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime;
                FileSystemEventHandler changed = delegate { WatcherSignal(current, false); };
                watcher.Changed += changed;
                watcher.Created += changed;
                watcher.Deleted += changed;
                watcher.Renamed += delegate { WatcherSignal(current, false); };
                watcher.Error += delegate { WatcherSignal(current, true); };
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                if (watcher != null) watcher.Dispose();
                watcher = null;
                ReportMonitorFailure("无法监控文件更改", ex);
            }
        }

        private void WatcherSignal(FileSystemWatcher current, bool failed)
        {
            if (windowClosed || Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
            {
                if (windowClosed || watcher != current) return;
                if (failed) SetupWatcher();
                ScheduleExternalCheck();
            }));
        }

        private string monitorWarning;
        private void ReportMonitorFailure(string reason, Exception error)
        {
            monitorWarning = reason + "，当前内容已保留。可手动重试。\n" + error.Message;
            ShowInfoBar(DialogIcon.Warning, monitorWarning, new InfoAction("重试", delegate
            {
                HideInfoBar();
                SetupWatcher();
                ScheduleExternalCheck();
            }));
        }

        private bool externalCheckDeferred;
        private void ResumeExternalCheck()
        {
            if (savingDocument || reviewModalDepth > 0 || !externalCheckDeferred) return;
            externalCheckDeferred = false;
            ScheduleExternalCheck();
        }

        private void ScheduleExternalCheck()
        {
            if (windowClosed) return;
            if (savingDocument || reviewModalDepth > 0) { externalCheckDeferred = true; return; }
            if (externalCheckTimer == null)
            {
                externalCheckTimer = new DispatcherTimer(DispatcherPriority.Background);
                externalCheckTimer.Interval = TimeSpan.FromMilliseconds(400);
                externalCheckTimer.Tick += delegate { externalCheckTimer.Stop(); CheckDiskState(); };
            }
            externalCheckTimer.Stop();
            externalCheckTimer.Start();
        }

        private void CheckExternalChangeOnActivate()
        {
            if (!String.IsNullOrEmpty(currentPath)) ScheduleExternalCheck();
        }

        private int diskReadRetries;

        /// <summary>
        /// Decodes the current file again after it changed on disk. An encoding the user picked stays in effect;
        /// otherwise the encoding is detected again (a new BOM or valid UTF-8 is honoured). Plain ASCII reads the same
        /// in every ANSI code page, so a file stored in one keeps it instead of silently turning into UTF-8.
        /// </summary>
        private DecodedText DecodeAgain(byte[] bytes)
        {
            if (format.ReadCodePage != 0) return TextFileCodec.Decode(bytes, format.ReadCodePage);
            DecodedText decoded = TextFileCodec.Decode(bytes, 0);
            if (!format.IsSelfIdentifying && decoded.Format.CodePage == 65001 && !decoded.Format.Bom && IsPlainAscii(bytes))
            {
                decoded.Format.CodePage = format.CodePage;
                decoded.Format.Bom = format.Bom;
                decoded.Format.DecodedWithFallback = format.DecodedWithFallback;
            }
            return decoded;
        }

        private static bool IsPlainAscii(byte[] bytes)
        {
            foreach (byte b in bytes) if (b >= 0x80) return false;
            return true;
        }

        private void CheckDiskState()
        {
            if (windowClosed || String.IsNullOrEmpty(currentPath)) return;
            // A comparison or note editor owns a stable document snapshot while open.
            if (savingDocument || reviewModalDepth > 0) { externalCheckDeferred = true; return; }
            if (!AllowAutomaticRead()) return;
            if (watcher == null && monitorWarning == ManualReloadHint)
            {
                if (infoText.Text == monitorWarning) HideInfoBar();
                SetupWatcher();
                if (monitorWarning == ManualReloadHint) return;
            }
            if (!File.Exists(currentPath))
            {
                if (!checkpoint.Missing)
                {
                    checkpoint.Missing = true;
                    UpdateDirtyState();
                    LibraryDocumentChanged(true);
                    // The window now holds the only copy of the text: keep a draft right away, not only after the next edit.
                    SaveDraftIfDirty();
                    ShowInfoBar(DialogIcon.Warning, "“" + Path.GetFileName(currentPath) + "”已被删除、移动或重命名。内容仍保留在这里，保存时会在原位置重新创建。",
                        new InfoAction("另存为…", delegate { SaveDocument(true); }));
                }
                return;
            }
            byte[] bytes;
            try { bytes = TextFileCodec.ReadStableDocument(currentPath); diskReadRetries = 0; }
            catch (Exception ex)
            {
                // The writer may still hold the file; try again shortly.
                if (diskReadRetries++ < 5) ScheduleExternalCheck();
                else
                {
                    diskReadRetries = 0;
                    ReportMonitorFailure("暂时无法读取磁盘版本", ex);
                }
                return;
            }
            if (watcher != null && monitorWarning != null)
            {
                if (infoText.Text == monitorWarning) HideInfoBar();
                monitorWarning = null;
            }
            string hash = TextFileCodec.Hash(bytes);
            if (checkpoint.Missing || (hash != checkpoint.Hash && hash != reviewPendingHash)) LibraryDocumentChanged(true);
            if (checkpoint.Missing)
            {
                checkpoint.Missing = false;
                HideInfoBar();
                if (!IsDirty) draftSession.Delete();
            }
            if (hash == checkpoint.Hash)
            {
                ReviewDiskUnchanged();
                UpdateDirtyState();
                return;
            }
            // Unknown base version (a draft left by an older version): whether the file changed cannot be told, so
            // nothing is claimed here; saving over the file asks first.
            if (checkpoint.Hash == null && IsDirty) { UpdateDirtyState(); return; }

            if (reviewFrozen || IsDirty || ReviewNeedsSave)
            {
                ReviewExternalChange(hash);
                return;
            }
            DecodedText decoded;
            try { decoded = DecodeAgain(bytes); }
            catch (Exception ex) { ReportMonitorFailure("无法解码磁盘版本", ex); return; }
            try { BackUpRefresh(bytes, decoded, hash); }
            catch (Exception ex) { ReportMonitorFailure("无法完成版本备份，已暂停本次刷新", ex); return; }
            ReviewLocation location = CaptureReviewLocation();
            string previousEncoding = format.EncodingLabel;
            ResetDocument(decoded.Text, currentPath, decoded.Format, decoded.Text, bytes);
            draftSession.Delete();
            ReviewAfterRefresh(location);
            string refreshed = "已自动刷新 · " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            if (reviewDiff != null) refreshed += "  ·  " + reviewDiff.Summary;
            if (decoded.Format.EncodingLabel != previousEncoding) refreshed += "（编码变为 " + decoded.Format.EncodingLabel + "）";
            if (previewFailure == null) SetStatus(refreshed, true);
            if (decoded.Format.LossyDecode)
                ShowInfoBar(DialogIcon.Warning, "“" + Path.GetFileName(currentPath) + "”中有不符合 " + decoded.Format.EncodingLabel + " 编码的字节，已显示为 �。直接保存会永久替换这些字节；可以先用其他编码重新打开。",
                    new InfoAction("更改编码…", delegate { ShowEncodingMenu(); }));
        }

        // ------------------------------------------------------------------ recent files

        public void RefreshRecentLists()
        {
            if (recentList == null) return;
            recentList.Items.Clear();
            foreach (string path in settings.RecentFiles)
            {
                ListBoxItem item = new ListBoxItem();
                item.Tag = path;
                bool exists = SafeExists(path);
                StackPanel content = new StackPanel();
                TextBlock name = new TextBlock();
                name.Text = SafeFileName(path);
                name.FontSize = 12.5;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                if (String.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase)) name.FontWeight = FontWeights.SemiBold;
                content.Children.Add(name);
                TextBlock folder = new TextBlock();
                folder.Text = exists ? SafeDirectory(path) : "文件不可用，请手动选择";
                folder.FontSize = 11;
                folder.TextTrimming = TextTrimming.CharacterEllipsis;
                folder.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
                content.Children.Add(folder);
                item.Content = content;
                item.ToolTip = path + "\n单击打开；Ctrl+单击在新窗口打开";
                if (!exists) item.Opacity = 0.55;
                AutomationProperties.SetName(item, SafeFileName(path));
                item.ContextMenu = BuildRecentItemMenu(path, exists);
                recentList.Items.Add(item);
            }
            recentEmpty.Visibility = settings.RecentFiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            startRecentList.Children.Clear();
            foreach (string path in settings.RecentFiles)
            {
                if (startRecentList.Children.Count >= 6) break;
                if (SafeExists(path)) startRecentList.Children.Add(BuildRecentStartButton(path));
            }
            startShowAll.Visibility = settings.RecentFiles.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (startRecentList.Children.Count == 0) startRecentList.Children.Add(BuildRecentEmpty());
        }

        private ContextMenu BuildRecentItemMenu(string path, bool exists)
        {
            ContextMenu menu = new ContextMenu();
            MenuItem open = new MenuItem();
            open.Header = "打开";
            open.IsEnabled = exists;
            open.Click += delegate { OpenRecent(path, false); };
            menu.Items.Add(open);
            MenuItem newWindow = new MenuItem();
            newWindow.Header = "在新窗口打开";
            newWindow.IsEnabled = exists;
            newWindow.Click += delegate { OpenRecent(path, true); };
            menu.Items.Add(newWindow);
            MenuItem reveal = new MenuItem();
            reveal.Header = "在资源管理器中显示";
            reveal.IsEnabled = exists;
            reveal.Click += delegate { RevealInExplorer(path); };
            menu.Items.Add(reveal);
            menu.Items.Add(new Separator());
            MenuItem remove = new MenuItem();
            remove.Header = "从列表中移除";
            remove.Click += delegate { RemoveRecent(path); };
            menu.Items.Add(remove);
            return menu;
        }

        private void ActivateRecentItem(DependencyObject origin, bool newWindow)
        {
            ListBoxItem item = FindAncestor<ListBoxItem>(origin);
            if (item == null || !(item.Tag is string)) return;
            OpenRecent((string)item.Tag, newWindow);
        }

        private void OpenRecent(string path, bool newWindow)
        {
            if (!SafeExists(path))
            {
                if (ThemedDialog.Show(Host, "无法从最近记录打开", "文件可能已移动或删除。对于不支持自动访问的位置，请使用“打开”手动选择文件。", path, DialogIcon.Warning, new string[] { "从列表中移除", "取消" }, 1, 1) == 0) RemoveRecent(path);
                return;
            }
            if (newWindow) { ReaderApp.OpenInNewWindow(path, null); return; }
            if (String.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase)) { ShowStartPage(false); return; }
            OpenDocumentTab(path);
        }

        private void RemoveRecent(string path)
        {
            settings.RemoveRecent(path);
            foreach (var open in ReaderApp.MainWindows)
                if (String.Equals(path,open.currentPath,StringComparison.OrdinalIgnoreCase)) open.historyEpoch = -1;
            if (String.Equals(settings.LastFile, path, StringComparison.OrdinalIgnoreCase)) settings.SetLastDocument("");
            settings.SessionTabs = String.Join("\n", Array.FindAll(settings.SessionTabs.Split('\n'),
                row=>row.Length>1 && !String.Equals(AppSettings.Decode(row.Substring(1)),path,StringComparison.OrdinalIgnoreCase)));
            settings.Save();
            ReaderApp.NotifyRecentChanged();
        }

        private static bool SafeExists(string path)
        {
            return LinkPolicy.IsOrdinaryPath(path) && File.Exists(path);
        }

        private static string SafeFileName(string path)
        {
            try { return Path.GetFileName(path); } catch { return path; }
        }

        private static string SafeDirectory(string path)
        {
            try { return Path.GetDirectoryName(path); } catch { return ""; }
        }

        internal static void RevealInExplorer(string path)
        {
            try
            {
                if (File.Exists(path)) Process.Start("explorer.exe", "/select,\"" + path + "\"");
                else if (Directory.Exists(path)) Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch { }
        }

        internal static T FindAncestor<T>(DependencyObject start) where T : DependencyObject
        {
            DependencyObject current = start;
            while (current != null)
            {
                T match = current as T;
                if (match != null) return match;
                current = current is Visual || current is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
            }
            return null;
        }

        // ------------------------------------------------------------------ closing

        private void WindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (allowClose) return;
            if (!ConfirmTabGroup()) { e.Cancel = true; return; }
            allowClose = true;
        }

        internal void PrepareForSessionEnd()
        {
            SaveReadingPosition();
            EmergencySaveDraft();
            allowClose = true;
        }

        private void WindowClosed(object sender, EventArgs e)
        {
            windowClosed = true;
            if (constructed) { if (tabHost == null) CloseTabGroup(); LibraryClosed(); }
            previewQueue.Cancel();
            if (findTimer != null) findTimer.Stop();
            documentGeneration++;
            if (!constructed) { ReleaseRecoveredDraft(false); if (draftSession != null) draftSession.Dispose(); return; }
            CancelPendingSearch();
            ClearFormulaTarget();
            HideReadingHint();
            if (tabHost == null)
            {
            activeTab.CaptureSplitRatio();
            Rect bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
            if (!bounds.IsEmpty && !Double.IsNaN(bounds.Left) && !Double.IsInfinity(bounds.Left) && bounds.Width >= MinWidth && bounds.Height >= MinHeight)
            {
                settings.Width = bounds.Width;
                settings.Height = bounds.Height;
                settings.Left = bounds.Left;
                settings.Top = bounds.Top;
            }
            settings.Maximized = activeTab.immersive ? activeTab.previousState == WindowState.Maximized : WindowState == WindowState.Maximized;
            var recent = activeTab.RememberTab ? activeTab : tabs.FindLast(t => t.RememberTab);
            if (isPrimaryWindow && !sessionRestorePending) settings.SetLastDocument(recent == null ? "" : recent.currentPath);
            settings.Save();
            }
            if (watcher != null) { watcher.EnableRaisingEvents = false; watcher.Dispose(); watcher = null; }
            renderTimer.Stop(); StopDraftTimers(); metricsTimer.Stop(); scrollSpyTimer.Stop(); statusTimer.Stop();
            if (externalCheckTimer != null) externalCheckTimer.Stop();
            if (IsDirty && !discardedOnClose)
            {
                // A restored crash draft is only deleted once this window's own draft is on disk.
                ReleaseRecoveredDraft(WriteDraft());
            }
            else
            {
                draftSession.Delete();
                ReleaseRecoveredDraft(true);
            }
            draftSession.Dispose();
            findBar.Visibility = Visibility.Collapsed;
            ClearPreview();
        }
    }
}
