using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;
using Microsoft.Win32;
using MarkdownDocument = CodexMarkdownReader.Markdown.MarkdownDocument;
using LinkTarget = CodexMarkdownReader.Rendering.LinkTarget;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal sealed class ParallelPane
        {
            // No editor, watcher, draft, navigation or history objects are created here.
            // A weak reference lets closed tab trees go even while their snapshots remain.
            private sealed class Snapshot
            {
                internal WeakReference Tab;
                internal int Generation;
                internal bool Dirty;
                internal string Path, Text, Label;
                internal Bibliography Library;

                internal MainWindow LiveTab()
                {
                    var page = Tab == null ? null : Tab.Target as MainWindow;
                    if (page == null || page.windowClosed || !page.Host.tabs.Contains(page) ||
                        page.startPage.Visibility == Visibility.Visible) return null;
                    if (Generation == page.documentGeneration ||
                        Path != null && String.Equals(Path, page.currentPath, StringComparison.OrdinalIgnoreCase)) return page;
                    return null;
                }
            }

            private readonly ParallelReader reader;
            internal readonly DockPanel Panel = new DockPanel();
            internal readonly FlowDocumentScrollViewer Viewer = new FlowDocumentScrollViewer {
                IsToolBarVisible = false, MinZoom = 50, MaxZoom = 250, IsTabStop = true, Focusable = true,
                IsInactiveSelectionHighlightEnabled = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            internal RenderResult Rendered { get; private set; }
            internal bool Busy { get; private set; }
            internal readonly TextBlock Notice = new TextBlock { VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(7,0,6,0) };
            private readonly TextBlock name = new TextBlock { Text = "选择标签页", FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis };
            private readonly TextBlock percent = new TextBlock { VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4,0,6,0), FontSize = 12 };
            private readonly Button choose, chapters, zoom;
            private readonly FrameworkElement empty;
            private readonly PreviewQueue queue = new PreviewQueue();
            private Snapshot current;
            private int request;
            private double? pendingScroll;
            private bool muteScroll, error;
            private ScrollViewer scroll;
            private string side;
            internal ScrollViewer Scroller { get { return scroll ?? (scroll = FindVisualChild<ScrollViewer>(Viewer)); } }
            internal bool CanScroll { get { return current != null && Scroller != null && Scroller.ScrollableHeight > 0; } }
            internal double Ratio { get { return CanScroll ? Math.Min(1, Math.Max(0, Scroller.VerticalOffset / Scroller.ScrollableHeight)) : 0; } }

            internal ParallelPane(ParallelReader owner)
            {
                reader = owner;
                Panel.GotKeyboardFocus += delegate { owner.TakeFocus(this); };
                Panel.PreviewMouseDown += delegate { owner.TakeFocus(this); pendingScroll = null; };
                Panel.SetResourceReference(DockPanel.BackgroundProperty, "PreviewBg");
                var head = new DockPanel();
                chapters = TabAction("章节 ▾", Chapters);
                chapters.IsEnabled = false;
                DockPanel.SetDock(chapters, Dock.Right);
                head.Children.Add(chapters);
                var open = TabAction("打开文件…", ChooseFile);
                open.ToolTip = "只读打开本地 Markdown 或文本文件的磁盘版本";
                DockPanel.SetDock(open, Dock.Right);
                head.Children.Add(open);
                choose = TabAction("选择标签页", PickTab);
                choose.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                var title = new DockPanel();
                var arrow = new TextBlock { Text = "▾", Margin = new Thickness(5,0,0,0) };
                DockPanel.SetDock(arrow, Dock.Right);
                title.Children.Add(arrow);
                title.Children.Add(name);
                choose.Content = title;
                head.Children.Add(choose);
                AddBar(head, Dock.Top);

                var foot = new DockPanel();
                var scale = new StackPanel { Orientation = Orientation.Horizontal };
                percent.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                scale.Children.Add(percent);
                var minus = TabAction("－", delegate { ZoomBy(-10); });
                minus.ToolTip = "缩小  Ctrl+−";
                scale.Children.Add(minus);
                zoom = TabAction("100%", delegate { ZoomBy(0); });
                zoom.ToolTip = "恢复 100%  Ctrl+0";
                scale.Children.Add(zoom);
                var plus = TabAction("＋", delegate { ZoomBy(10); });
                plus.ToolTip = "放大  Ctrl++";
                scale.Children.Add(plus);
                DockPanel.SetDock(scale, Dock.Right);
                foot.Children.Add(scale);
                foot.Children.Add(Notice);
                AutomationProperties.SetLiveSetting(Notice, AutomationLiveSetting.Polite);
                AddBar(foot, Dock.Bottom);
                var body = new Grid();
                Viewer.Zoom = Math.Max(50, Math.Min(250, owner.HostWindow.settings.Zoom));
                zoom.Content = Viewer.Zoom + "%";
                Viewer.SetResourceReference(FlowDocumentScrollViewer.SelectionBrushProperty, "Selection");
                Viewer.SetResourceReference(Control.BackgroundProperty, "PreviewBg");
                Viewer.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Moved));
                Viewer.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e)
                {
                    owner.TakeFocus(this);
                    pendingScroll = null;
                    if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                    ZoomBy(e.Delta > 0 ? 10 : -10);
                    e.Handled = true;
                };
                body.Children.Add(Viewer);
                var intro = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                intro.Children.Add(new TextBlock { Text = "选择一篇文档", FontSize = 18, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0,0,0,12) });
                var browse = TabAction("打开本地文件…", ChooseFile);
                browse.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
                browse.Height = 34;
                intro.Children.Add(browse);
                intro.Children.Add(TabAction("从已打开的标签页选择", PickTab));
                empty = intro;
                body.Children.Add(empty);
                Panel.Children.Add(body);
                Message("未选择文档");
            }

            private void AddBar(UIElement child, Dock edge)
            {
                var border = new Border { Child = child, Padding = new Thickness(6,4,6,4),
                    BorderThickness = edge == Dock.Top ? new Thickness(0,1,0,1) : new Thickness(0,1,0,0) };
                border.SetResourceReference(Border.BackgroundProperty, "TitleBar");
                border.SetResourceReference(Border.BorderBrushProperty, "Border");
                DockPanel.SetDock(border, edge);
                Panel.Children.Add(border);
            }

            internal void SetSide(string value)
            {
                side = value;
                AutomationProperties.SetName(Viewer, side + "侧只读预览");
                AutomationProperties.SetName(choose, side + "侧切换标签页 · " + name.Text);
                AutomationProperties.SetName(chapters, side + "侧章节定位");
            }

            private void PickTab()
            {
                var tabs = reader.AvailableTabs();
                if (tabs.Count == 0) { Message("暂无标签页，可直接打开文件"); return; }
                var names = new List<string>();
                foreach (var tab in tabs)
                {
                    string location = tab.currentPath ?? "未命名文档";
                    names.Add((tab.Host == reader.HostWindow ? "" : "其他窗口 · ") + "标签 " +
                        (tab.Host.tabs.IndexOf(tab) + 1) + "    " + tab.tabLabel + "    " + location);
                }
                reader.Pick(choose, "筛选已打开的标签页", names, i => ReadTab(tabs[i], false));
            }

            internal void ChooseFile()
            {
                var dialog = new OpenFileDialog { Title = "只读打开本地文件的磁盘版本",
                    Filter = "Markdown 或文本文件|*.md;*.markdown;*.mkd;*.mkdn;*.mdown;*.txt",
                    CheckFileExists = true, RestoreDirectory = true };
                if (dialog.ShowDialog(reader) == true) ReadFile(dialog.FileName, false);
            }

            private int Start()
            {
                queue.Cancel();
                Busy = true;
                Message("正在读取…");
                return ++request;
            }

            internal void Stop() { ++request; queue.Cancel(); Busy = false; }

            internal void ReadTab(MainWindow page, bool preserve)
            {
                if (page == null || page.windowClosed || !page.Host.tabs.Contains(page) || page.startPage.Visibility == Visibility.Visible)
                {
                    Message("标签页已关闭，请重新选择", true);
                    return;
                }
                int id = Start();
                bool dirty = page.IsDirty;
                Prepare(new Snapshot {
                    Tab = new WeakReference(page), Path = page.currentPath, Generation = page.documentGeneration,
                    Library = page.CurrentBibliography, Text = page.source.Text, Dirty = dirty,
                    Label = dirty ? "标签 · 未保存" : "标签快照"
                }, preserve, id);
            }

            internal void ReadFile(string path, bool preserve)
            {
                int id = Start();
                var dispatcher = reader.Dispatcher;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Snapshot data = null;
                    string problem = null;
                    try
                    {
                        if (!LinkPolicy.IsMarkdownPath(path) || !LinkPolicy.IsOrdinaryPath(path))
                            throw new IOException("请选择本地 Markdown 或 .txt 文件");
                        string full = Path.GetFullPath(path);
                        var decoded = TextFileCodec.Decode(TextFileCodec.ReadStableDocument(full), 0);
                        data = new Snapshot { Path = full, Text = decoded.Text,
                            Label = "磁盘 · " + decoded.Format.EncodingLabel + (decoded.Format.LossyDecode ? " · 编码异常" : "") };
                    }
                    catch (Exception ex) { problem = ex.Message; }
                    if (dispatcher.HasShutdownStarted) return;
                    dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                    {
                        if (id != request) return;
                        if (data == null) Failed(problem);
                        else Prepare(data, preserve, id);
                    }));
                });
            }

            private void Prepare(Snapshot data, bool preserve, int id)
            {
                string root = data.Path == null ? null : Path.GetDirectoryName(data.Path);
                queue.Enqueue(data.Text, root, ReaderApp.Images, reader.Dispatcher, delegate(MarkdownDocument markdown)
                {
                    if (id != request) return;
                    Busy = false;
                    if (markdown == null) Failed("无法解析本文");
                    else Display(data, markdown, preserve);
                });
            }

            private void Failed(string text)
            {
                Busy = false;
                Message((current == null ? "无法打开 · " : "保留原快照 · ") + text, true);
            }

            internal void Refresh()
            {
                if (current == null || Busy) return;
                if (current.Tab == null) ReadFile(current.Path, true);
                else if (current.LiveTab() != null) ReadTab(current.LiveTab(), true);
                else Failed("原标签已关闭或换档，请重新选择");
            }

            internal void Restyle()
            {
                if (Rendered != null) Display(current, Rendered.Markdown, true);
            }

            private void Display(Snapshot data, MarkdownDocument markdown, bool preserve)
            {
                try
                {
                    var options = new PreviewRenderOptions { Palette = ReaderApp.Palette, Images = ReaderApp.Images,
                        BaseDirectory = data.Path == null ? null : Path.GetDirectoryName(data.Path),
                        Bibliography = data.Library, Notify = text => Message(text), LinkHandler = Link };
                    reader.HostWindow.ApplyReadingStyle(options);
                    var next = new FlowDocumentRenderer(options).Render(markdown);
                    double inset = Math.Min(30, reader.HostWindow.settings.PageInset);
                    next.Document.PagePadding = new Thickness(inset, 20, inset, 48);
                    double ratio = preserve ? Ratio : 0;
                    muteScroll = true;
                    Viewer.HorizontalScrollBarVisibility = next.Document.MinPageWidth > 0 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
                    Viewer.Document = next.Document;
                    current = data;
                    Rendered = next;
                    chapters.IsEnabled = next.Headings.Count != 0;
                    empty.Visibility = Visibility.Collapsed;
                    name.Text = String.IsNullOrEmpty(data.Path) ? "未命名.md" : Path.GetFileName(data.Path);
                    choose.ToolTip = (data.Path ?? name.Text) + "\n单击切换已打开的标签页";
                    SetSide(side);
                    Message(data.Label);
                    CheckSource();
                    RestoreRatio(ratio);
                }
                catch (Exception ex) { Failed(ex.Message); }
                finally { muteScroll = false; }
                reader.LayoutChanged();
            }

            internal void CheckSource()
            {
                if (Busy || error || current == null || current.Tab == null) return;
                var page = current.LiveTab();
                if (page == null) Message("已脱离原标签 · 保留快照");
                else if (current.Path != page.currentPath || page.source.Text != current.Text || current.Library != page.CurrentBibliography ||
                    page.IsDirty != current.Dirty)
                    Message("标签已变更 · F5 刷新");
                else Message(current.Label);
            }

            private void Message(string text, bool warning = false)
            {
                error = warning;
                Notice.Text = text;
                Notice.ToolTip = text;
                Notice.SetResourceReference(TextBlock.ForegroundProperty, warning ? "Danger" : "Muted");
            }

            internal void ZoomBy(int delta)
            {
                double ratio = Ratio;
                muteScroll = true;
                try
                {
                    Viewer.Zoom = delta == 0 ? 100 : Math.Max(Viewer.MinZoom, Math.Min(Viewer.MaxZoom, Viewer.Zoom + delta));
                    zoom.Content = Viewer.Zoom + "%";
                    RestoreRatio(ratio);
                }
                finally { muteScroll = false; }
                reader.LayoutChanged();
            }

            private void UpdateProgress()
            {
                percent.Text = CanScroll ? Ratio.ToString("0%") : "";
                percent.ToolTip = "阅读进度";
            }

            private void RestoreRatio(double ratio)
            {
                // WPF defers ScrollToVerticalOffset until the next layout pass.
                // Finish it before the second pane reads the driver's progress.
                Viewer.UpdateLayout();
                pendingScroll = null;
                Follow(ratio);
                if (pendingScroll.HasValue) Scroller.UpdateLayout();
                pendingScroll = null;
                UpdateProgress();
            }

            internal void Follow(double ratio)
            {
                if (!CanScroll) return;
                double goal = Math.Max(0, Math.Min(1, ratio)) * Scroller.ScrollableHeight;
                if (!pendingScroll.HasValue && Math.Abs(goal - Scroller.VerticalOffset) < .5) return;
                pendingScroll = goal;
                Scroller.ScrollToVerticalOffset(goal);
            }

            private void Moved(object sender, ScrollChangedEventArgs e)
            {
                // Code boxes have their own nested ScrollViewer. Their movement must
                // neither drive the other document nor overwrite the reading progress.
                if (e.OriginalSource != Scroller || muteScroll) return;
                UpdateProgress();
                bool programmatic = pendingScroll.HasValue &&
                    Math.Abs(Scroller.VerticalOffset - Math.Min(pendingScroll.Value, Scroller.ScrollableHeight)) < 1;
                pendingScroll = null;
                if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) reader.LayoutChanged();
                else if (e.VerticalChange != 0 && !programmatic)
                {
                    reader.TakeFocus(this);
                    reader.Align(this);
                }
            }

            private void Chapters()
            {
                var result = Rendered;
                if (result == null || result.Headings.Count == 0) return;
                var names = new List<string>();
                foreach (var pair in result.Headings)
                    names.Add(new string('　', Math.Max(0, pair.Key.Level - 1)) + pair.Key.Text + "    ·    第 " + (pair.Key.SourceLine + 1) + " 行");
                reader.Pick(chapters, "筛选章节标题", names, delegate(int index)
                {
                    if (Rendered == result) Jump(result.Headings[index].Value);
                });
            }

            private void Link(LinkTarget target, bool newWindow)
            {
                if (target.Kind != LinkKind.Anchor) { Message("只读窗口仅支持本文内跳转"); return; }
                TextElement element;
                string key = target.Fragment ?? "";
                if (Rendered.Anchors.TryGetValue(key, out element) ||
                    Rendered.Anchors.TryGetValue(Markdown.TextUtil.Slugify(key), out element)) Jump(element);
                else Message("本文中未找到目标");
            }

            internal void Jump(TextElement target)
            {
                reader.TakeFocus(this);
                pendingScroll = null;
                Viewer.Focus();
                PreviewScrolling.ScrollToTop(Scroller, target, 16 * Viewer.Zoom / 100);
                reader.Align(this);
            }
        }
    }
}
