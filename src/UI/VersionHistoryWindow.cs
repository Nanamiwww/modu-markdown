using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using CodexMarkdownReader.Core;
using Microsoft.Win32;

namespace CodexMarkdownReader.UI
{
    internal sealed partial class VersionHistoryWindow : ReviewWindow
    {
        private readonly string currentPath, currentText;
        private readonly bool dirty;
        private readonly Func<bool> stillCurrent;
        private readonly Func<HistoryEntry, string, bool> restore;
        private readonly TextBlock title = LabelText("", "Text"), summary = LabelText("", "Muted");
        private readonly TextBox preview = new TextBox();
        private readonly TextBox note = new TextBox { MaxLength = VersionHistory.MaxNoteLength, Height = 32,
            VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 2, 8, 2) };
        private readonly ComboBox target = new ComboBox { Height = 30, MaxDropDownHeight = 300,
            VerticalContentAlignment = VerticalAlignment.Center };
        private readonly CheckBox enabled = new CheckBox { Content = "自动备份", VerticalAlignment = VerticalAlignment.Center };
        private readonly ListBox list = new ListBox();
        private readonly Button manual, compare, recover, clear, copy, choose;
        private List<HistoryEntry> entries;
        private string path, digest, previous, otherDigest;
        private bool lossy;
        private volatile int request;
        private readonly object readGate = new object();
        internal int TargetLine = -1;
        internal Action<ReviewComparison> PresentComparisonForTest;

