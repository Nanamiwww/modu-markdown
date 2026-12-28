using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Controls.Primitives;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private List<ReviewMark> reviewMarks = new List<ReviewMark>();
        private string reviewSelectedMark;
        private string reviewMarksProblem;
        private bool reviewUnstored, reviewMarksDamaged;
        private bool ReviewNeedsSave
        {
            get { return !AppSettings.PrivateSession && reviewMarks.Count != 0 && (reviewUnstored || String.IsNullOrEmpty(currentPath)); }
        }

        private bool ReviewConfirmPending(bool closingGroup)
        {
            if (!ReviewNeedsSave) return true;
            int decision = ThemedDialog.Show(Host, "书签或批注尚未保存",
                (String.IsNullOrEmpty(currentPath) ? "未命名文档" : Path.GetFileName(currentPath)) +
                " 有 " + reviewMarks.Count + " 条标记暂存在内存中。\n复制后保留此文档，放弃标记后将无法恢复。",
                DialogIcon.Warning, new[] { String.IsNullOrEmpty(currentPath) ? "保存文档" : "重试保存", "复制标记", "放弃标记",
                    closingGroup ? "取消退出" : "取消" }, 3, 3);
            if (decision == 0) return ReviewRetrySave();
            if (decision == 1)
            {
                var copy = new StringBuilder();
                foreach (ReviewMark mark in reviewMarks)
                    copy.AppendLine(ReviewMarkKind(mark) + " · " + (mark.Line < 0 ? "待定位" : "第 " + (mark.Line + 1) + " 行"))
                        .AppendLine(ReviewSnippet(mark)).AppendLine(mark.Note).AppendLine();
                try { Clipboard.SetText(copy.ToString()); SetStatus("已复制标记，当前文档仍保留。", true); }
                catch (Exception ex) { ThemedDialog.Inform(Host, "无法复制标记", ex.Message, DialogIcon.Warning); }
            }
            // Keep the in-memory copy until replacement or closing actually succeeds.
            return decision == 2;
        }

        private bool ReviewRetrySave()
        {
            if (!ReviewNeedsSave) return true;
            if (String.IsNullOrEmpty(currentPath)) return SaveDocument(false) && !ReviewNeedsSave;
            try
            {
                reviewMarks = ReviewMarks.Save(currentPath, null, reviewMarks.ToArray());
                reviewUnstored = false;
                reviewMarksProblem = null;
                ReviewResolveMarks();
                SetStatus("已保存书签和批注。", true);
                return true;
            }
            catch (Exception ex)
            {
                if (ex is InvalidDataException && ReviewRepairMarks(Host, ex.Message))
                {
                    try
                    {
                        reviewMarks = ReviewMarks.Save(currentPath, null, reviewMarks.ToArray());
                        reviewUnstored = false;
                        ReviewResolveMarks();
                        return true;
                    }
                    catch (Exception retry) { ThemedDialog.Inform(Host, "标记仍在内存中", retry.Message, DialogIcon.Warning); return false; }
                }
                ThemedDialog.Inform(Host, "标记仍在内存中", ex.Message + "\n可在「审阅」菜单中重试保存。", DialogIcon.Warning);
                return false;
            }
        }
        private bool ReviewTemporary { get { return AppSettings.PrivateSession || String.IsNullOrEmpty(currentPath) || reviewUnstored; } }

        private void ReviewReadMarks()
        {
            reviewSelectedMark = null;
            reviewMarksProblem = null;
            reviewMarksDamaged = false;
            reviewUnstored = false;
            try { reviewMarks = ReviewMarks.Load(currentPath); }
            catch (Exception ex)
            {
                reviewMarks = new List<ReviewMark>();
                reviewMarksProblem = ex.Message;
                reviewMarksDamaged = ex is InvalidDataException;
            }
        }

        private bool ReviewRepairMarks(Window owner, string detail)
        {
            if (ThemedDialog.Show(owner, "备份并重建标记文件？", detail +
                "\n将先完整备份原文件，再重建标记库。原文件中的标记不会自动恢复。",
                DialogIcon.Warning, new[] { "备份并重建", "取消" }, 1, 1) != 0) return false;
            try
            {
                string backup = ReviewMarks.BackupAndRebuild(currentPath);
                if (backup != null) ThemedDialog.Inform(owner, "已重建标记文件", "原文件备份位于 " + backup, DialogIcon.Info);
                return true;
            }
            catch (Exception ex) { ThemedDialog.Inform(owner, "无法重建标记文件", ex.Message, DialogIcon.Warning); return false; }
        }

        private bool ReviewEnsureReadable()
        {
            if (reviewMarksProblem == null) return true;
            if (!reviewMarksDamaged) { ThemedDialog.Inform(Host, "无法读取标记", reviewMarksProblem, DialogIcon.Warning); return false; }
            if (!ReviewRepairMarks(Host, reviewMarksProblem)) return false;
            ReviewSyncMarks();
            return reviewMarksProblem == null;
        }

        private void ReviewResolveMarks()
        {
            foreach (ReviewMark mark in reviewMarks) mark.Line = ParagraphIndex.Find(mark.Anchor);
            reviewMarks.Sort(delegate(ReviewMark a, ReviewMark b)
            {
                int result = (a.Line < 0 ? int.MaxValue : a.Line).CompareTo(b.Line < 0 ? int.MaxValue : b.Line);
                return result == 0 ? String.CompareOrdinal(a.Id, b.Id) : result;
            });
            if (reviewPanel != null) reviewPanel.Refresh();
            InvalidateReview();
        }

        private void ReviewSyncMarks()
        {
            if (lastMarkdownText != source.Text) RenderNow(true);
            if (!ReviewTemporary)
            {
                string selected = reviewSelectedMark;
                ReviewReadMarks();
                reviewSelectedMark = selected;
            }
            ReviewResolveMarks();
        }

        private bool ReviewChangeMark(Window owner, ReviewMark old, ReviewMark value)
        {
            try
            {
                if (ReviewTemporary)
                {
                    if (old != null) reviewMarks.Remove(old);
                    if (value != null) reviewMarks.Add(value);
                    if (reviewUnstored && reviewMarks.Count == 0) ReviewReadMarks();
                }
                else reviewMarks = ReviewMarks.Save(currentPath, old, value == null ? new ReviewMark[0] : new[] { value });
            }
            catch (Exception ex)
            {
                ThemedDialog.Inform(owner, "未能保存标记", ex.Message, DialogIcon.Warning);
                return false;
            }
            reviewSelectedMark = value == null ? null : value.Id;
            ReviewResolveMarks();
            return true;
        }

        private static int ReviewOccurrence(string prefix, string quote)
        {
            if (String.IsNullOrEmpty(quote)) return 0;
            int occurrence = 0, from = 0;
            while (from < prefix.Length)
            {
                int i = prefix.IndexOf(quote, from, StringComparison.Ordinal);
                if (i < 0) break;
                occurrence++;
                from = i + quote.Length;
            }
            return occurrence;
        }

        private ReviewMark ReviewAtCursor(bool bookmark)
        {
            int line = -1, occurrence = 0;
            string quote = "";
            bool fromSource = viewMode == ViewMode.Source || (viewMode == ViewMode.Split && !lastFocusWasPreview);
            if (fromSource)
            {
                int at = source.SelectionStart;
                line = LogicalLineOf(at);
                if (!bookmark && source.SelectionLength > 0 && source.SelectionLength <= 512)
                {
                    quote = source.SelectedText;
                    int start = LogicalLineStart(line);
                    occurrence = ReviewOccurrence(source.Text.Substring(start, at - start), quote);
                }
            }
            else
            {
                TextSelection selection = preview.Selection;
                if (selection != null && !selection.IsEmpty && lastRender != null)
                {
                    DependencyObject parent = selection.Start.Parent as DependencyObject;
                    while (parent != null)
                    {
                        var element = parent as TextElement;
                        int sourceLine;
                        if (element != null && lastRender.SourceLines.TryGetValue(element, out sourceLine))
                        {
                            line = sourceLine;
                            if (!bookmark)
                            {
                                string text = selection.Text;
                                if (text.Length <= 512 && selection.End.CompareTo(element.ContentEnd) <= 0)
                                {
                                    quote = text;
                                    occurrence = ReviewOccurrence(new TextRange(element.ContentStart, selection.Start).Text, quote);
                                    if (element is Paragraph && !String.IsNullOrWhiteSpace(quote) && quote.IndexOfAny(new[] { '\r', '\n' }) < 0)
                                    {
                                        int mapped = ReviewMapOccurrence((Paragraph)element, quote, occurrence, false, ref line);
                                        if (mapped < 0) quote = "";
                                        else occurrence = mapped;
                                    }
                                }
                            }
                            break;
                        }
                        parent = LogicalTreeHelper.GetParent(parent);
                    }
                }
                if (line < 0) line = FirstPreviewParagraph();
            }
            if (line < 0) line = 0;
            if (String.IsNullOrWhiteSpace(quote) || quote.IndexOfAny(new[] { '\r', '\n' }) >= 0 ||
                Char.IsHighSurrogate(quote[quote.Length - 1]) || Char.IsLowSurrogate(quote[0]))
            {
                quote = "";
                occurrence = 0;
            }
            LineReference anchor = ParagraphIndex.Capture(line);
            if (anchor == null) return null;
            return new ReviewMark { Anchor = anchor, Line = anchor.Line, Bookmark = bookmark, Quote = quote, Occurrence = occurrence };
        }

        private string ReviewSnippet(ReviewMark mark)
        {
            if (!String.IsNullOrEmpty(mark.Quote)) return mark.Quote;
            if (mark.Line < 0) return "原段落未找到，可重新定位";
            int start = LogicalLineStart(mark.Line);
            if (start < 0 || start >= source.Text.Length) return "";
            return LibraryDocument.Excerpt(source.Text, start, 120, 0, LogicalLineEnd(mark.Line));
        }

        private static string ReviewMarkKind(ReviewMark mark)
        {
            return ReviewEntry.Describe(mark);
        }

        private static readonly string[] HueResources = { "AlertWarning", "AlertTip", "AlertNote", "AlertImportant", "AlertCaution" };

        private static Border ReviewSwatch(ReviewHue hue)
        {
            var swatch = new Border { Width = 11, Height = 11, CornerRadius = new CornerRadius(6),
                VerticalAlignment = VerticalAlignment.Center };
            swatch.SetResourceReference(Border.BackgroundProperty, HueResources[(int)hue]);
            return swatch;
        }

        private MenuItem ReviewQuickMenu(bool underline)
        {
            var group = Item(underline ? "快速下划线" : "快速高亮", null, null);
            for (int i = 0; i < ReviewEntry.Hues.Length; i++)
            {
                var hue = (ReviewHue)i;
                var item = Item(ReviewEntry.Hues[i], null, delegate { ReviewMakeMark(false, false, hue, underline); });
                item.Icon = ReviewSwatch(hue);
                group.Items.Add(item);
            }
            return group;
        }

        private static FrameworkElement ReviewChoices(string label, string[] options, int selected, Action<int> choose, bool colors)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var title = ReviewWindow.LabelText(label, "Muted");
            title.Width = 48;
            row.Children.Add(title);
            var choices = new UniformGrid { Rows = 1 };
            choices.SetResourceReference(Panel.BackgroundProperty, "Surface2");
            row.Children.Add(choices);
            for (int i = 0; i < options.Length; i++)
            {
                int index = i;
                var option = new RadioButton { Content = options[i], IsChecked = i == selected, Padding = new Thickness(2) };
                option.SetResourceReference(StyleProperty, "SegmentButton");
                AutomationProperties.SetName(option, label + options[i]);
                if (colors)
                {
                    var chip = new StackPanel { Orientation = Orientation.Horizontal };
                    chip.Children.Add(ReviewSwatch((ReviewHue)i));
                    chip.Children.Add(new TextBlock { Text = " " + options[i] });
                    option.Content = chip;
                }
                option.Checked += delegate { choose(index); };
                choices.Children.Add(option);
            }
            return row;
        }

        private static TextBox ReviewTextBox(string name)
        {
            TextBox box = new TextBox { Padding = new Thickness(9, 6, 9, 6), FontSize = 13 };
            box.SetResourceReference(StyleProperty, "BareTextBox");
            box.SetResourceReference(Control.BackgroundProperty, "Surface2");
            box.SetResourceReference(Control.ForegroundProperty, "Text");
            box.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "Accent");
            AutomationProperties.SetName(box, name);
            return box;
        }

        private bool ReviewEditMark(Window owner, ReviewMark mark, ReviewMark old)
        {
            bool committed = false;
            var dialog = ReviewPrepareEditor(owner, mark, old, delegate { committed = true; });
            dialog.ShowDialog();
            return committed;
        }

        private ReviewWindow ReviewPrepareEditor(Window owner, ReviewMark mark, ReviewMark old, Action committed)
        {
            string title = mark.Bookmark ? "书签名称" : mark.Quote.Length == 0 ? "段落批注" : "选区批注";
            TextBox input = ReviewTextBox(title);
            input.MaxLength = 8192;
            input.AcceptsReturn = !mark.Bookmark;
            input.TextWrapping = TextWrapping.Wrap;
            input.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            input.Height = mark.Bookmark ? 40 : Math.Min(155, DesktopLayout.WorkArea(Host).Height / 4);
            input.Text = mark.Note;
            input.Loaded += delegate { input.Focus(); input.SelectAll(); };
            string snippet = ReviewSnippet(mark);
            if (snippet.Length > 100) snippet = LibraryDocument.Excerpt(snippet, 0, 100);
            string message = (mark.Line < 0 ? "待重新定位" : "第 " + (mark.Line + 1) + " 行") + "  ·  " + snippet;
            if (!mark.Bookmark) message += "\n批注可留空，只保留所选样式。";
            message += AppSettings.PrivateSession ? "\n临时会话，仅保留在此标签内。" :
                reviewUnstored ? "\n标记暂存在内存中，下次保存文档时会重试。" :
                String.IsNullOrEmpty(currentPath) ? "\n首次保存文档时再保存标记。" : "\n保存在本机批注库，不改动原文。";
            ReviewWindow dialog = new ReviewWindow(owner, title + "  ·  墨读 Markdown", 530, mark.Bookmark ? 255 : 445);
            TextBlock description = ReviewWindow.LabelText(message, "Muted");
            description.TextWrapping = TextWrapping.Wrap;
            description.MaxHeight = 108;
            description.Margin = new Thickness(0, 0, 0, 10);
            dialog.DockHeader(description);
            if (!mark.Bookmark)
            {
                dialog.DockHeader(ReviewChoices("样式", new[] { "高亮", "下划线" }, mark.Underline ? 1 : 0,
                    delegate(int n) { mark.Underline = n == 1; }, false));
                dialog.DockHeader(ReviewChoices("颜色", ReviewEntry.Hues, (int)mark.Hue,
                    delegate(int n) { mark.Hue = (ReviewHue)n; }, true));
            }
            dialog.Layout.Children.Add(input);
            bool saved = false, failed = false;
            var save = ReviewWindow.ActionButton("保存", delegate
            {
                mark.Note = String.IsNullOrWhiteSpace(input.Text) ? "" : input.Text;
                saved = ReviewChangeMark(dialog, old, mark);
                if (saved) { committed(); dialog.Close(); }
                else { failed = true; input.Focus(); }
            }, true);
            save.IsDefault = true;
            dialog.Actions.Children.Add(ReviewWindow.ActionButton("复制内容", delegate
            {
                try { if (!String.IsNullOrEmpty(input.Text)) Clipboard.SetText(input.Text); }
                catch (Exception ex) { ThemedDialog.Inform(dialog, "无法复制内容", ex.Message, DialogIcon.Warning); }
            }, false));
            dialog.Actions.Children.Add(save);
            dialog.Actions.Children.Add(ReviewWindow.ActionButton("取消", dialog.Close, false));
            dialog.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs args)
            {
                if (!saved && failed && ThemedDialog.Show(dialog, "放弃尚未保存的内容？", "关闭后刚才的输入将丢失。可返回继续编辑或复制。",
                    DialogIcon.Warning, new[] { "放弃", "继续编辑" }, 1, 1) != 0) args.Cancel = true;
            };
            return dialog;
        }

        private void ReviewMakeMark(bool bookmark, bool paragraph = false, ReviewHue? quick = null, bool underline = false)
        {
            ReviewSyncMarks();
            if (!ReviewEnsureReadable()) return;
            ReviewMark mark = ReviewAtCursor(bookmark);
            if (mark == null) { SetStatus("当前文档为空，请先添加正文。", true); return; }
            if (paragraph) { mark.Quote = ""; mark.Occurrence = 0; }
            if (quick.HasValue) { mark.Hue = quick.Value; mark.Underline = underline; }
            if (bookmark && reviewMarks.Exists(m => m.Bookmark && m.Line == mark.Line))
            {
                SetStatus("第 " + (mark.Line + 1) + " 行已有书签，可在「书签与批注面板」中修改。", true);
                return;
            }
            reviewModalDepth++;
            try
            {
                bool ok = bookmark || quick.HasValue ? ReviewChangeMark(Host, null, mark) : ReviewEditMark(Host, mark, null);
                if (ok) SetStatus("已添加" + ReviewMarkKind(mark) + "  ·  第 " + (mark.Line + 1) + " 行" +
                    (ReviewTemporary ? "  ·  暂存于当前标签" : ""), true);
            }
            finally { reviewModalDepth--; ResumeExternalCheck(); }
        }

        private void ReviewJumpMark(ReviewMark mark)
        {
            if (mark == null || mark.Line < 0) return;
            reviewSelectedMark = mark.Id;
            if (reviewPanel != null) reviewPanel.Select(mark.Id);
            ReviewJump(mark.Line);
            InvalidateReview();
            SetStatus(ReviewMarkKind(mark) + "  ·  第 " + (mark.Line + 1) + " 行  ·  " +
                (String.IsNullOrWhiteSpace(mark.Note) ? ReviewSnippet(mark) : mark.Note.Replace("\r", "").Replace('\n', ' ')), true);
        }

        private void ReviewNextMark(int direction)
        {
            ReviewSyncMarks();
            int count = reviewMarks.FindAll(m => m.Line >= 0).Count;
            if (count == 0)
            {
                SetStatus(reviewMarksProblem ?? (reviewMarks.Count == 0 ? "尚无书签或批注" : "原段落未找到，请在标记列表中重新定位。"), true);
                return;
            }
            int index = reviewMarks.FindIndex(m => m.Id == reviewSelectedMark && m.Line >= 0);
            index = index < 0 ? (direction < 0 ? count - 1 : 0) : (index + direction + count) % count;
            ReviewJumpMark(reviewMarks[index]);
        }
    }
}
