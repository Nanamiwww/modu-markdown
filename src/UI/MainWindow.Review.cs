using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using Microsoft.Win32;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private bool reviewFrozen, reviewTail, reviewReset;
        private bool reviewHighlight = true;
        private string reviewPath, reviewVersion, reviewLeftCaption, reviewPendingHash, reviewDismissedHash, reviewBarText;
        private ReviewDiff reviewDiff;
        private int reviewChange = -1;
        private int reviewModalDepth;

        private void ReviewInit()
        {
            InstallReviewOverlays();
            root.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Handled || startPage.Visibility == Visibility.Visible) return;
                Key key = RealKey(e);
                ModifierKeys mod = Keyboard.Modifiers;
                if (key == Key.F2 && mod == ModifierKeys.Control) ReviewMakeMark(true);
                else if (key == Key.M && mod == (ModifierKeys.Control | ModifierKeys.Alt)) ReviewMakeMark(false);
                else if (key == Key.M && mod == (ModifierKeys.Control | ModifierKeys.Shift)) ReviewManageMarks();
                else if (key == Key.F2 && (mod == ModifierKeys.None || mod == ModifierKeys.Shift))
                    ReviewNextMark(mod == ModifierKeys.Shift ? -1 : 1);
                else if (key == Key.F7 && mod == (ModifierKeys.Control | ModifierKeys.Shift)) ReviewCompare();
                else if (key == Key.F7 && (mod == ModifierKeys.None || mod == ModifierKeys.Shift))
                    ReviewStep(mod == ModifierKeys.Shift ? -1 : 1);
                else return;
                e.Handled = true;
            };
        }

        private MenuItem ReviewMenu()
        {
            MenuItem menu = Item("审阅", null, null);
            menu.IsEnabled = startPage.Visibility != Visibility.Visible;
            bool file = !String.IsNullOrEmpty(currentPath);
            MenuItem freeze = CheckItem("冻结自动刷新", null, reviewFrozen, ReviewToggleFreeze);
            freeze.IsEnabled = file;
            menu.Items.Add(freeze);
            MenuItem tail = CheckItem("刷新时跟随文末", null, reviewTail, ReviewToggleTail);
            tail.IsEnabled = file;
            menu.Items.Add(tail);
            menu.Items.Add(new Separator());
            bool changes = ReviewCurrent && reviewDiff.Changes.Count != 0;
            string summary = ReviewCurrent ? reviewDiff.Summary : "暂无变更记录";
            MenuItem count = Item(summary, null, null);
            count.IsEnabled = false;
            menu.Items.Add(count);
            MenuItem next = Item("下一处变更", "F7", delegate { ReviewStep(1); });
            MenuItem previous = Item("上一处变更", "Shift+F7", delegate { ReviewStep(-1); });
            next.IsEnabled = previous.IsEnabled = changes;
            menu.Items.Add(next); menu.Items.Add(previous);
            menu.Items.Add(CheckItem("高亮增删改", null, reviewHighlight, delegate
            {
                reviewHighlight = !reviewHighlight; InvalidateReview();
            }));
            MenuItem compare = Item(ReviewCurrent ? "并排对比两版…" : "与磁盘版本对比…", "Ctrl+Shift+F7", ReviewCompare);
            compare.IsEnabled = ReviewCurrent || file;
            menu.Items.Add(compare);
            if (ReviewCurrent && file) menu.Items.Add(Item("与磁盘版本对比…", null, ReviewCompareDisk));
            menu.Items.Add(Item("选择另一份文件对比…", null, ReviewChooseFile));
            MenuItem clear = Item("清除本次变更记录", null, ReviewClearDiff);
            clear.IsEnabled = ReviewCurrent;
            menu.Items.Add(clear);
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("添加书签", "Ctrl+F2", delegate { ReviewMakeMark(true); }));
            menu.Items.Add(Item("添加批注或高亮…", "Ctrl+Alt+M", delegate { ReviewMakeMark(false); }));
            menu.Items.Add(Item("添加段落批注…", null, delegate { ReviewMakeMark(false, true); }));
            menu.Items.Add(ReviewQuickMenu(false));
            menu.Items.Add(ReviewQuickMenu(true));
            menu.Items.Add(CheckItem("书签与批注面板", "Ctrl+Shift+M", reviewPanel != null, ReviewManageMarks));
            menu.Items.Add(Item("导出批注汇总…", null, delegate { ReviewExport(false); }));
            menu.Items.Add(Item("下一条标记", "F2", delegate { ReviewNextMark(1); }));
            menu.Items.Add(Item("上一条标记", "Shift+F2", delegate { ReviewNextMark(-1); }));
            if (ReviewNeedsSave) menu.Items.Add(Item("保存暂存的书签和批注…", null, delegate { ReviewRetrySave(); }));
            return menu;
        }

        private void ReviewDocumentReset()
        {
            reviewReset = true;
            lastVisiblePosition = deferredPosition = null;
            deferredEnd = false;
            reviewPendingHash = reviewDismissedHash = reviewBarText = null;
            ReviewClearDiff();
            paragraphIndex = null;
            paragraphLines.Clear();
            paragraphElements.Clear();
        }

        private void ReviewRendered(bool sameBlocks=false)
        {
            if (sameBlocks && !reviewReset) paragraphIndex=null;
            else RebuildParagraphMap();
            ResetReviewOwner();
            if (reviewDiff != null && !ReviewCurrent) ReviewClearDiff();
            ReviewResolveMarks();
        }

        private void ResetReviewOwner()
        {
            if (reviewReset)
            {
                bool changed = String.IsNullOrEmpty(currentPath) || !String.Equals(reviewPath, currentPath, StringComparison.OrdinalIgnoreCase);
                if (changed)
                {
                    reviewFrozen = reviewTail = false;
                    ReviewClosePanel(false);
                }
                if (changed || !AppSettings.PrivateSession) ReviewReadMarks();
                reviewPath = currentPath;
                reviewReset = false;
            }
        }

        private void ReviewSaved(bool pathChanged)
        {
            ReviewClearDiff();
            reviewPendingHash = reviewDismissedHash = reviewBarText = null;
            if (pathChanged || reviewUnstored)
            {
                if ((String.IsNullOrEmpty(reviewPath) || reviewUnstored) && reviewMarks.Count > 0 && !AppSettings.PrivateSession)
                {
                    try
                    {
                        reviewMarks = ReviewMarks.Save(currentPath, null, reviewMarks.ToArray());
                        reviewUnstored = false;
                    }
                    catch (Exception ex)
                    {
                        reviewUnstored = true;
                        ThemedDialog.Inform(Host, "文档已保存，标记仍在内存中", ex.Message + "\n下次保存文档时将重试。也可在「审阅」菜单中单独保存标记。", DialogIcon.Warning);
                    }
                }
                else if (!AppSettings.PrivateSession) ReviewReadMarks();
                reviewPath = currentPath;
                if (pathChanged) reviewFrozen = reviewTail = false;
                ReviewResolveMarks();
            }
        }

        private void ReviewToggleFreeze()
        {
            reviewFrozen = !reviewFrozen;
            if (reviewFrozen) SetStatus("自动刷新已冻结。按 F5 可手动载入磁盘版本。", true);
            else
            {
                reviewDismissedHash = null;
                SetStatus("已恢复自动刷新", true);
                CheckDiskState();
            }
        }

        private void ReviewToggleTail()
        {
            reviewTail = !reviewTail;
            if (reviewTail) ReviewGoToEnd();
            SetStatus(reviewTail ? "刷新后将跟随文末" : "刷新后将保留当前段落", true);
        }

        private void ReviewGoToEnd()
        {
            int generation = documentGeneration;
            int request = ++locationRequest;
            deferredPosition = null;
            deferredEnd = true;
            locationPending = true;
            WhenFlowReady(delegate
            {
                if (generation != documentGeneration || request != locationRequest) return;
                if (windowFrame.Visibility != Visibility.Visible) return;
                try
                {
                    contentGrid.UpdateLayout();
                    EnsureScrollViewers();
                    ignoreSourceScrollUntil = ignorePreviewScrollUntil = DateTime.UtcNow.AddMilliseconds(250);
                    if (viewMode != ViewMode.Source && previewScroll != null) previewScroll.ScrollToBottom();
                    if (viewMode != ViewMode.Preview && sourceScroll != null) sourceScroll.ScrollToBottom();
                    readingPositionMoved = true;
                }
                finally { locationPending = false; deferredEnd = false; }
            });
        }

        private sealed class ReviewLocation
        {
            internal string Text;
            internal int StartLine, Column, Length;
            internal bool Moved;
            internal ReadingPosition Position;
        }

        private ReviewLocation CaptureReviewLocation()
        {
            int start = source.SelectionStart;
            int line = LogicalLineOf(start);
            return new ReviewLocation { Text = source.Text, StartLine = line, Column = start - LogicalLineStart(line),
                Length = source.SelectionLength, Moved = readingPositionMoved, Position = CaptureReadingPosition() };
        }

        private void ReloadForReview(int codePage)
        {
            ReviewLocation location = CaptureReviewLocation();
            if (LoadDocument(currentPath, codePage, null, null, false, false, true)) ReviewAfterRefresh(location);
        }

        private void ReviewAfterRefresh(ReviewLocation old)
        {
            ReviewInstallDiff(old.Text, "刷新前");
            int mapped = reviewDiff.MapLine(old.StartLine);
            int start = Math.Max(0, LogicalLineStart(mapped));
            int length = mapped < reviewDiff.Right.Length ? reviewDiff.Right[mapped].Length : 0;
            int next = Math.Min(source.Text.Length, start + Math.Min(length, old.Column));
            int selection = 0;
            if (old.Length > 0 && old.StartLine < reviewDiff.Left.Length && mapped < reviewDiff.Right.Length &&
                old.Column + old.Length <= length && reviewDiff.Right[mapped] == reviewDiff.Left[old.StartLine])
                selection = old.Length;
            source.Select(next, selection);
            if (reviewTail) { ReviewGoToEnd(); return; }
            // A replaced paragraph no longer matches its text fingerprint. The immediate
            // old-to-new edit map can still supply its successor for this refresh.
            if (old.Position != null && old.Position.Paragraph != null && lastMarkdownText == source.Text)
            {
                int oldLine = old.Position.Paragraph.Line;
                int newLine = reviewDiff.MapLine(oldLine);
                if ((oldLine < reviewDiff.Left.Length && newLine < reviewDiff.Right.Length &&
                     reviewDiff.Left[oldLine] == reviewDiff.Right[newLine]) || ParagraphIndex.Find(old.Position.Paragraph) < 0)
                    old.Position.Paragraph = ParagraphIndex.Capture(newLine);
            }
            RestoreReadingPositionWhenReady(old.Position, old.Moved);
        }

        private void ReviewDiskUnchanged()
        {
            if (reviewPendingHash == null) return;
            if (infoText.Text == reviewBarText) HideInfoBar();
            reviewPendingHash = reviewDismissedHash = reviewBarText = null;
        }

        private void ReviewExternalChange(string hash)
        {
            reviewPendingHash = hash;
            if (hash == reviewDismissedHash) return;
            if (IsDirty || ReviewNeedsSave)
            {
                reviewBarText = "磁盘和当前文档都有更改。可先对比，再决定保留哪一版。";
                ShowInfoBar(DialogIcon.Warning, reviewBarText,
                    new InfoAction("并排对比", ReviewCompareDisk),
                    new InfoAction("另存为…", delegate { SaveDocument(true); }),
                    new InfoAction("载入磁盘版本", ReloadFromDisk),
                    new InfoAction("保留我的版本", delegate
                    {
                        // Dismissing an alert never authorizes a future overwrite.
                        reviewDismissedHash = hash;
                        HideInfoBar();
                        SetStatus("已保留当前内容。覆盖磁盘版本前仍需确认。", true);
                    }));
            }
            else
            {
                reviewBarText = "自动刷新已冻结，磁盘上有新版本。";
                ShowInfoBar(DialogIcon.Info, reviewBarText,
                    new InfoAction("并排对比", ReviewCompareDisk),
                    new InfoAction("载入一次", ReloadFromDisk),
                    new InfoAction("恢复刷新", ReviewToggleFreeze));
            }
        }

        private bool ReviewCurrent { get { return reviewDiff != null && reviewVersion == source.Text; } }

        private void ReviewInstallDiff(string before, string leftCaption)
        {
            reviewVersion = source.Text;
            reviewLeftCaption = leftCaption;
            reviewDiff = new ReviewDiff(before, reviewVersion);
            reviewChange = -1;
            InvalidateReview();
        }

        private void ReviewClearDiff()
        {
            reviewVersion = reviewLeftCaption = null;
            reviewDiff = null;
            reviewChange = -1;
            InvalidateReview();
        }

        private void ReviewChooseFile()
        {
            reviewModalDepth++;
            try
            {
                OpenFileDialog choose = new OpenFileDialog { Title = "选择对比文件", CheckPathExists = true,
                    CheckFileExists = true, ValidateNames = true, Filter = "Markdown 或文本|*.md;*.markdown;*.mdown;*.mkd;*.mkdn;*.txt|所有文件|*.*" };
                if (choose.ShowDialog(Host) != true) return;
                if (!ReviewLoadComparison(choose.FileName)) return;
                ReviewCompare();
            }
            catch (Exception ex) { ThemedDialog.Inform(Host, "无法对比文件", ex.Message, DialogIcon.Warning); }
            finally { reviewModalDepth--; ResumeExternalCheck(); }
        }

        private bool ReviewLoadComparison(string path)
        {
            // Only the explicit Open dialog supplies this path. Use the same shared,
            // length-limited reader as Open, including for explicitly selected shares.
            path = Path.GetFullPath(path);
            DecodedText comparison = TextFileCodec.Decode(TextFileCodec.ReadAllBytesShared(path), 0);
            var fmt = comparison.Format;
            if ((fmt.LossyDecode || fmt.DecodedWithFallback) && ThemedDialog.Show(Host, "确认对比文件的编码",
                Path.GetFileName(path) + " · " + fmt.EncodingLabel +
                (fmt.LossyDecode ? "\n部分字符无法正确解码，对比可能不准确。" : "\n文件采用推测的本地编码，对比前请确认编码。"),
                DialogIcon.Warning, new[] { "继续对比", "取消" }, 1, 1) != 0) return false;
            ReviewInstallDiff(comparison.Text, Path.GetFileName(path) + " · " + fmt.EncodingLabel +
                (fmt.LossyDecode ? "（解码有损）" : fmt.DecodedWithFallback ? "（推测编码）" : ""));
            return true;
        }

        private void ReviewCompareDisk()
        {
            if (String.IsNullOrEmpty(currentPath)) { SetStatus("请先保存文档，或选择另一份文件对比。", true); return; }
            try
            {
                DecodedText disk = DecodeAgain(TextFileCodec.ReadAllBytesShared(currentPath));
                ReviewInstallDiff(disk.Text, "磁盘版本 · " + disk.Format.EncodingLabel + (disk.Format.LossyDecode ? "（解码有损）" : ""));
                ReviewCompare();
            }
            catch (Exception ex) { ThemedDialog.Inform(Host, "无法读取磁盘版本", ex.Message, DialogIcon.Warning); }
        }

        private void ReviewCompare()
        {
            if (!ReviewCurrent) { ReviewCompareDisk(); return; }
            ReviewComparison dialog = new ReviewComparison(Host, reviewDiff, reviewLeftCaption,
                "当前文档 · " + format.EncodingLabel + (IsDirty ? "（未保存）" : ""), reviewChange);
            reviewModalDepth++;
            try { dialog.ShowDialog(); }
            finally { reviewModalDepth--; ResumeExternalCheck(); }
            if (dialog.TargetLine >= 0)
            {
                reviewChange = dialog.TargetChange;
                ReviewJump(dialog.TargetLine);
                InvalidateReview();
            }
        }

        private void ReviewStep(int direction)
        {
            if (!ReviewCurrent || reviewDiff.Changes.Count == 0) { SetStatus("暂无变更，可从「审阅」选择对比文件。", true); return; }
            int count = reviewDiff.Changes.Count;
            reviewChange = reviewChange < 0 ? (direction > 0 ? 0 : count - 1) : (reviewChange + count + direction) % count;
            ReviewChange h = reviewDiff.Changes[reviewChange];
            ReviewJump(h.Right);
            SetStatus((reviewChange + 1) + " / " + count + "  ·  " + h.Label +
                (h.RightCount == 0 && h.Right >= reviewDiff.Right.Length ? "  ·  文末" : "  ·  第 " + (h.Right + 1) + " 行") + "  ·  Ctrl+Shift+F7 对比", true);
            InvalidateReview();
        }

        private void ReviewJump(int line)
        {
            if (lastMarkdownText != source.Text) RenderNow(true);
            line = Math.Max(0, Math.Min(LogicalLineOf(source.Text.Length), line));
            PushHistory();
            suppressScrollSync = true;
            try
            {
                if (viewMode != ViewMode.Preview) ScrollSourceToLine(line, viewMode == ViewMode.Source);
                var element = ParagraphForLine(line);
                if (viewMode != ViewMode.Source && element != null) ScrollPreviewToElement(element);
                readingPositionMoved = true;
            }
            finally { Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate { suppressScrollSync = false; })); }
        }
    }
}