        internal VersionHistoryWindow(Window owner, string currentPath, string currentText, bool dirty, Func<bool> current,
            Func<HistoryEntry, string, bool> restore)
            : base(owner, "版本历史与备份  ·  墨读 Markdown", 980, 670)
        {
            this.path = this.currentPath = currentPath;
            this.currentText = currentText;
            this.dirty = dirty;
            this.stillCurrent = current;
            this.restore = restore;

            var header = new DockPanel();
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            enabled.SetResourceReference(Control.ForegroundProperty, "Text");
            enabled.Margin = new Thickness(12, 0, 6, 0);
            enabled.ToolTip = "影响共用此数据目录的所有文档。关闭自动备份不会删除历史，也不会停止异常退出草稿。";
            enabled.Click += delegate
            {
                Run(delegate { VersionHistory.SetEnabled(enabled.IsChecked == true); });
                UpdateSwitch();
            };
            tools.Children.Add(enabled);
            manual = ActionButton("创建快照", delegate { Run(Manual); }, false);
            choose = ActionButton("按原路径查找…", delegate { Run(Choose); }, false);
            tools.Children.Add(choose);
            var reload = ActionButton("刷新列表", delegate { Run(Refresh); }, false);
            tools.Children.Add(reload);
            AutomationProperties.SetAutomationId(enabled, "HistoryAutomatic");
            AutomationProperties.SetAutomationId(reload, "HistoryReload");
            DockPanel.SetDock(tools, Dock.Right);
            header.Children.Add(tools);
            title.FontSize = 16;
            title.FontWeight = FontWeights.SemiBold;
            header.Children.Add(title);
            DockHeader(header);

            var snapshotBar = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            var caption = LabelText("快照备注（选填）", "Text");
            caption.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(caption, Dock.Left);
            snapshotBar.Children.Add(caption);
            DockPanel.SetDock(manual, Dock.Right);
            snapshotBar.Children.Add(manual);
            note.SetResourceReference(StyleProperty, "InputBox");
            note.SetResourceReference(BackgroundProperty, "Surface2");
            note.SetResourceReference(ForegroundProperty, "Text");
            note.ToolTip = "记录当前编辑区的正文和可选备注。按 Enter 创建快照。";
            note.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || !manual.IsEnabled) return;
                e.Handled = true;
                Run(Manual);
            };
            AutomationProperties.SetName(note, "快照备注（选填，最多 64 个字符）");
            AutomationProperties.SetAutomationId(note, "HistoryNote");
            AutomationProperties.SetAutomationId(manual, "HistorySnapshot");
            snapshotBar.Children.Add(note);
            DockHeader(snapshotBar);

            var privacy = LabelText("正文和备注未加密，保存在数据目录的 versions 文件夹。每份文档最多保留 30 版、128 MiB。", "Muted");
            privacy.Margin = new Thickness(0, 7, 0, 12);
            privacy.TextWrapping = TextWrapping.Wrap;
            privacy.ToolTip = Path.Combine(AppSettings.DataDirectory, "versions");
            DockHeader(privacy);

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            list.SetResourceReference(BackgroundProperty, "Surface");
            list.SetResourceReference(BorderBrushProperty, "Border");
            list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "SidebarItem");
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(list, "备份时间及来源");
            AutomationProperties.SetAutomationId(list, "HistoryVersions");
            list.SelectionChanged += delegate { if (list.SelectedIndex >= 0) SelectVersion(); };
            body.Children.Add(list);
            var details = new DockPanel { Margin = new Thickness(16, 0, 0, 0) };
            Grid.SetColumn(details, 1);
            var targetBar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var targetLabel = LabelText("对比对象", "Text");
            targetLabel.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(targetLabel, Dock.Left);
            targetBar.Children.Add(targetLabel);
            target.SetResourceReference(StyleProperty, "ChoiceBox");
            target.SelectionChanged += delegate { if (list.SelectedIndex >= 0) SelectVersion(); };
            AutomationProperties.SetName(target, "右侧对比对象，恢复始终使用左栏选中的版本");
            AutomationProperties.SetAutomationId(target, "HistoryCompareTarget");
            targetBar.Children.Add(target);
            DockPanel.SetDock(targetBar, Dock.Top);
            details.Children.Add(targetBar);
            summary.TextWrapping = TextWrapping.Wrap;
            summary.Margin = new Thickness(0, 0, 0, 8);
            DockPanel.SetDock(summary, Dock.Top);
            details.Children.Add(summary);
            preview.IsReadOnly = true;
            preview.IsUndoEnabled = false;
            preview.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            preview.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            preview.Padding = new Thickness(12);
            preview.FontFamily = ReaderTypography.Code;
            preview.SetResourceReference(StyleProperty, "BareTextBox");
            preview.SetResourceReference(BackgroundProperty, "CodeBg");
            preview.SetResourceReference(ForegroundProperty, "Text");
            AutomationProperties.SetName(preview, "历史正文预览");
            details.Children.Add(preview);
            body.Children.Add(details);
            Layout.Children.Add(body);

            clear = ActionButton("清除此文档历史…", delegate { Run(ClearVersions); }, false);
            copy = ActionButton("另存副本…", delegate { Run(Copy); }, false);
            compare = ActionButton("并排对比", delegate { Run(Compare); }, false);
            recover = ActionButton("恢复左栏版本…", delegate { Run(Restore); }, true);
            AutomationProperties.SetAutomationId(recover, "HistoryRestore");
            AutomationProperties.SetAutomationId(compare, "HistoryCompare");
            AutomationProperties.SetAutomationId(copy, "HistoryCopy");
            AutomationProperties.SetAutomationId(clear, "HistoryClear");
            foreach (var button in new[] { clear, copy, compare, recover, ActionButton("关闭", Close, false) })
                Actions.Children.Add(button);
            Closed += delegate { request++; };
            Refresh();
        }

        internal void FocusSnapshot()
        {
            Loaded += delegate
            {
                if (note.IsEnabled) note.Focus();
                else if (!Active) summary.Text = "请先保存文档，再创建快照。";
                else enabled.Focus();
            };
        }

        private bool Active { get { return !String.IsNullOrEmpty(path) && String.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase); } }
        private HistoryEntry Selection { get { return entries[list.SelectedIndex]; } }
        private HistoryEntry ComparisonEntry { get { return target.SelectedIndex > 0 ? entries[target.SelectedIndex - 1] : null; } }

        private static string VersionTitle(HistoryEntry entry, int index)
        {
            return "#" + (index + 1).ToString(CultureInfo.InvariantCulture) + "   " + entry.TimeLabel +
                "  ·  " + (String.IsNullOrEmpty(entry.Note) ? entry.Label : entry.Note);
        }

        private void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) { ThemedDialog.Inform(this, "版本历史", ex.Message, DialogIcon.Warning); }
        }

        private void UpdateSwitch()
        {
            try
            {
                enabled.IsChecked = VersionHistory.Enabled;
                enabled.IsEnabled = true;
                note.IsEnabled = manual.IsEnabled = enabled.IsChecked == true && Active;
                manual.ToolTip = !Active ? "请先保存并打开当前文档。" :
                    enabled.IsChecked == true ? "备份当前编辑区，包括尚未保存的修改。" : "请先启用自动备份。";
                ToolTipService.SetShowOnDisabled(manual, true);
            }
            catch (Exception ex)
            {
                note.IsEnabled = enabled.IsEnabled = manual.IsEnabled = false;
                ThemedDialog.Inform(this, "无法确认备份设置", ex.Message, DialogIcon.Warning);
            }
        }

        private void Refresh()
        {
            UpdateSwitch();
            request++;
            list.Items.Clear();
            target.Items.Clear();
            target.Items.Add(dirty ? "当前编辑区（未保存）" : "当前编辑区");
            target.SelectedIndex = 0;
            target.IsEnabled = false;
            previous = digest = otherDigest = null;
            preview.Clear();
            choose.Content = path == currentPath ? "按原路径查找…" : "返回当前文档";
            title.Text = String.IsNullOrEmpty(path) ? "未命名文档" : Path.GetFileName(path);
            title.ToolTip = path;
            clear.IsEnabled = copy.IsEnabled = compare.IsEnabled = recover.IsEnabled = false;
            summary.Text = "正在读取版本列表…";
            try { entries = VersionHistory.List(path); }
            catch (Exception ex)
            {
                // Keep the privacy switch reachable even with a damaged versions folder.
                entries = new List<HistoryEntry>();
                summary.Text = "当前无法读取版本列表。\n" + ex.Message;
                return;
            }
            foreach (var entry in entries)
            {
                var panel = new StackPanel();
                int index = list.Items.Count;
                var time = LabelText("#" + (index + 1) + "   " + entry.TimeLabel, "Text");
                var info = LabelText(entry.Label + (entry.Error == null ? "  ·  " + entry.Length.ToString("N0") + " 字节" : ""), "Muted");
                info.FontSize = 12;
                info.Margin = new Thickness(0, 4, 0, 0);
                panel.Children.Add(time);
                if (!String.IsNullOrEmpty(entry.Note))
                {
                    var label = LabelText(entry.Note, "Link");
                    label.Margin = new Thickness(0, 4, 0, 0);
                    label.FontWeight = FontWeights.SemiBold;
                    panel.Children.Add(label);
                }
                panel.Children.Add(info);
                string description = VersionTitle(entry, index);
                var item = new ListBoxItem { Content = panel, ToolTip = description };
                AutomationProperties.SetName(item, description + " " + info.Text);
                list.Items.Add(item);
                target.Items.Add(new ComboBoxItem { Content = description, ToolTip = description, IsEnabled = entry.Error == null });
            }
            target.IsEnabled = Active && entries.Count > 1;
            clear.IsEnabled = entries.Count > 0;
            if (entries.Count > 0) list.SelectedIndex = 0;
            else summary.Text = path == null ? "首次保存后才有版本历史。原文件已删除时，可按原路径查找历史，再另存副本。" :
                "此路径暂无版本。启用自动备份后，保存或刷新文档会生成版本，也可点击“创建快照”。";
        }

        private void SelectVersion()
        {
            int ticket = ++request;
            string document = path;
            HistoryEntry entry = Selection;
            HistoryEntry other = ComparisonEntry;
            previous = digest = otherDigest = null;
            copy.IsEnabled = compare.IsEnabled = recover.IsEnabled = false;
            preview.Clear();
            if (entry.Error != null) { summary.Text = "此版本不可用，已保留原记录。\n" + entry.Error; return; }
            summary.Text = "正在校验版本…";
            Action read = delegate
            {
                HistoryContent content = null;
                DecodedText decoded = null;
                string error = null, otherError = null, comparison = currentText, check = null;
                try
                {
                    content = VersionHistory.Read(document, entry);
                    decoded = content.Decode();
                    if (other != null && other != entry && ticket == request)
                    {
                        try
                        {
                            HistoryContent right = VersionHistory.Read(document, other);
                            var value = right.Decode();
                            if (value.Format.LossyDecode) otherError = "对比对象含异常字节，请另存副本。";
                            else { comparison = value.Text; check = right.Digest; }
                        }
                        catch (Exception ex) { otherError = "对比对象不可用。" + ex.Message; }
                    }
                    else if (other == entry) comparison = decoded.Text;
                }
                catch (Exception ex) { error = ex.Message; }
                Action publish = delegate
                {
                    if (ticket != request) return;
                    if (error != null) { summary.Text = error; return; }
                    otherDigest = check;
                    ShowPreview(content, decoded, comparison, otherError);
                };
                if (Dispatcher.CheckAccess()) publish();
                else if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(publish);
            };
            if (entry.Length > 256 * 1024 || (other != null && other.Length > 256 * 1024))
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    // Bound large reads even if the user scrolls quickly through 30 versions.
                    lock (readGate) { if (ticket == request) read(); }
                });
            else read();
        }

        internal static bool CanCompare(string text)
        {
            if (text.Length > 1000000) return false;
            int lines = 0, column = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\n' || c == '\r')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    column = 0;
                    if (++lines > 50000) return false;
                }
                else if (++column > 16384) return false;
            }
            return true;
        }

        private void ShowPreview(HistoryContent content, DecodedText decoded, string comparison, string otherError)
        {
            digest = content.Digest;
            previous = decoded.Text;
            lossy = decoded.Format.LossyDecode;
            copy.IsEnabled = true;
            bool pair = ComparisonEntry != null, same = ComparisonEntry == Selection;
            compare.IsEnabled = Active && !lossy && !same && otherError == null && CanCompare(previous) && CanCompare(comparison);
            recover.IsEnabled = Active && !lossy && previous != currentText;
            string caption = content.Entry.CodePage < 0 ? "编辑区快照 · UTF-8" : decoded.Format.EncodingLabel + " · " +
                (decoded.Format.MixedLineEndings ? "混合换行" : decoded.Format.LineEndingLabel);
            int from = 0, first = -1;
            if (!Active) caption += "  ·  仅可另存副本";
            else if (otherError != null) caption += "  ·  " + otherError;
            else if (same) caption += "  ·  请选择另一个对比对象";
            else if (previous == comparison) caption += pair ? "  ·  与对比版本正文相同" : "  ·  与当前正文相同";
            else
            {
                first = 0;
                while (first < previous.Length && first < comparison.Length && previous[first] == comparison[first]) first++;
                from = Math.Max(0, first - 800);
                if (from > 0 && from < previous.Length && Char.IsLowSurrogate(previous[from])) from--;
                caption += "  ·  首处差异在第 " + (first + 1).ToString(CultureInfo.InvariantCulture) + " 个字符";
                if (!compare.IsEnabled && !lossy) caption += "。长文仅预览差异附近的内容";
            }
            if (lossy) caption += "。含异常字节，请另存原始副本";
            else if (decoded.Format.DecodedWithFallback) caption += "。编码为推测值，请核对";
            if (first >= 0 && (!compare.IsEnabled || pair))
            {
                summary.Text = caption;
                preview.TextWrapping = TextWrapping.Wrap;
                preview.Text = "【历史正文】\r\n" + Excerpt(previous, first) + "\r\n\r\n" +
                    (pair ? "【对比版本】" : "【当前正文】") + "\r\n" + Excerpt(comparison, first);
                preview.ScrollToHome();
                return;
            }
            preview.TextWrapping = TextWrapping.NoWrap;
            int length = Math.Min(24000, previous.Length - from);
            if (length > 0 && from + length < previous.Length && Char.IsHighSurrogate(previous[from + length - 1])) length--;
            if (length < previous.Length) caption += "（节选）";
            summary.Text = caption;
            preview.Text = previous.Length == 0 ? "（空文档）" : previous.Substring(from, length);
            preview.ScrollToHome();
        }

        private static string Excerpt(string text, int first)
        {
            int start = Math.Max(0, first - 48), end = Math.Min(text.Length, first + 220);
            if (start > 0 && start < text.Length && Char.IsLowSurrogate(text[start])) start--;
            if (end < text.Length && Char.IsLowSurrogate(text[end])) end++;
            return (start > 0 ? "…" : "") + text.Substring(start, end - start) + (end < text.Length ? "…" : "");
        }

        private void Choose()
        {
            if (path != currentPath) path = currentPath;
            else
            {
                var picker = new OpenFileDialog { CheckFileExists = false, CheckPathExists = false,
                    Title = "按原路径查找历史（文件可已删除）", Filter = "所有文件|*.*" };
                if (picker.ShowDialog(this) != true) return;
                path = Path.GetFullPath(picker.FileName);
            }
            Refresh();
        }

        private void Manual()
        {
            if (!Active || !stillCurrent()) throw new IOException("当前文档已改变，请重新打开版本历史。");
            if (!VersionHistory.CaptureSnapshot(path, currentText, note.Text))
                throw new IOException("自动备份已关闭，请启用后再试。");
            note.Clear();
            Refresh();
        }

        private void ClearVersions()
        {
            if (ThemedDialog.Show(this, "清除此文档的版本历史？", "将永久删除列表中的 " + entries.Count +
                " 条记录，包括损坏的备份。原文、草稿和批注会保留。", path, DialogIcon.Warning,
                new[] { "删除这些版本", "取消" }, 1, 1) != 0) return;
            try { VersionHistory.Clear(path, entries); }
            finally { Refresh(); }
        }

        private void Copy()
        {
            var picker = new SaveFileDialog { Title = "另存为新文件，已有文件不会被覆盖", DefaultExt = ".md", AddExtension = true,
                Filter = "Markdown|*.md|文本|*.txt|所有文件|*.*", FileName = "历史副本.md", OverwritePrompt = false };
            if (picker.ShowDialog(this) == true)
            {
                VersionHistory.CopyToNewFile(path, Selection, digest, picker.FileName);
                summary.Text = "已另存副本，当前文档保持不变。";
            }
        }

        private void Compare()
        {
            if (!Active || !stillCurrent()) throw new IOException("当前文档已改变，请重新打开版本历史。");
            var other = ComparisonEntry;
            if (!compare.IsEnabled || digest == null) return;
            string left = VersionHistory.Read(path, Selection, digest).Decode().Text;
            string right = other == null ? currentText : VersionHistory.Read(path, other, otherDigest).Decode().Text;
            var dialog = new ReviewComparison(this, new ReviewDiff(left, right), VersionTitle(Selection, list.SelectedIndex),
                other == null ? (dirty ? "当前文档（未保存）" : "当前文档") : VersionTitle(other, target.SelectedIndex - 1),
                -1, other == null);
            if (PresentComparisonForTest == null) dialog.ShowDialog();
            else PresentComparisonForTest(dialog);
            if (other == null && dialog.TargetLine >= 0) { TargetLine = dialog.TargetLine; Close(); }
        }

        private void Restore()
        {
            if (!Active || lossy || digest == null || !recover.IsEnabled || !stillCurrent())
                throw new IOException("当前版本不可恢复，请重新打开版本历史。");
            if (dirty && !VersionHistory.Enabled)
                throw new IOException("当前有未保存的编辑。请先保存文档，或启用自动备份再恢复。");
            HistoryEntry chosen = Selection;
            string expected = digest;
            if (ThemedDialog.Show(this, "恢复此版本的正文？", "将恢复左栏版本 " + VersionTitle(chosen, list.SelectedIndex) +
                (dirty ? "\n将先备份当前未保存的正文。" : "") +
                "\n仅替换编辑区正文，保留当前编码和换行设置。原文件不会被写入，可按 Ctrl+Z 撤销。",
                DialogIcon.Question, new[] { "恢复正文", "取消" }, 1, 1) != 0) return;
            if (chosen != Selection || expected != digest) throw new IOException("选中的版本已改变，请重新确认。");
            if (restore(chosen, expected)) Close();
        }
    }
}
