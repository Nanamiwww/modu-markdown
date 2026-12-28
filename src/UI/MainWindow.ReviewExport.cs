using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;
using Microsoft.Win32;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private void ReviewExport(bool filtered)
        {
            var pages = Host.tabs.FindAll(tab => !tab.windowClosed && tab.startPage.Visibility != Visibility.Visible);
            foreach (var page in pages) page.reviewModalDepth++;
            try
            {
                var dialog = ReviewExportOptions(pages, filtered, ReviewPreviewSummary);
                dialog.ShowDialog();
            }
            finally
            {
                foreach (var page in pages)
                {
                    page.reviewModalDepth--;
                    page.ResumeExternalCheck();
                }
            }
        }

        private static CheckBox ReviewOption(string name, bool selected)
        {
            var option = new CheckBox { IsChecked = selected, Margin = new Thickness(2, 4, 0, 4) };
            var label = ReviewWindow.LabelText(name, "Text");
            label.Margin = new Thickness(4, 0, 0, 0);
            option.Content = label;
            AutomationProperties.SetName(option, name);
            return option;
        }

        private ReviewWindow ReviewExportOptions(List<MainWindow> pages, bool filtered, Func<Window, string, bool> previewSummary)
        {
            var dialog = new ReviewWindow(Host, "导出批注汇总  ·  墨读 Markdown", 610, 520);
            var panel = filtered ? reviewPanel : null;
            var kind = panel == null ? ReviewFilter.All : panel.Kind;
            ReviewHue? hue = panel == null ? null : panel.Hue;
            string query = panel == null ? "" : panel.Search.Text.Trim();
            string scope = ReviewEntry.Filters[(int)kind] + " · " +
                (hue.HasValue ? ReviewEntry.Hues[(int)hue.Value] : "全部颜色") +
                (query.Length == 0 ? "" : " · 搜索「" + query + "」");
            var title = ReviewWindow.LabelText("选择本窗口的标签", "Text");
            title.FontSize = 17;
            title.FontWeight = FontWeights.SemiBold;
            dialog.DockHeader(title);
            var filter = ReviewWindow.LabelText("对下方勾选的文档应用　" + scope, "Muted");
            filter.ToolTip = scope;
            filter.Margin = new Thickness(0, 7, 0, 9);
            dialog.DockHeader(filter);

            var options = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var names = ReviewOption("包含文件名，省略目录", !AppSettings.PrivateSession);
            var excerpts = ReviewOption("包含选区摘录和段落摘要", !AppSettings.PrivateSession);
            options.Children.Add(names);
            options.Children.Add(excerpts);
            var privacy = ReviewWindow.LabelText((AppSettings.PrivateSession ? "临时会话的汇总也会保留在磁盘上。" : "") +
                "汇总包含批注和书签名称，正文摘要可能来自尚未保存的内容。请在预览中确认隐私信息，另存为新的 Markdown 文件。", "Muted");
            privacy.Margin = new Thickness(0, 8, 0, 0);
            privacy.TextWrapping = TextWrapping.Wrap;
            options.Children.Add(privacy);
            DockPanel.SetDock(options, Dock.Bottom);
            dialog.Layout.Children.Add(options);
            var choices = new List<CheckBox>();
            var rows = new StackPanel();
            foreach (var page in pages)
            {
                string filename = Path.GetFileName(page.currentPath ?? "未命名文档");
                var choice = ReviewOption((choices.Count + 1) + ".  " + filename +
                    (page == this ? "   ·   当前文档" : "") + (page.IsDirty ? "   ·   未保存" : ""), page == this);
                choice.ToolTip = page.currentPath ?? filename;
                choices.Add(choice);
                rows.Children.Add(choice);
            }
            dialog.Layout.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            var confirm = ReviewWindow.ActionButton("预览汇总", delegate
            {
                try
                {
                    var summary = new ReviewSummary();
                    for (int i = 0; i < pages.Count; i++)
                    {
                        if (choices[i].IsChecked != true) continue;
                        var page = pages[i];
                        page.ReviewSyncMarks();
                        if (page.reviewMarksProblem != null)
                            throw new IOException("无法读取第 " + (i + 1) + " 个标签的标记。\n" + page.reviewMarksProblem);
                        summary.Append(page.currentPath, page.ReviewFilteredEntries(kind, hue, query),
                            names.IsChecked == true, excerpts.IsChecked == true);
                    }
                    if (previewSummary(dialog, summary.Markdown())) dialog.Close();
                }
                catch (Exception ex) { ThemedDialog.Inform(dialog, "无法生成批注汇总", ex.Message, DialogIcon.Warning); }
            }, true);
            confirm.IsDefault = true;
            dialog.Actions.Children.Add(confirm);
            dialog.Actions.Children.Add(ReviewWindow.ActionButton("取消", dialog.Close, false));
            return dialog;
        }

        private IEnumerable<ReviewEntry> ReviewFilteredEntries(ReviewFilter kind, ReviewHue? hue, string query)
        {
            foreach (ReviewMark mark in reviewMarks)
            {
                var entry = new ReviewEntry(mark, ReviewSnippet(mark));
                if (entry.Matches(kind, hue, query)) yield return entry;
            }
        }

        private bool ReviewPreviewSummary(Window owner, string markdown)
        {
            var previewDialog = new ReviewWindow(owner, "批注汇总预览  ·  墨读 Markdown", 760, 600);
            var text = ReviewTextBox("将要保存的 Markdown 全文");
            text.IsReadOnly = true;
            text.AcceptsReturn = true;
            text.TextWrapping = TextWrapping.Wrap;
            text.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            text.Text = markdown;
            previewDialog.Layout.Children.Add(text);
            bool saved = false;
            var write = ReviewWindow.ActionButton("另存为…", delegate
            {
                try
                {
                    var file = new SaveFileDialog { Title = "批注汇总另存为新文件", Filter = "Markdown 文件 (*.md)|*.md",
                        DefaultExt = ".md", FileName = "批注汇总.md", OverwritePrompt = false, ValidateNames = true, CheckPathExists = true };
                    if (LinkPolicy.IsOrdinaryPath(currentPath)) file.InitialDirectory = Path.GetDirectoryName(currentPath);
                    if (file.ShowDialog(previewDialog) != true) return;
                    var target = ReviewSummary.NewTarget(file.FileName, ReviewOpenDocuments());
                    ReviewSummary.Save(target, markdown);
                    saved = true;
                    SetStatus("已导出批注汇总  ·  " + Path.GetFileName(target.Destination), true);
                    previewDialog.Close();
                }
                catch (Exception ex) { ThemedDialog.Inform(previewDialog, "无法保存批注汇总", ex.Message, DialogIcon.Warning); }
            }, true);
            previewDialog.Actions.Children.Add(ReviewWindow.ActionButton("返回选择", previewDialog.Close, false));
            previewDialog.Actions.Children.Add(write);
            previewDialog.ShowDialog();
            return saved;
        }

        private IEnumerable<string> ReviewOpenDocuments()
        {
            foreach (var tab in Host.tabs) yield return tab.currentPath;
            foreach (var page in ReaderApp.MainWindows)
                if (page.Host == page && page != Host)
                    foreach (var tab in page.tabs) yield return tab.currentPath;
        }
    }
}
