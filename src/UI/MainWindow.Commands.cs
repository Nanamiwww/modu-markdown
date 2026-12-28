using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Platform;
using CodexMarkdownReader.Rendering;
using Microsoft.Win32;
using MarkdownDocument = CodexMarkdownReader.Markdown.MarkdownDocument;
using MarkdownParser = CodexMarkdownReader.Markdown.MarkdownParser;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private bool defaultAppPromptShown;

        // ------------------------------------------------------------------ keyboard & mouse

        private void WindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            ModifierKeys modifiers = Keyboard.Modifiers;
            if (OwnsComposition(e.Key,modifiers)) return;
            Key key = RealKey(e);
            if (!settings.Shortcuts.Map(ref key, ref modifiers)) { e.Handled = true; return; }
            bool ctrl = (modifiers & ModifierKeys.Control) != 0;
            bool shift = (modifiers & ModifierKeys.Shift) != 0;
            bool alt = (modifiers & ModifierKeys.Alt) != 0;
            if (startPage.Visibility == Visibility.Visible && ctrl && !alt &&
                (key == Key.S || key == Key.P || key == Key.E || key == Key.H))
            { e.Handled = true; return; }
            if (ctrl && alt && !shift && (key==Key.D || key==Key.I || key==Key.V))
            {
                if (key==Key.V) ShowVersionHistory();
                else if (key==Key.D) ShowParallelReading();
                else if (startPage.Visibility!=Visibility.Visible) ShowResearchIndex();
                e.Handled=true;
                return;
            }
            if (HandleTabCommand(key, ctrl, shift, alt)) { e.Handled = true; return; }
            if (key == Key.F10 && !shift && !ctrl && !alt) { ShowMainMenu(moreButton); e.Handled = true; return; }

            if (alt && !ctrl && !shift && (key == Key.Left || key == Key.Right))
            {
                if (key == Key.Left) NavigateBack(); else NavigateForward();
                e.Handled = true;
                return;
            }
            if (!ctrl && !alt)
            {
                switch (key)
                {
                    case Key.Tab:
                        if (source.IsKeyboardFocusWithin && IndentSelection(shift)) e.Handled = true;
                        return;
                    case Key.Enter:
                        if (!shift && source.IsKeyboardFocusWithin && ContinueList()) e.Handled = true;
                        return;
                    case Key.F6: CycleFocus(shift); e.Handled = true; return;
                    case Key.F3: StepFind(shift ? -1 : 1); e.Handled = true; return;
                    case Key.F5: ReloadFromDisk(); e.Handled = true; return;
                    case Key.Escape:
                        if (findBar.Visibility == Visibility.Visible) { CloseFindBar(); e.Handled = true; }
                        return;
                }
                return;
            }
            if (!ctrl || alt) return;
            if (shift && (key==Key.D0 || key==Key.D1 || key==Key.D2 || key==Key.D3 ||
                key==Key.NumPad0 || key==Key.NumPad1 || key==Key.NumPad2 || key==Key.NumPad3)) return;
            switch (key)
            {
                case Key.N:
                    if (shift) ReaderApp.OpenInNewWindow(null, null); else NewTab();
                    break;
                case Key.O:
                    if (shift) ToggleSidebar();
                    else OpenWithDialog();
                    break;
                case Key.S: SaveDocument(shift); break;
                case Key.F: if (shift) return; OpenFindBar(); break;
                case Key.H: if (shift) return; OpenReplace(); break;
                case Key.B: case Key.I: case Key.K:
                    if (shift || !source.IsKeyboardFocusWithin) return;
                    if (key == Key.K) WrapSelection("[", "](https://)");
                    else WrapSelection(key == Key.B ? "**" : "*", key == Key.B ? "**" : "*");
                    break;
                case Key.P: PrintDocument(); break;
                case Key.E:
                    if (!shift) return;
                    ExportHtml();
                    break;
                case Key.W: if (shift) return; CloseTab(); break;
                case Key.L:
                    if (!shift) return;
                    CycleTheme();
                    break;
                case Key.D1:
                case Key.NumPad1: SetViewMode(ViewMode.Source); break;
                case Key.D2:
                case Key.NumPad2: SetViewMode(ViewMode.Split); break;
                case Key.D4:
                case Key.NumPad4: ShowVisualEditor(); break;
                case Key.D3:
                case Key.NumPad3: SetViewMode(ViewMode.Preview); break;
                case Key.OemPlus:
                case Key.Add: StepZoom(1); break;
                case Key.OemMinus:
                case Key.Subtract: StepZoom(-1); break;
                case Key.D0:
                case Key.NumPad0: SetZoom(100); break;
                default: return;
            }
            e.Handled = true;
        }

        internal static bool OwnsComposition(Key key, ModifierKeys modifiers)
        {
            // Leave the conversion, candidate navigation and confirmation keys to the IME.
            return key==Key.ImeProcessed && (modifiers & (ModifierKeys.Control|ModifierKeys.Alt))==0;
        }

        /// <summary>With a Chinese IME active, WPF reports many keys as ImeProcessed; unwrap them.</summary>
        internal static Key RealKey(KeyEventArgs e)
        {
            if (e.Key == Key.System) return e.SystemKey;
            if (e.Key == Key.ImeProcessed) return e.ImeProcessedKey;
            return e.Key;
        }

        private void WindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.XButton1) { NavigateBack(); e.Handled = true; return; }
            if (e.ChangedButton == MouseButton.XButton2) { NavigateForward(); e.Handled = true; return; }
            if (previewPanel.IsMouseOver) lastFocusWasPreview = true;
            else if (sourcePanel.IsMouseOver) lastFocusWasPreview = false;
        }

        private void WindowPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            StepZoom(e.Delta > 0 ? 1 : -1);
            e.Handled = true;
        }

        private void CycleTheme()
        {
            ThemeMode next = settings.Theme == ThemeMode.System ? ThemeMode.Light : settings.Theme == ThemeMode.Light ? ThemeMode.Dark : ThemeMode.System;
            ReaderApp.SetTheme(next);
            SetStatus(next == ThemeMode.System ? "主题：跟随系统" : next == ThemeMode.Light ? "主题：浅色" : "主题：深色", true);
        }

        // ------------------------------------------------------------------ menus

        private static MenuItem Item(string header, string gesture, Action action)
        {
            MenuItem item = new MenuItem();
            item.Header = header;
            if (!String.IsNullOrEmpty(gesture)) item.InputGestureText = ReaderApp.Settings.Shortcuts.Display(gesture);
            if (action != null) item.Click += delegate { action(); };
            return item;
        }

        private static MenuItem CheckItem(string header, string gesture, bool isChecked, Action action)
        {
            MenuItem item = Item(header, gesture, action);
            item.IsChecked = isChecked;
            return item;
        }

        private static FrameworkElement MenuIcon(string data)
        {
            FrameworkElement icon = Icons.Create(data, 16);
            icon.SetResourceReference(TextElement.ForegroundProperty, "Muted");
            return icon;
        }

        private void ShowMenu(ContextMenu menu, UIElement anchor, PlacementMode placement)
        {
            menu.PlacementTarget = anchor;
            menu.Placement = placement;
            menu.IsOpen = true;
        }

        private void ShowMainMenu(Button anchor)
        {
            ContextMenu menu = new ContextMenu();
            MenuItem newItem = Item("新建", "Ctrl+N", NewTab);
            newItem.Icon = MenuIcon(Icons.NewDocument);
            menu.Items.Add(newItem);
            MenuItem newWindow = Item("新建窗口", "Ctrl+Shift+N", delegate { ReaderApp.OpenInNewWindow(null, null); });
            newWindow.Icon = MenuIcon(Icons.Window);
            menu.Items.Add(newWindow);
            MenuItem open = Item("打开…", "Ctrl+O", OpenWithDialog);
            open.Icon = MenuIcon(Icons.Folder);
            menu.Items.Add(open);
            MenuItem recent = Item("最近打开", null, null);
            recent.Icon = MenuIcon(Icons.Clock);
            int count = 0;
            foreach (string path in settings.RecentFiles)
            {
                if (count++ >= 10) break;
                string target = path;
                MenuItem entry = Item(SafeFileName(path).Replace("_", "__"), null, delegate { OpenRecent(target, false); });
                entry.ToolTip = path;
                entry.IsEnabled = SafeExists(path);
                recent.Items.Add(entry);
            }
            if (recent.Items.Count == 0) { MenuItem none = Item("（暂无）", null, null); none.IsEnabled = false; recent.Items.Add(none); }
            else
            {
                recent.Items.Add(new Separator());
                recent.Items.Add(Item("显示全部…", null, delegate { ShowSidebarTab(SidebarTab.Recent); }));
            }
            menu.Items.Add(recent);
            menu.Items.Add(TabMenu());
            menu.Items.Add(new Separator());

            int firstDocumentAction=menu.Items.Count;
            MenuItem save = Item("保存", "Ctrl+S", delegate { SaveDocument(false); });
            save.Icon = MenuIcon(Icons.Save);
            menu.Items.Add(save);
            menu.Items.Add(Item("另存为…", "Ctrl+Shift+S", delegate { SaveDocument(true); }));
            menu.Items.Add(Item("版本历史与备份…","Ctrl+Alt+V",ShowVersionHistory));
            menu.Items.Add(Item("新建快照…",null,ShowSnapshot));
            menu.Items.Add(Item("插图、表格与公式索引…","Ctrl+Alt+I",ShowResearchIndex));
            MenuItem export = Item("导出为 HTML…", "Ctrl+Shift+E", ExportHtml);
            export.Icon = MenuIcon(Icons.Export);
            menu.Items.Add(export);
            menu.Items.Add(Item("页面预览与导出 PDF…","Ctrl+Shift+P", ExportPdf));
            menu.Items.Add(Item("打包离线网页与附件…", null, ExportBundle));
            MenuItem print = Item("打印 / 导出 PDF…", "Ctrl+P", PrintDocument);
            print.Icon = MenuIcon(Icons.Print);
            menu.Items.Add(print);
            if (startPage.Visibility == Visibility.Visible)
            {
                for(int i=firstDocumentAction;i<menu.Items.Count;i++)
                {
                    var command = menu.Items[i] as MenuItem;
                    if(command != null && command.InputGestureText != "Ctrl+Alt+V") command.IsEnabled=false;
                }
            }
            menu.Items.Add(Item("批量导出与合并…", null, ShowBatchPublishing));
            menu.Items.Add(new Separator());

            var replace = Item("查找与替换…", "Ctrl+H", OpenReplace);
            replace.IsEnabled = startPage.Visibility!=Visibility.Visible;
            menu.Items.Add(replace);
            menu.Items.Add(Item("可视编辑…", "Ctrl+4", ShowVisualEditor));
            menu.Items.Add(SourceAssistMenu());
            menu.Items.Add(LibraryMenu());
            menu.Items.Add(ReviewMenu());
            menu.Items.Add(ScienceMenu());
            menu.Items.Add(ReadingMenu());
            MenuItem view = Item("视图", null, null);
            view.Icon = MenuIcon(Icons.Split);
            view.Items.Add(CheckItem("源码", "Ctrl+1", viewMode == ViewMode.Source, delegate { SetViewMode(ViewMode.Source); }));
            view.Items.Add(CheckItem("分栏", "Ctrl+2", viewMode == ViewMode.Split, delegate { SetViewMode(ViewMode.Split); }));
            view.Items.Add(CheckItem("预览", "Ctrl+3", viewMode == ViewMode.Preview, delegate { SetViewMode(ViewMode.Preview); }));
            view.Items.Add(new Separator());
            view.Items.Add(CheckItem("侧栏", "Ctrl+Shift+O", settings.SidebarVisible, ToggleSidebar));
            view.Items.Add(CheckItem("显示源码行号", null, settings.LineNumbers, delegate { settings.LineNumbers = !settings.LineNumbers; ApplySourceOptions(); SharedSettingsChanged(); }));
            view.Items.Add(CheckItem("源码自动换行", null, settings.WrapSource, delegate
            {
                settings.WrapSource = !settings.WrapSource;
                ApplySourceOptions();
                SharedSettingsChanged();
            }));
            view.Items.Add(CheckItem("同步滚动", null, settings.SyncScroll, delegate { settings.SyncScroll = !settings.SyncScroll; settings.Save(); SetStatus(settings.SyncScroll ? "同步滚动已开启" : "同步滚动已关闭", true); }));
            view.Items.Add(new Separator());
            view.Items.Add(Item("放大", "Ctrl+=", delegate { StepZoom(1); }));
            view.Items.Add(Item("缩小", "Ctrl+-", delegate { StepZoom(-1); }));
            view.Items.Add(Item("实际大小", "Ctrl+0", delegate { SetZoom(100); }));
            menu.Items.Add(view);

            MenuItem width = Item("阅读宽度", null, null);
            width.Icon = MenuIcon(Icons.Outline);
            width.Items.Add(CheckItem("窄（720 像素）", null, settings.ReadingWidth == 720, delegate { SetReadingWidth(720); }));
            width.Items.Add(CheckItem("适中（860 像素）", null, settings.ReadingWidth == 860, delegate { SetReadingWidth(860); }));
            width.Items.Add(CheckItem("宽（1040 像素）", null, settings.ReadingWidth == 1040, delegate { SetReadingWidth(1040); }));
            width.Items.Add(CheckItem("铺满窗口", null, settings.ReadingWidth == 0, delegate { SetReadingWidth(0); }));
            menu.Items.Add(width);

            MenuItem theme = Item("主题", null, null);
            theme.Icon = MenuIcon(Icons.Sun);
            theme.Items.Add(CheckItem("跟随系统", null, settings.Theme == ThemeMode.System, delegate { ReaderApp.SetTheme(ThemeMode.System); }));
            theme.Items.Add(CheckItem("浅色", null, settings.Theme == ThemeMode.Light, delegate { ReaderApp.SetTheme(ThemeMode.Light); }));
            theme.Items.Add(CheckItem("深色", null, settings.Theme == ThemeMode.Dark, delegate { ReaderApp.SetTheme(ThemeMode.Dark); }));
            theme.Items.Add(new Separator());
            MenuItem cycle = Item("循环切换", "Ctrl+Shift+L", CycleTheme);
            theme.Items.Add(cycle);
            menu.Items.Add(theme);
            menu.Items.Add(new Separator());

            menu.Items.Add(CheckItem("启动时打开上次的文件", null, settings.OpenLastFileOnStartup, delegate { settings.OpenLastFileOnStartup = !settings.OpenLastFileOnStartup; settings.Save(); }));
            menu.Items.Add(Item("数据存储与临时会话…", null, ShowStorage));
            menu.Items.Add(Item("设置 Markdown 默认应用…", null, OpenDefaultAppsSettings));
            if (!AppSettings.PrivateSession && settings.SuppressDefaultAppReminder)
                menu.Items.Add(Item("恢复默认应用提醒", null, delegate
                {
                    settings.SuppressDefaultAppReminder = false;
                    settings.Save();
                    SetStatus("已恢复提醒。下次启动时会检查 .md 的默认打开方式。", true);
                }));
            menu.Items.Add(Item("取消当前程序的注册…", null, delegate
            {
                if (ThemedDialog.Show(Host, "取消当前程序的注册？", "将移除当前这份墨读的打开方式。文件和草稿会保留。", DialogIcon.Question,
                    new string[] { "取消注册", "返回" }, 1, 1) != 0) return;
                string message;
                bool ok = DefaultAppIntegration.Unregister(out message);
                if (ok) { settings.SuppressDefaultAppReminder = true; settings.Save(); }
                ThemedDialog.Inform(Host, "默认应用", message, ok ? DialogIcon.Info : DialogIcon.Warning);
            }));
            MenuItem keys = Item("快捷键一览", null, ShowShortcuts);
            keys.Icon = MenuIcon(Icons.Keyboard);
            menu.Items.Add(keys);
            menu.Items.Add(Item("个性化与快捷键…", null, ShowPersonalization));
            menu.Items.Add(Item("检查更新与自动升级…", null, ShowUpdates));
            menu.Items.Add(Item("关于墨读", null, ShowAbout));
            ShowMenu(menu, anchor, PlacementMode.Bottom);
        }

        private void ShowFileMenu()
        {
            ContextMenu menu = new ContextMenu();
            bool hasPath = !String.IsNullOrEmpty(currentPath);
            MenuItem copy = Item("复制完整路径", null, delegate { try { Clipboard.SetText(currentPath); SetStatus("已复制路径", true); } catch { } });
            copy.IsEnabled = hasPath;
            copy.Icon = MenuIcon(Icons.Copy);
            menu.Items.Add(copy);
            MenuItem reveal = Item("在资源管理器中显示", null, delegate { RevealInExplorer(currentPath); });
            reveal.IsEnabled = hasPath && SafeExists(currentPath);
            reveal.Icon = MenuIcon(Icons.Folder);
            menu.Items.Add(reveal);
            MenuItem reload = Item("从磁盘重新载入", "F5", ReloadFromDisk);
            reload.IsEnabled = hasPath;
            reload.Icon = MenuIcon(Icons.Reload);
            menu.Items.Add(reload);
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("另存为…", "Ctrl+Shift+S", delegate { SaveDocument(true); }));
            menu.Items.Add(Item("版本历史与备份…","Ctrl+Alt+V",ShowVersionHistory));
            menu.Items.Add(Item("新建快照…",null,ShowSnapshot));
            menu.Items.Add(Item("插图、表格与公式索引…","Ctrl+Alt+I",ShowResearchIndex));
            MenuItem window = Item("在新窗口中打开", null, delegate { ReaderApp.OpenInNewWindow(currentPath, null); });
            window.IsEnabled = hasPath && SafeExists(currentPath) && !IsDirty;
            menu.Items.Add(window);
            ShowMenu(menu, fileNameButton, PlacementMode.Bottom);
        }

        private void ShowEncodingMenu()
        {
            ContextMenu menu = new ContextMenu();
            MenuItem header = Item("保存时使用的编码", null, null);
            header.IsEnabled = false;
            menu.Items.Add(header);
            menu.Items.Add(CheckItem("UTF-8", null, format.CodePage == 65001 && !format.Bom, delegate { SetSaveEncoding(65001, false); }));
            menu.Items.Add(CheckItem("UTF-8（带 BOM）", null, format.CodePage == 65001 && format.Bom, delegate { SetSaveEncoding(65001, true); }));
            menu.Items.Add(CheckItem("GBK（简体中文 ANSI）", null, format.CodePage == 936, delegate { SetSaveEncoding(936, false); }));
            menu.Items.Add(CheckItem("GB18030", null, format.CodePage == 54936, delegate { SetSaveEncoding(54936, false); }));
            foreach (int cp in new int[] { 1201, 12000, 12001 })
            {
                int code = cp;
                menu.Items.Add(CheckItem(new TextFormat { CodePage = code }.EncodingLabel, null, format.CodePage == code, delegate { SetSaveEncoding(code, true); }));
            }
            menu.Items.Add(CheckItem("UTF-16 LE", null, format.CodePage == 1200, delegate { SetSaveEncoding(1200, true); }));
            menu.Items.Add(new Separator());
            MenuItem endings = Item("换行符", null, null);
            endings.Items.Add(CheckItem("CRLF（Windows）", null, format.LineEnding == LineEnding.CrLf, delegate { SetLineEnding(LineEnding.CrLf); }));
            endings.Items.Add(CheckItem("LF（Linux / macOS）", null, format.LineEnding == LineEnding.Lf, delegate { SetLineEnding(LineEnding.Lf); }));
            menu.Items.Add(endings);
            MenuItem reopen = Item("用其他编码重新打开", null, null);
            reopen.IsEnabled = !String.IsNullOrEmpty(currentPath);
            reopen.Items.Add(Item("UTF-8", null, delegate { ReopenWithEncoding(65001); }));
            reopen.Items.Add(Item("GBK", null, delegate { ReopenWithEncoding(936); }));
            reopen.Items.Add(Item("GB18030", null, delegate { ReopenWithEncoding(54936); }));
            reopen.Items.Add(Item("Big5（繁体中文）", null, delegate { ReopenWithEncoding(950); }));
            foreach (int cp in new int[] { 1201, 12000, 12001, 932, 1252 })
            {
                int code = cp;
                reopen.Items.Add(Item(new TextFormat { CodePage = code }.EncodingLabel, null, delegate { ReopenWithEncoding(code); }));
            }
            reopen.Items.Add(Item("UTF-16 LE", null, delegate { ReopenWithEncoding(1200); }));
            menu.Items.Add(reopen);
            ShowMenu(menu, encodingButton, PlacementMode.Top);
        }

        private void ShowShortcuts()
        {
            string[,] rows =
            {
                { "打开 / 保存 / 另存为", "Ctrl+O / Ctrl+S / Ctrl+Shift+S" },
                { "新建 / 新建窗口", "Ctrl+N / Ctrl+Shift+N" },
                { "查找和替换", "Ctrl+H" },
                { "加粗 / 斜体 / 链接", "Ctrl+B / I / K" },
                { "多行缩进 / 减少缩进", "Tab / Shift+Tab" },
                { "查找 / 下一个 / 上一个", "Ctrl+F / F3 / Shift+F3" },
                { "源码 / 分栏 / 预览", "Ctrl+1 / Ctrl+2 / Ctrl+3" },
                { "显示或隐藏侧栏（大纲）", "Ctrl+Shift+O" },
                { "后退 / 前进", "Alt+← / Alt+→，鼠标侧键" },
                { "缩放", "Ctrl+滚轮，Ctrl+= / Ctrl+- / Ctrl+0" },
                { "切换主题", "Ctrl+Shift+L" },
                { "导出 HTML / 打印（含导出 PDF）", "Ctrl+Shift+E / Ctrl+P" },
                { "重新载入文件", "F5" },
                { "在各区域间切换焦点", "F6 / Shift+F6" },
                { "在新窗口打开 Markdown 链接", "Ctrl+单击" },
                { "新建 / 关闭标签页", "Ctrl+T / Ctrl+W" },
                { "切换标签页", "Ctrl+Tab / Ctrl+Shift+Tab" },
                { "上一标签页 / 下一标签页", "Ctrl+PageUp / Ctrl+PageDown" },
                { "打开文件夹 / 搜索资料库", "Ctrl+Alt+O / Ctrl+Shift+F" },
                { "并排阅读 / 图表与公式索引", "Ctrl+Alt+D / Ctrl+Alt+I" },
                { "版本历史与备份", "Ctrl+Alt+V" },
                { "源码智能补全", "Ctrl+J" },
                { "可视编辑", "Ctrl+4" },
                { "添加书签 / 批注", "Ctrl+F2 / Ctrl+Alt+M" },
                { "上一条 / 下一条标记", "Shift+F2 / F2" },
                { "上一处 / 下一处变更", "Shift+F7 / F7" },
                { "并排对比", "Ctrl+Shift+F7" },
                { "页面预览并导出 PDF", "Ctrl+Shift+P" },
                { "沉浸阅读", "F11" },
                { "关闭窗口", "Alt+F4" }
            };
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock label = new TextBlock();
                label.Text = rows[i, 0];
                label.Margin = new Thickness(0, 3, 16, 3);
                Grid.SetRow(label, i);
                grid.Children.Add(label);
                TextBlock keys = new TextBlock();
                keys.Text = String.Join(" / ", Array.ConvertAll(rows[i, 1].Split(new[] { " / " }, StringSplitOptions.None), settings.Shortcuts.Display));
                keys.Margin = new Thickness(0, 3, 0, 3);
                keys.FontFamily = ReaderTypography.Code;
                keys.FontSize = 12;
                keys.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                Grid.SetRow(keys, i);
                Grid.SetColumn(keys, 1);
                grid.Children.Add(keys);
            }
            ThemedDialog dialog = new ThemedDialog(Host, "快捷键", "快捷键一览", null, null, DialogIcon.None, new string[] { "关闭" }, 0, 0, null, new ScrollViewer { Content=grid, MaxHeight=Math.Min(600,DesktopLayout.WorkArea(Host).Height*.62), VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            dialog.Width = 585;
            dialog.ShowDialog();
        }

        private void ShowAbout()
        {
            string exe = "";
            try { exe = System.Reflection.Assembly.GetEntryAssembly().Location; } catch { }
            ThemedDialog.Show(Host, "墨读 Markdown " + ReaderApp.Version,
                "默认离线的 Windows Markdown 阅读与编辑器。手动检查或开启自动升级后访问 GitHub。文档脚本不执行，远程图片不自动加载。\n\n设置与草稿保存在：" + AppSettings.DataDirectory,
                exe, DialogIcon.Info, new string[] { "确定" }, 0, 0);
        }

        // ------------------------------------------------------------------ default app

        private void CheckDefaultAppReminder()
        {
            if (windowClosed || defaultAppPromptShown || settings.SuppressDefaultAppReminder || AppSettings.PrivateSession) return;
            if (DefaultAppIntegration.GetMarkdownDefaultState() != DefaultAssociationState.NotDefault) return;
            defaultAppPromptShown = true;
            ThemedDialog dialog = new ThemedDialog(Host, "默认应用", "将墨读设为 Markdown 默认应用？",
                "当前这份墨读还不是 .md 文件的默认应用。若刚升级或移动过程序，原来的打开方式可能已失效。\n\n继续后，请在 Windows“默认应用”中选择 .md，再选择“墨读 Markdown”并确认。",
                null, DialogIcon.Question, new string[] { "打开默认应用设置", "暂不" }, 0, 1, "不再提醒", null);
            dialog.ShowDialog();
            if (dialog.IsChecked)
            {
                settings.SuppressDefaultAppReminder = true;
                settings.Save();
            }
            if (dialog.Result == 0) OpenDefaultAppsSettings();
        }

        private void ShowStorage()
        {
            string mode = AppSettings.PrivateSession ? "临时会话，不写入最近文件、设置和草稿。" :
                "设置、阅读记录、草稿及批注保存在下方目录。versions 中的正文备份未加密，清除最近记录不会删除这些备份。可按 " + settings.Shortcuts.Display("Ctrl+Alt+V") + " 管理。\n" + AppSettings.DataDirectory +
                "\n\n默认使用本机数据。在程序目录放置 portable.flag，或以 --portable 启动，即可使用旁边的 data 文件夹。也可用 --data-dir 指定位置。不同目录中的草稿独立保留。";
            mode += "\n\n临时会话不会写入自动草稿或历史。关闭前请保存文件。";
            int answer = ThemedDialog.Show(Host, "数据存储", mode, DialogIcon.Info,
                new string[] { "新开临时会话", "清除最近记录", "关闭" }, 2, 2);
            if (answer == 0)
            {
                try { Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetEntryAssembly().Location, "--private") { UseShellExecute = false }); }
                catch (Exception ex) { SetStatus(ex.Message, true); }
            }
            if (answer == 1)
            {
                int clear = ThemedDialog.Show(Host, "清除哪些最近记录？",
                    "将清除最近文件、上次打开路径和上次会话。可同时清空最近资料库。收藏、批注、文档、草稿和未加密的版本备份都会保留。",
                    DialogIcon.Question, new string[] { "仅最近文件", "包括最近资料库", "取消" }, 2, 2);
                if (clear != 0 && clear != 1) return;
                if (clear == 1 && !ClearLibraryHistory()) return;
                settings.SessionTabs = "";
                settings.ClearRecent();
                settings.LastFile = settings.LastDirectory = "";
                settings.Save();
                ReaderApp.NotifyRecentChanged();
            }
        }

        private void OpenDefaultAppsSettings()
        {
            if (DefaultAppIntegration.IsTemporaryInstallation() && ThemedDialog.Show(Host, "程序位置可能改变",
                "建议把墨读移到固定文件夹后再注册。移动后需重新设置默认应用。", DialogIcon.Warning, new string[] { "继续", "取消" }, 1, 1) != 0) return;
            string error;
            if (!DefaultAppIntegration.RegisterAndOpenSettings(out error))
                ThemedDialog.Inform(Host, "无法打开默认应用设置", error, DialogIcon.Warning);
        }

        // ------------------------------------------------------------------ export & print

        private string DocumentTitle(MarkdownDocument markdown)
        {
            string heading = markdown == null ? null : markdown.FirstHeadingText();
            if (!String.IsNullOrWhiteSpace(heading)) return heading;
            return String.IsNullOrEmpty(currentPath) ? "未命名" : Path.GetFileNameWithoutExtension(currentPath);
        }

        private void ExportHtml()
        {
            if (startPage.Visibility == Visibility.Visible) return;
            reviewModalDepth++;
            try { PublishHtml(); } finally { reviewModalDepth--; ResumeExternalCheck(); }
        }

        private void PublishHtml()
        {
            MarkdownDocument markdown = MarkdownParser.Parse(source.Text);
            string target = null;
            try
            {
                var destination = PublicationPath(Host, "导出为 HTML", "html");
                if (destination==null) return;
                target = destination.Destination;
                Host.Cursor = Cursors.Wait;
                HtmlExporter exporter = SaveHtml(markdown, target, null, destination);
                if (exporter == null) return;
                List<InfoAction> actions = new List<InfoAction>();
                if (exporter.AttachmentCount > 0)
                    actions.Add(new InfoAction("附件清单", delegate { ShowExportAttachments(exporter); }));
                if (exporter.WrittenHash!=null) actions.Add(new InfoAction("打开", delegate
                {
                    try
                    {
                        var info=new FileInfo(target);
                        if (!LinkPolicy.IsOrdinaryPath(target) || !info.Exists)
                            throw new IOException("请在资源管理器中核对文件位置。");
                        long size=info.Length;
                        string digest;
                        if (size<=1048576) digest=FileRevision.Fingerprint(target,size);
                        else using (var worker=new PublicationWorker())
                            digest=worker.Run(Host,"核对导出的网页",p=>FileRevision.FingerprintChecked(target,size,
                                n=>p.Report(n/(double)size,"核对内容")));
                        if (digest!=exporter.WrittenHash || !LinkPolicy.IsOrdinaryPath(target))
                            throw new IOException("网页内容已改变。请在资源管理器中核对。");
                        Process.Start(new ProcessStartInfo { FileName=target, UseShellExecute=true });
                        HideInfoBar();
                    }
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex) { ThemedDialog.Inform(Host,"无法打开网页",ex.Message,DialogIcon.Warning); }
                }));
                actions.Add(new InfoAction("在资源管理器中显示", delegate { RevealInExplorer(target); HideInfoBar(); }));
                ShowInfoBar(exporter.RemoteImageCount + exporter.MissingImageCount + exporter.FormulaFallbackCount + exporter.MissingCitationCount > 0 ? DialogIcon.Warning : DialogIcon.Info,
                    ExportSummary(target, exporter), actions.ToArray());
            }
            catch (OperationCanceledException) { ShowInfoBar(DialogIcon.Info, "已取消导出，原文件保留。"); }
            catch (Exception ex)
            {
                ThemedDialog.Show(Host, "导出失败", ex.Message, target, DialogIcon.Warning, new string[] { "确定" }, 0, 0);
            }
            finally { Host.Cursor = null; }
        }

        private void ShowExportAttachments(HtmlExporter exporter)
        {
            TextBox paths = new TextBox();
            paths.IsReadOnly = true;
            paths.MaxHeight = 260;
            paths.TextWrapping = TextWrapping.Wrap;
            paths.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            paths.Text = String.Join(Environment.NewLine, new List<string>(exporter.Attachments).ToArray());
            new ThemedDialog(Host, "附件清单", "请按左侧位置放置附件，再与 HTML 一起发送",
                "左侧相对于导出的 HTML，右侧是本机来源。导出时不会复制附件；这份清单仅在本机显示。", null, DialogIcon.Info,
                new string[] { "关闭" }, 0, 0, null, paths).ShowDialog();
        }

        /// <summary>Says exactly what ended up in the exported file, so "send it on its own" is only promised when it is true.</summary>
        internal static string ExportSummary(string target, HtmlExporter exporter)
        {
            string name = Path.GetFileName(target);
            int remote = exporter.RemoteImageCount, missing = exporter.MissingImageCount;
            List<string> notes = new List<string>();
            if (!String.IsNullOrEmpty(exporter.FormulaSummary)) notes.Add(exporter.FormulaSummary);
            if (exporter.ReferenceCount>0) notes.Add("参考文献 " + exporter.ReferenceCount + " 条");
            if (exporter.MissingCitationCount>0) notes.Add(exporter.MissingCitationCount + " 个文献键未找到");
            if (remote == 0 && missing == 0 && exporter.AttachmentCount == 0 && exporter.SavedResources == 0 && exporter.FormulaFallbackCount == 0 && exporter.MissingCitationCount == 0)
                return "已导出 HTML：" + name + "（" + (notes.Count == 0 ? "" : String.Join("，", notes.ToArray()) + "，") + "可单独发送）";
            if (exporter.SavedResources > 0) notes.Add("请一并发送 " + exporter.ResourceDirectory + " 图片文件夹（" + exporter.SavedResources + " 张图片）");
            if (exporter.AttachmentCount > 0) notes.Add(exporter.AttachmentCount.ToString(CultureInfo.InvariantCulture) + " 个本地附件需随 HTML 发送，详见附件清单");
            if (remote > 0) notes.Add(remote.ToString(CultureInfo.InvariantCulture) + " 张网络图片未内嵌，以链接形式保留");
            if (missing > 0) notes.Add(missing.ToString(CultureInfo.InvariantCulture) + " 张图片找不到或无法内嵌");
            return "已导出 HTML：" + name + "。注意：" + String.Join("，", notes.ToArray()) + "。";
        }

        private void PrintDocument()
        {
            if (startPage.Visibility == Visibility.Visible) return;
            reviewModalDepth++;
            try { PrintActiveDocument(); } finally { reviewModalDepth--; ResumeExternalCheck(); }
        }

        private void PrintActiveDocument()
        {
            MarkdownDocument markdown = MarkdownParser.Parse(source.Text);
            PrintDialog dialog = new PrintDialog();
            dialog.UserPageRangeEnabled = false;
            if (dialog.ShowDialog() != true) return;
            try
            {
                Host.Cursor = Cursors.Wait;
                PreviewRenderOptions options = new PreviewRenderOptions();
                options.Palette = Palette.Create(false);
                options.PrintMode = true;
                options.Bibliography = CurrentBibliography;
                options.PrintWidth = Math.Max(1, dialog.PrintableAreaWidth - Math.Min(144, dialog.PrintableAreaWidth * 0.18) - 2);
                options.PrintHeight = Math.Max(1, dialog.PrintableAreaHeight - 160);
                options.BaseDirectory = String.IsNullOrEmpty(currentPath) ? null : Path.GetDirectoryName(currentPath);
                options.Images = ReaderApp.Images;
                options.FontSize = 13.5;
                var localPictures=PublicationImages(markdown);
                var external=localPictures.FindAll(x=>!x.Inside);
                bool includeOutside=false;
                if (external.Count>0)
                {
                    Host.Cursor=null;
                    int choice=ThemedDialog.Show(Host, "检查打印内容", "有 "+external.Count+" 张图片位于文档目录之外。",
                        String.Join(Environment.NewLine,external.ConvertAll(x=>x.Path)),DialogIcon.Warning,
                        new[] { "跳过这些图片","包括这些图片","取消" },0,2);
                    if (choice<0 || choice>1) return;
                    includeOutside=choice==1;
                    Host.Cursor=Cursors.Wait;
                }
                options.ApprovePrintImage=ApprovePictures(localPictures,includeOutside);
                options.Images=new ImageCache {VerifyDecode=options.ApprovePrintImage};
                RenderResult result = new FlowDocumentRenderer(options).Render(markdown);
                if (result.Citations!=null && result.Citations.Missing.Count>0 &&
                    ThemedDialog.Show(Host,"有未找到的引用",result.Citations.Missing.Count+" 个引用键未找到，将按原文打印。",
                        DialogIcon.Warning,new[] {"继续打印","取消"},1,1)!=0) return;
                if (result.OversizeEquations > 0 && ThemedDialog.Show(Host, "公式将缩小打印",
                    result.OversizeEquations + " 个公式超过可用页面。可以选择横向纸张或将公式分行后再打印。", DialogIcon.Warning,
                    new string[] { "继续打印", "取消" }, 1, 1) != 0) return;
                FlowDocument document = result.Document;
                double width = dialog.PrintableAreaWidth;
                double height = dialog.PrintableAreaHeight;
                document.PageWidth = width;
                document.PageHeight = height;
                document.PagePadding = new Thickness(Math.Min(72, width * 0.09), 64, Math.Min(72, width * 0.09), 64);
                document.ColumnGap = 0;
                document.ColumnWidth = width;
                document.Background = Brushes.White;
                IDocumentPaginatorSource paginator = document;
                dialog.PrintDocument(paginator.DocumentPaginator, DocumentTitle(markdown));
                SetStatus("已发送到打印机。选择“Microsoft Print to PDF”即可导出 PDF。", true);
            }
            catch (Exception ex)
            {
                ThemedDialog.Show(Host, "打印失败", ex.Message, DialogIcon.Warning, new string[] { "确定" }, 0, 0);
            }
            finally { Host.Cursor = null; }
        }

        // ------------------------------------------------------------------ drag & drop

        private int dragGeneration;

        private void WindowPreviewDragEnter(object sender, DragEventArgs e) { UpdateDragFeedback(e); }
        private void WindowPreviewDragOver(object sender, DragEventArgs e) { UpdateDragFeedback(e); }

        private void WindowPreviewDragLeave(object sender, DragEventArgs e)
        {
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            int token = ++dragGeneration;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(delegate
            {
                if (token == dragGeneration) dragOverlay.Visibility = Visibility.Collapsed;
            }));
            e.Handled = true;
        }

        private void UpdateDragFeedback(DragEventArgs e)
        {
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string path;
            bool valid = DragDropSupport.TryGetSupportedMarkdownFile(e.Data, false, out path) && (e.AllowedEffects & DragDropEffects.Copy) == DragDropEffects.Copy;
            dragGeneration++;
            e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
            dragOverlay.Visibility = valid ? Visibility.Visible : Visibility.Collapsed;
            if (valid)
            {
                int total = CountDroppedMarkdown(e.Data);
                dragOverlayDetail.Text = total > 1 ? Path.GetFileName(path) + " 等 " + total.ToString(CultureInfo.InvariantCulture) + " 个文件（分别在标签页打开）" : Path.GetFileName(path);
            }
            e.Handled = true;
        }

        private static List<string> DroppedMarkdownFiles(IDataObject data)
        {
            List<string> result = new List<string>();
            string[] files = null;
            try { files = data.GetData(DataFormats.FileDrop, true) as string[]; } catch { }
            if (files == null) return result;
            foreach (string file in files)
            {
                DataObject single = new DataObject(DataFormats.FileDrop, new string[] { file });
                string path;
                if (DragDropSupport.TryGetReadableMarkdownFile(single, out path)) result.Add(path);
            }
            return result;
        }

        private static int CountDroppedMarkdown(IDataObject data)
        {
            string[] files = null;
            try { files = data.GetData(DataFormats.FileDrop, true) as string[]; } catch { }
            if (files == null) return 0;
            int count = 0;
            foreach (string file in files) if (LinkPolicy.IsMarkdownPath(file)) count++;
            return count;
        }

        private void WindowPreviewDrop(object sender, DragEventArgs e)
        {
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            dragGeneration++;
            dragOverlay.Visibility = Visibility.Collapsed;
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            List<string> files = DroppedMarkdownFiles(e.Data);
            if (files.Count == 0) return;
            e.Effects = DragDropEffects.Copy;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (windowClosed) return;
                Host.Activate();
                foreach (var path in files) if (!OpenDocumentTab(path)) break;
            }));
        }

        private void HideDragOverlay()
        {
            dragGeneration++;
            if (dragOverlay != null) dragOverlay.Visibility = Visibility.Collapsed;
        }
    }
}
