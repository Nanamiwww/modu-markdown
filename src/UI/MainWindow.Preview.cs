using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using LinkTarget = CodexMarkdownReader.Rendering.LinkTarget;

namespace CodexMarkdownReader.UI
{
    public sealed class InfoAction
    {
        public readonly string Label;
        public readonly Action Handler;

        public InfoAction(string label, Action handler)
        {
            Label = label;
            Handler = handler;
        }
    }

    public sealed partial class MainWindow
    {
        private RenderResult lastRender;
        private MarkdownDocument lastMarkdown;
        private string lastMarkdownText;
        private string outlineSignature;

        private readonly NavigationHistory history = new NavigationHistory();

        // ------------------------------------------------------------------ rendering

        private volatile bool windowClosed;
        private readonly PreviewQueue previewQueue = new PreviewQueue();
        private bool previewStale;
        private string previewFailure;
        // Probe only a bounded single-line edit early. Preserve the measured
        // wait for structural changes, especially on large documents.
        private const int PatchDelayMs = 85;
        private double fullRenderDelayMs = 140;
        private bool earlyPreviewProbe;

        private void ClearPreview(string message = null)
        {
            CancelLongFlow();
            activePreviewOptions = null;
            lastMarkdown = null;
            lastMarkdownText = null;
            lastRender = null;
            previewStale = true;
            previewFailure = message;
            outlineSignature = null;
            outlineList.Items.Clear();
            outlineEmpty.Visibility = Visibility.Visible;
            RebuildParagraphMap();
            PreviewChangedForFind();
            ClearFindResults();
            preview.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            preview.Document = message == null ? new FlowDocument() :
                new FlowDocument(new Paragraph(new Run(message))) { PagePadding = new Thickness(24) };
        }

        private void ScheduleRender()
        {
            CancelLongFlow();
            previewQueue.Cancel();
            previewStale = true;
            renderTimer.Stop();
            // Even the first keystroke after opening a long file gets a cheap patch attempt.
            // For structural changes, keep the longer delay measured during the last layout.
            earlyPreviewProbe = fullRenderDelayMs > PatchDelayMs && CanPatchPreview;
            renderTimer.Interval = TimeSpan.FromMilliseconds(earlyPreviewProbe ? PatchDelayMs : fullRenderDelayMs);
            renderTimer.Start();
        }

