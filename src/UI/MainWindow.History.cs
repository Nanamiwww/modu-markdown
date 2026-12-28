using System;
using System.IO;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        // Associate each save attempt with the exact bytes the user agreed to replace.
        // A different Save As path must never inherit approval from the previous one.
        private sealed class DocumentDestination
        {
            internal byte[] Bytes;
            internal string Hash;

            internal void Clear() { Bytes = null; Hash = null; }
            internal void Read(string target)
            {
                Bytes = TextFileCodec.ReadStableDocument(target);
                Hash = TextFileCodec.Hash(Bytes);
            }

            internal void Select(string target, string current)
            {
                Clear();
                string full = Path.GetFullPath(target);
                if (!String.Equals(full, current, StringComparison.OrdinalIgnoreCase) && File.Exists(full)) Read(full);
            }

            internal void Verify(string full)
            {
                if (Bytes == null ? File.Exists(full) : !File.Exists(full) || FileRevision.Fingerprint(full, Bytes.Length) != Hash)
                    throw new IOException("保存期间目标文件已更改，未写入。请检查磁盘内容后重新保存。");
            }
        }

        private void BackUpRefresh(byte[] bytes, DecodedText incoming, string hash = null)
        {
            if (!VersionHistory.Enabled || String.IsNullOrEmpty(currentPath)) return;
            if (checkpoint.Hash == (hash ?? TextFileCodec.Hash(bytes)) && source.Text == incoming.Text) return;
            // After an external edit the old bytes are no longer on disk. Reuse
            // their encoding only when the reconstruction is byte-for-byte exact.
            byte[] exact = null;
            if (!IsDirty && !checkpoint.Format.LossyDecode && !checkpoint.Format.MixedLineEndings)
            {
                try
                {
                    var old = TextFileCodec.Encode(source.Text, checkpoint.Format);
                    if (TextFileCodec.Hash(old) == checkpoint.Hash) exact = old;
                }
                catch (UnencodableTextException) { }
            }
            if (exact == null) VersionHistory.CaptureText(currentPath, VersionReason.BeforeRefresh, source.Text);
            else VersionHistory.Capture(currentPath, VersionReason.BeforeRefresh, exact, checkpoint.Format.CodePage);
            VersionHistory.Capture(currentPath, VersionReason.Refreshed, bytes, incoming.Format.CodePage);
        }

        internal Action<VersionHistoryWindow> PresentHistoryForTest;

        private void ShowVersionHistory() { OpenHistory(false); }

        private void ShowSnapshot() { OpenHistory(true); }

        private void OpenHistory(bool snapshot)
        {
            if (AppSettings.PrivateSession)
            {
                ThemedDialog.Inform(Host, "临时会话", "此会话不读取或保存版本历史。请手动保存文件。", DialogIcon.Info);
                return;
            }
            if (savingDocument || windowClosed) return;
            string path = currentPath, text = source.Text;
            int generation = documentGeneration;
            Func<bool> current = () => !windowClosed && generation == documentGeneration && currentPath == path && source.Text == text;
            reviewModalDepth++;
            try
            {
                bool restored = false;
                var dialog = new VersionHistoryWindow(Host, path, text, IsDirty, current,
                    (entry, digest) => restored = RestoreHistory(entry, digest, current));
                if (snapshot) dialog.FocusSnapshot();
                if (PresentHistoryForTest == null) dialog.ShowDialog();
                else PresentHistoryForTest(dialog);
                // The owner was disabled until the modal window returned. Give Ctrl+Z
                // to this editor even when history was invoked from a toolbar/menu.
                if (restored && !windowClosed && generation == documentGeneration) source.Focus();
                if (dialog.TargetLine >= 0 && current()) ReviewJump(dialog.TargetLine);
            }
            catch (Exception ex) { ThemedDialog.Inform(Host, "无法打开版本历史", ex.Message, DialogIcon.Warning); }
            finally { reviewModalDepth--; ResumeExternalCheck(); }
        }

        private bool RestoreHistory(HistoryEntry entry, string digest, Func<bool> current)
        {
            if (!current() || String.IsNullOrEmpty(currentPath) || AppSettings.PrivateSession)
                throw new InvalidOperationException("当前文档已改变，请重新打开版本历史。");
            // Never trust the copy cached by the preview. Validate the selected record
            // again after confirmation, before touching the editor, undo stack or draft.
            DecodedText decoded = VersionHistory.Read(currentPath, entry, digest).Decode();
            if (source.Text == decoded.Text) return false;
            if (decoded.Format.LossyDecode)
                throw new InvalidDataException("此版本含无法解码的内容，请先另存原始副本。");
            if (IsDirty && !VersionHistory.CaptureText(currentPath, VersionReason.BeforeRestore, source.Text))
                throw new IOException("当前有未保存的编辑。请先保存文档，或启用自动备份再恢复。");
            if (!current()) throw new InvalidOperationException("文档已改变，恢复已取消。");
            // One ordinary editor operation retains the existing disk checkpoint (and
            // conflict checks), file format and previous undo history, including an empty edit.
            ChangeRange(0, source.Text.Length, decoded.Text, false);
            source.Select(0, 0);
            source.ScrollToHome();
            if (viewMode == ViewMode.Preview) SetViewMode(ViewMode.Split);
            SetStatus("已恢复正文，未写入原文件。可按 Ctrl+Z 撤销。", true);
            SaveDraftIfDirty();
            return true;
        }
    }
}