        // Parsing and decoding produce plain data or frozen bitmaps. WPF controls stay on the dispatcher.
        private void QueueRender()
        {
            if (windowClosed) return;
            if (earlyPreviewProbe)
            {
                earlyPreviewProbe = false;
                if (TryPatchParagraph()) return;
                renderTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, fullRenderDelayMs - PatchDelayMs));
                renderTimer.Start();
                return;
            }
            if (fullRenderDelayMs <= PatchDelayMs && TryPatchParagraph()) return;
            string root = currentPath == null ? null : Path.GetDirectoryName(currentPath);
            previewQueue.Enqueue(source.Text ?? "", root, viewMode == ViewMode.Source ? null : ReaderApp.Images, Dispatcher,
                delegate(MarkdownDocument document) { if (!windowClosed) RenderNow(true, document); });
        }

        private void RenderNow(bool preserveScroll, MarkdownDocument prepared = null)
        {
            renderTimer.Stop();
            CancelLongFlow();
            previewQueue.Cancel();
            earlyPreviewProbe = false;
            string text = source.Text ?? "";
            string priorFailure = previewFailure;
            Stopwatch watch = Stopwatch.StartNew();
            try
            {
                previewFailure = null;
                EnsureScrollViewers();
                double offset = preserveScroll && previewScroll != null ? previewScroll.VerticalOffset : 0;
                MarkdownDocument markdown = prepared ?? MarkdownParser.Parse(text);
                if (viewMode == ViewMode.Source)
                {
                    if (activePreviewOptions != null || preview.Document.Blocks.Count != 0) ClearPreview();
                    previewStale = true;
                    lastMarkdown = markdown;
                    lastMarkdownText = text;
                    lastRender = new RenderResult { Markdown = markdown };
                    foreach (HeadingInfo h in markdown.Headings)
                        lastRender.Headings.Add(new KeyValuePair<HeadingInfo, TextElement>(h, null));
                    UpdateOutline();
                    ReviewRendered();
                    if (priorFailure != null && normalStatus == priorFailure) RefreshDirtyStatus();
                    fullRenderDelayMs = 150;
                    renderTimer.Interval = TimeSpan.FromMilliseconds(fullRenderDelayMs);
                    return;
                }
                PreviewRenderOptions options = new PreviewRenderOptions();
                options.Palette = ReaderApp.Palette ?? Palette.Create(false);
                options.BaseDirectory = String.IsNullOrEmpty(currentPath) ? null : Path.GetDirectoryName(currentPath);
                options.Images = ReaderApp.Images;
                options.LinkHandler = HandleLink;
                options.WikiLink = ConfigureWikiLink;
                options.Bibliography = CurrentBibliography;
                options.ViewPicture = ViewPicture;
                ApplyReadingStyle(options);
                options.Notify = delegate(string message) { SetStatus(message, true); };
                int generation = documentGeneration;
                options.InspectBlock=delegate(CodexMarkdownReader.Markdown.Block block)
                {
                    if (windowClosed || generation!=documentGeneration || source.Text!=lastMarkdownText || activePreviewOptions!=options)
                    { SetStatus("源码已变化，请等预览刷新后重试",true); return; }
                    InspectResearchBlock(block);
                };
                options.ToggleTaskAt = delegate(int line, int column, bool completed)
                {
                    if (windowClosed || generation != documentGeneration || source.Text != lastMarkdownText || activePreviewOptions != options) { SetStatus("源码已变化，请等预览刷新后重试", true); return; }
                    string taskText = source.Text;
                    int start = LogicalLineStart(line);
                    if (line < 0 || start < 0 || column < 1 || column >= LogicalLineEnd(line) - start - 1) return;
                    int index = start + column;
                    if (taskText[index - 1] != '[' || taskText[index + 1] != ']' ||
                        (completed ? taskText[index] != ' ' : taskText[index] != 'x' && taskText[index] != 'X')) return;
                    ChangeRange(index, 1, completed ? "x" : " ", false);
                    RenderNow(true);
                };
                if (!preserveScroll && prepared == null && currentPath != null && text.Length >= 64000 && markdown.Blocks.Count >= 320)
                {
                    StartLongFlow(markdown, text, options, priorFailure);
                    return;
                }
                RenderResult result = new FlowDocumentRenderer(options).Render(markdown);
                CommitFlow(result, text, options, offset, priorFailure);
            }
            catch (Exception ex)
            {
                // A failed render must never leave another document's links, headings or search hits live.
                ClearPreview("预览失败，源码已保留。可继续编辑，或修正后重试。\n" + ex.Message);
                if (immersive) ToggleImmersion();
                if (viewMode == ViewMode.Preview)
                {
                    viewMode = ViewMode.Split;
                    ApplyViewMode(false);
                }
                ReviewRendered();
                SetStatus(previewFailure, false);
            }
            SetRenderDelay(watch);
        }

        private void CommitFlow(RenderResult result, string text, PreviewRenderOptions options, double offset, string priorFailure)
        {
            MarkdownDocument markdown = result.Markdown;
            activePreviewOptions = options;
            result.Document.AllowDrop = true;
            lastRender = result;
            lastMarkdown = markdown;
            lastMarkdownText = text;

            MarkProgrammaticPreviewScroll();
            preview.HorizontalScrollBarVisibility = result.Document.MinPageWidth > 0 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            preview.Document = result.Document;
            previewStale = false;
            hiddenStyleDirty = false;
            UpdatePreviewPadding();
            if (previewPanel.Visibility == Visibility.Visible)
            {
                preview.UpdateLayout();
                EnsureScrollViewers();
                if (previewScroll != null) previewScroll.ScrollToVerticalOffset(Math.Min(offset, Math.Max(0, previewScroll.ExtentHeight)));
            }
            UpdateOutline();
            PreviewChangedForFind();
            ReviewRendered();
            if (priorFailure != null && normalStatus == priorFailure) RefreshDirtyStatus();
        }

        private void SetRenderDelay(Stopwatch watch)
        {
            watch.Stop();
            // Longer documents re-render less eagerly so typing stays smooth.
            fullRenderDelayMs = Math.Max(120, Math.Min(900, watch.ElapsedMilliseconds * 1.5 + 60));
            renderTimer.Interval = TimeSpan.FromMilliseconds(fullRenderDelayMs);
        }

        // ------------------------------------------------------------------ outline

        private void UpdateOutline()
        {
            if (sourceSyntax != null) sourceSyntax.InvalidateVisual();
            if (lastRender == null) return;
            StringBuilder signature = new StringBuilder();
            foreach (KeyValuePair<HeadingInfo, TextElement> pair in lastRender.Headings)
                signature.Append(pair.Key.Level).Append('|').Append(pair.Key.Id).Append('|').Append(pair.Key.SourceLine).Append('|').Append(pair.Key.Text).Append('\n');
            string value = signature.ToString();
            if (value == outlineSignature) return;
            outlineSignature = value;

            outlineList.Items.Clear();
            int minLevel = 6;
            foreach (KeyValuePair<HeadingInfo, TextElement> pair in lastRender.Headings) minLevel = Math.Min(minLevel, pair.Key.Level);
            foreach (KeyValuePair<HeadingInfo, TextElement> pair in lastRender.Headings)
            {
                HeadingInfo heading = pair.Key;
                ListBoxItem item = new ListBoxItem();
                item.Tag = heading;
                TextBlock label = new TextBlock();
                label.Text = String.IsNullOrWhiteSpace(heading.Text) ? "（空标题）" : heading.Text;
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                label.FontSize = heading.Level == minLevel ? 13 : 12.5;
                if (heading.Level == minLevel) label.FontWeight = FontWeights.SemiBold;
                label.Margin = new Thickness((heading.Level - minLevel) * 13, 0, 0, 0);
                item.Content = label;
                item.ToolTip = heading.Text;
                AutomationProperties.SetName(item, "第 " + heading.Level.ToString(CultureInfo.InvariantCulture) + " 级标题：" + heading.Text);
                outlineList.Items.Add(item);
            }
            outlineEmpty.Visibility = lastRender.Headings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            scrollSpyTimer.Stop();
            scrollSpyTimer.Start();
        }

        private void ActivateOutlineItem(DependencyObject origin)
        {
            ListBoxItem item = FindAncestor<ListBoxItem>(origin);
            if (item == null) return;
            HeadingInfo heading = item.Tag as HeadingInfo;
            if (heading != null) NavigateToHeading(heading, true);
        }

        private void ActivateSelectedOutline()
        {
            ListBoxItem item = outlineList.SelectedItem as ListBoxItem;
            if (item == null) return;
            HeadingInfo heading = item.Tag as HeadingInfo;
            if (heading != null) NavigateToHeading(heading, true);
        }

        private void NavigateToHeading(HeadingInfo heading, bool pushHistory)
        {
            if (pushHistory) PushHistory();
            suppressScrollSync = true;
            try
            {
                if (viewMode != ViewMode.Preview) ScrollSourceToLine(heading.SourceLine, viewMode == ViewMode.Source);
                TextElement element;
                if (viewMode != ViewMode.Source && lastRender != null && heading.Id != null && lastRender.Anchors.TryGetValue(heading.Id, out element))
                    ScrollPreviewToElement(element);
            }
            finally
            {
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate { suppressScrollSync = false; }));
            }
        }

        private void ScrollSourceToLine(int line, bool focus)
        {
            int index = LogicalLineStart(line);
            if (index < 0) return;
            source.CaretIndex = index;
            try
            {
                source.UpdateLayout();
                EnsureScrollViewers();
                Rect rect = source.GetRectFromCharacterIndex(index);
                if (sourceScroll != null && !rect.IsEmpty)
                    sourceScroll.ScrollToVerticalOffset(Math.Max(0, sourceScroll.VerticalOffset + rect.Top - 24));
            }
            catch { }
            if (focus) source.Focus();
        }

        private double ElementTop(TextElement element)
        {
            if (element == null) return Double.NaN;
            try
            {
                Rect rect = element.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                if (rect.IsEmpty) return Double.NaN;
                return rect.Top;
            }
            catch { return Double.NaN; }
        }

        private void ScrollPreviewToElement(TextElement element)
        {
            if (previewPanel.Visibility != Visibility.Visible) return;
            preview.UpdateLayout();
            EnsureScrollViewers();
            if (previewScroll == null) { element.BringIntoView(); return; }
            double margin = 18 * preview.Zoom / 100.0;
            MarkProgrammaticPreviewScroll();
            // Pixel distances are converted to scroll units, which differ when the preview is zoomed.
            PreviewScrolling.ScrollToTop(previewScroll, element, margin);
            // Check again once layout has settled (long documents finish formatting in the background).
            int generation = documentGeneration;
            var rendered = lastRender;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                if (windowClosed || generation != documentGeneration || previewScroll == null || lastRender != rendered) return;
                MarkProgrammaticPreviewScroll();
                PreviewScrolling.ScrollToTop(previewScroll, element, margin);
            }));
        }

        private void UpdateActiveHeading()
        {
            if (lastRender == null || lastRender.Headings.Count == 0 || outlineList.Items.Count != lastRender.Headings.Count) return;
            int active = -1;
            if (viewMode == ViewMode.Source)
            {
                int firstLine = 0;
                try
                {
                    int firstIndex = source.GetCharacterIndexFromPoint(new Point(source.Padding.Left + 2, source.Padding.Top + 2), true);
                    if (firstIndex >= 0) firstLine = LogicalLineOf(firstIndex);
                }
                catch { }
                for (int i = 0; i < lastRender.Headings.Count; i++)
                    if (lastRender.Headings[i].Key.SourceLine <= firstLine) active = i;
            }
            else
            {
                double threshold = 48 * preview.Zoom / 100.0;
                for (int i = 0; i < lastRender.Headings.Count; i++)
                {
                    double top = ElementTop(lastRender.Headings[i].Value);
                    if (Double.IsNaN(top)) continue;
                    if (top <= threshold) active = i; else break;
                }
                if (active < 0 && previewScroll != null && previewScroll.VerticalOffset < 4) active = 0;
                if (previewScroll != null && previewScroll.ScrollableHeight > 0 && previewScroll.VerticalOffset >= previewScroll.ScrollableHeight - 2)
                {
                    // At the very bottom the last visible heading counts as current.
                    for (int i = lastRender.Headings.Count - 1; i >= 0; i--)
                    {
                        double top = ElementTop(lastRender.Headings[i].Value);
                        if (!Double.IsNaN(top) && top < PreviewScrolling.ViewportPixels(previewScroll)) { active = Math.Max(active, i); break; }
                    }
                }
            }
            if (active < 0) { outlineList.SelectedIndex = -1; return; }
            if (outlineList.SelectedIndex != active)
            {
                outlineList.SelectedIndex = active;
                outlineList.ScrollIntoView(outlineList.Items[active]);
            }
        }

        // ------------------------------------------------------------------ anchors & links

        private bool ScrollToAnchor(string fragment)
        {
            if (lastRender == null || String.IsNullOrEmpty(fragment)) return false;
            if (viewMode == ViewMode.Source) SetViewMode(ViewMode.Split);
            TextElement element = FindAnchor(fragment);
            if (element == null)
            {
                SetStatus("本文中找不到锚点：#" + fragment, true);
                return false;
            }
            if (viewMode == ViewMode.Source) SetViewMode(ViewMode.Split);
            HeadingInfo heading = null;
            foreach (KeyValuePair<HeadingInfo, TextElement> pair in lastRender.Headings) if (Object.ReferenceEquals(pair.Value, element)) { heading = pair.Key; break; }
            if (heading != null) { NavigateToHeading(heading, false); return true; }
            suppressScrollSync = true;
            ScrollPreviewToElement(element);
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate { suppressScrollSync = false; }));
            return true;
        }

        private TextElement FindAnchor(string fragment)
        {
            if (lastRender == null || String.IsNullOrEmpty(fragment)) return null;
            Dictionary<string, TextElement> anchors = lastRender.Anchors;
            TextElement element;
            if (anchors.TryGetValue(fragment, out element)) return element;
            if (anchors.TryGetValue(TextUtil.Slugify(fragment), out element)) return element;
            string decoded = fragment;
            try { decoded = Uri.UnescapeDataString(fragment); } catch { }
            if (anchors.TryGetValue(decoded, out element)) return element;
            string lower = decoded.ToLowerInvariant();
            if (anchors.TryGetValue(lower, out element)) return element;
            string slug = TextUtil.Slugify(decoded);
            if (anchors.TryGetValue(slug, out element)) return element;
            foreach (KeyValuePair<string, TextElement> pair in anchors)
                if (String.Equals(pair.Key, decoded, StringComparison.OrdinalIgnoreCase)) return pair.Value;
            return null;
        }

        private void ScrollToAnchorWhenReady(string fragment)
        {
            int generation = documentGeneration;
            int request = CancelPendingLocation();
            WhenFlowReady(delegate
            {
                if (!windowClosed && generation == documentGeneration && request == locationRequest) ScrollToAnchor(fragment);
            });
        }

        private void RestorePreviewOffsetWhenReady(double offset)
        {
            int generation = documentGeneration;
            int request = CancelPendingLocation();
            WhenFlowReady(delegate
            {
                if (windowClosed || generation != documentGeneration || request != locationRequest) return;
                EnsureScrollViewers();
                if (previewScroll == null) return;
                MarkProgrammaticPreviewScroll();
                previewScroll.ScrollToVerticalOffset(offset);
            });
        }

        private void HandleLink(LinkTarget target, bool newWindow)
        {
            if (target == null) return;
            switch (target.Kind)
            {
                case LinkKind.Anchor:
                    PushHistory();
                    ScrollToAnchor(target.Fragment);
                    return;
                case LinkKind.MarkdownFile:
                    if (newWindow)
                    {
                        if (CanFollowDocumentLink(target.Path)) ReaderApp.OpenInNewWindow(target.Path, null, target.Fragment);
                        return;
                    }
                    if (String.Equals(target.Path, currentPath, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!String.IsNullOrEmpty(target.Fragment)) { PushHistory(); ScrollToAnchor(target.Fragment); }
                        return;
                    }
                    NavigateToFile(target.Path, target.Fragment, true);
                    return;
                case LinkKind.LocalFile:
                    if (target.Safety == FileSafety.Confirm)
                    {
                        int choice = ThemedDialog.Show(Host, "打开这个文件？", "这类文件可能包含宏或会运行程序。请只在确认来源可信时打开。", target.Path,
                            DialogIcon.Warning, new string[] { "打开", "取消" }, 1, 1);
                        if (choice != 0) return;
                    }
                    ShellOpen(target);
                    return;
                case LinkKind.LocalDirectory:
                case LinkKind.Web:
                case LinkKind.Mail:
                    ShellOpen(target);
                    return;
            }
        }

        private void ShellOpen(LinkTarget target)
        {
            string shellTarget;
            if (!LinkPolicy.TryGetShellTarget(target, out shellTarget))
            {
                ThemedDialog.Inform(Host, "无法打开链接", "链接指向的本地文件或文件夹不存在、已被更改，或者该类型出于安全考虑不支持打开。", DialogIcon.Warning);
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo { FileName = shellTarget, UseShellExecute = true });
                SetStatus("已打开 " + shellTarget, true);
            }
            catch (Exception ex)
            {
                ThemedDialog.Show(Host, "无法打开链接", ex.Message, shellTarget, DialogIcon.Warning, new string[] { "确定" }, 0, 0);
            }
        }

        // ------------------------------------------------------------------ history

        private void PushHistory()
        {
            history.Visit(CurrentEntry());
            UpdateNavigationButtons();
        }

        private NavEntry CurrentEntry()
        {
            NavEntry entry = new NavEntry();
            entry.Path = currentPath;
            if (currentPath == null) entry.UntitledGeneration = documentGeneration;
            entry.Position = CaptureReadingPosition();
            entry.Offset = previewScroll != null ? previewScroll.VerticalOffset : 0;
            entry.SourceOffset = source.VerticalOffset;
            return entry;
        }

        private bool NavigateToFile(string path, string fragment, bool pushHistory)
        {
            bool separate = pinned || FindOpenTab(path) != null;
            if (!separate && !ConfirmDiscardOrSave()) return false;
            if (!CanFollowDocumentLink(path)) return false;
            NavEntry previous = CurrentEntry();
            bool opened = separate ? OpenDocumentTab(path, fragment)
                : LoadDocument(path, 0, fragment, null, true, true, true);
            MainWindow page = separate ? Host.activeTab : this;
            if (opened && pushHistory && previous.Path != null) page.history.Visit(previous);
            page.UpdateNavigationButtons();
            return opened;
        }

        private bool CanFollowDocumentLink(string path)
        {
            if (SafeExists(path)) return true;
            if (discardedOnClose)
            {
                discardedOnClose = false;
                SaveDraftIfDirty();
            }
            SetStatus("链接目标已变更或不适合自动打开，可手动选择文件。", true);
            return false;
        }

        private void NavigateBack() { NavigateHistory(true); }
        private void NavigateForward() { NavigateHistory(false); }

        private void NavigateHistory(bool backwards)
        {
            NavEntry entry = history.Peek(backwards);
            if (entry == null) return;
            bool samePath = entry.Path == null ? currentPath == null && entry.UntitledGeneration == documentGeneration
                : String.Equals(entry.Path, currentPath, StringComparison.OrdinalIgnoreCase);
            MainWindow page = samePath ? this : FindOpenTab(entry.Path);
            if (page != null || (pinned && SafeExists(entry.Path)))
            {
                NavEntry previous = CurrentEntry();
                if (page == null)
                {
                    if (!OpenTab(entry.Path, null, -1, false, false)) return;
                    page = Host.activeTab;
                }
                else Host.ActivateTab(page);
                history.CompleteTo(backwards, previous, page.history);
                page.RestoreNavigationEntry(entry);
                page.UpdateNavigationButtons();
                UpdateNavigationButtons();
                return;
            }
            if (!SafeExists(entry.Path))
            {
                history.Complete(backwards, null);
                UpdateNavigationButtons();
                SetStatus("上一个位置的文件已不可用", true);
                return;
            }
            if (!ConfirmDiscardOrSave()) return;
            if (!CanFollowDocumentLink(entry.Path)) return;
            NavEntry current = CurrentEntry();
            if (LoadDocument(entry.Path, 0, null, null, true, false, true))
            {
                history.Complete(backwards, current);
                RestoreNavigationEntry(entry);
            }
            UpdateNavigationButtons();
        }

        private void RestoreNavigationEntry(NavEntry entry)
        {
            CancelPendingLocation();
            if (entry.Position != null) RestoreReadingPositionWhenReady(entry.Position, true);
            else if (viewMode == ViewMode.Source) source.ScrollToVerticalOffset(entry.SourceOffset);
            else RestorePreviewOffsetWhenReady(entry.Offset);
        }

        private void UpdateNavigationButtons()
        {
            if (backButton == null) return;
            backButton.IsEnabled = history.BackCount > 0;
            forwardButton.IsEnabled = history.ForwardCount > 0;
        }

        // ------------------------------------------------------------------ info bar

        private void ShowInfoBar(DialogIcon icon, string message, params InfoAction[] actions)
        {
            bool warning = icon == DialogIcon.Warning;
            infoBar.SetResourceReference(Border.BackgroundProperty, warning ? "WarningBg" : "InfoBg");
            infoBar.SetResourceReference(Border.BorderBrushProperty, warning ? "WarningBorder" : "InfoBorder");
            infoText.SetResourceReference(TextBlock.ForegroundProperty, warning ? "WarningText" : "Text");
            FrameworkElement glyph = Icons.Create(warning ? Icons.Warning : Icons.Info, 16, 1.5);
            infoIconHost.Child = glyph;
            infoIconHost.SetResourceReference(TextElement.ForegroundProperty, warning ? "AlertWarning" : "Accent");
            infoText.Text = message;
            infoActions.Children.Clear();
            foreach (InfoAction action in actions)
            {
                InfoAction captured = action;
                Button button = new Button();
                button.SetResourceReference(StyleProperty, "TextButton");
                button.Content = action.Label;
                button.Height = 28;
                button.MinWidth = 0;
                button.Padding = new Thickness(12, 0, 12, 0);
                button.Margin = new Thickness(6, 0, 0, 0);
                button.Click += delegate { captured.Handler(); };
                infoActions.Children.Add(button);
            }
            infoBar.Visibility = Visibility.Visible;
        }

        private void HideInfoBar()
        {
            if (infoBar != null) infoBar.Visibility = Visibility.Collapsed;
        }
    }
}
