using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CodexMarkdownReader.Rendering;
using Microsoft.Win32;

namespace CodexMarkdownReader.UI
{
    // The context menu and the standalone window share all transfer actions.
    // The window owns its drawing and zoom level, never the live preview element.
    internal sealed class FormulaDialog : Window
    {
        private readonly TextBlock feedback = new TextBlock();
        private readonly TextBlock zoomLabel = new TextBlock();
        private readonly Image picture = new Image();
        private readonly ScrollViewer viewport = new ScrollViewer();
        private int zoom = 200;
        private bool fitWidth;

        internal static void Open(Window owner, FormulaInfo info, Brush normalInk)
        {
            if (info == null) return;
            try { new FormulaDialog(owner, info, normalInk).ShowDialog(); }
            catch (Exception ex) { ThemedDialog.Inform(owner, "无法打开公式", ex.Message, DialogIcon.Warning); }
        }

        internal static ContextMenu CreateMenu(Window owner, FormulaInfo info, Brush normalInk, Action<string> notify,
            Action<DataObject> transfer = null, Func<FormulaFormat, string> choose = null)
        {
            var menu = new ContextMenu();
            var view = new MenuItem { Header = "放大与导出…" };
            AutomationProperties.SetAutomationId(view, "FormulaZoom");
            view.Click += delegate { Open(owner, info, normalInk); };
            menu.Items.Add(view);
            menu.Items.Add(new Separator());
            var actions = new Actions(owner, info, normalInk, notify, transfer, choose);
            foreach (bool save in new[] { false, true })
            {
                if (save) menu.Items.Add(new Separator());
                foreach (FormulaFormat format in actions.Formats(save))
                {
                    var item = new MenuItem { Header = Actions.Caption(format, save) };
                    actions.Wire(item, format, save);
                    menu.Items.Add(item);
                }
            }
            return menu;
        }

        internal FormulaDialog(Window owner, FormulaInfo info, Brush normalInk,
            Action<DataObject> transfer = null, Func<FormulaFormat, string> choose = null)
        {
            if (owner != null && owner.IsVisible) Owner = owner;
            Title = "公式查看与导出";
            ShowInTaskbar = false;
            WindowStartupLocation = Owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            Rect area = DesktopLayout.WorkArea(Owner);
            Width = Math.Min(820, area.Width * .94);
            Height = Math.Min(550, area.Height * .92);
            MinWidth = Math.Min(510, Width);
            MinHeight = Math.Min(390, Height);
            Language = ReaderTypography.Language;
            FontFamily = ReaderTypography.Interface;
            FontSize = 13.5;
            SetResourceReference(BackgroundProperty, "Surface");
            SetResourceReference(ForegroundProperty, "Text");

            var actions = new Actions(this, info, normalInk, Report, transfer, choose);
            var panel = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
            Content = panel;
            var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(toolbar, Dock.Top);
            panel.Children.Add(toolbar);
            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(controls, Dock.Right);
            toolbar.Children.Add(controls);
            var decrease = MakeButton("−", "GhostButton");
            var increase = MakeButton("+", "GhostButton");
            var fit = MakeButton("适应宽度", "TextButton");
            decrease.Click += delegate { SetZoom(zoom - 25); };
            increase.Click += delegate { SetZoom(zoom + 25); };
            fit.Click += delegate { FitWidth(); };
            var reset = MakeButton("", "GhostButton");
            reset.Content = zoomLabel;
            reset.Click += delegate { SetZoom(100); };
            decrease.ToolTip = "缩小（Ctrl+−）";
            increase.ToolTip = "放大（Ctrl++）";
            fit.ToolTip = "随窗口宽度调整（Ctrl+0）";
            reset.ToolTip = "恢复 100%（Ctrl+1）";
            AutomationProperties.SetName(reset, "恢复原始倍率");
            AutomationProperties.SetAutomationId(reset, "FormulaZoomReset");
            AutomationProperties.SetName(decrease, "缩小公式");
            AutomationProperties.SetName(increase, "放大公式");
            AutomationProperties.SetAutomationId(increase, "FormulaZoomIn");
            AutomationProperties.SetAutomationId(decrease, "FormulaZoomOut");
            AutomationProperties.SetAutomationId(fit, "FormulaFit");
            zoomLabel.VerticalAlignment = VerticalAlignment.Center;
            zoomLabel.TextAlignment = TextAlignment.Center;
            zoomLabel.MinWidth = 48;
            controls.Children.Add(decrease);
            controls.Children.Add(reset);
            controls.Children.Add(increase);
            controls.Children.Add(fit);
            var title = new TextBlock {
                Text = "第 " + (info.Line + 1) + " 行   ·   " + (info.Display ? "块级公式" : "行内公式") +
                    (String.IsNullOrWhiteSpace(info.Tag) ? "" : "    " + info.Tag),
                FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            toolbar.Children.Add(title);

            var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            panel.Children.Add(footer);
            var close = MakeButton("关闭", "GhostButton");
            close.IsCancel = true;
            DockPanel.SetDock(close, Dock.Right);
            footer.Children.Add(close);
            feedback.SetResourceReference(ForegroundProperty, "Muted");
            feedback.TextWrapping = TextWrapping.Wrap;
            feedback.VerticalAlignment = VerticalAlignment.Center;
            feedback.MaxHeight = 44;
            footer.Children.Add(feedback);
            AutomationProperties.SetAutomationId(feedback, "FormulaFeedback");
            Report(info.Diagnosis ?? actions.Export.UnavailableReason(FormulaFormat.Word) ??
                "Word 和 PowerPoint 可继续编辑公式。保留原排版请用 SVG 或透明 PNG。");

            foreach (bool save in new[] { true, false })
            {
                var bar = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
                DockPanel.SetDock(bar, Dock.Bottom);
                panel.Children.Add(bar);
                var group = new TextBlock { Text = save ? "导出" : "复制", Width = 50,
                    FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                group.SetResourceReference(ForegroundProperty, "Muted");
                bar.Children.Add(group);
                foreach (FormulaFormat format in actions.Formats(save))
                {
                    var button = MakeButton(Actions.ShortCaption(format, save), format == FormulaFormat.Word ? "PrimaryButton" : "TextButton");
                    AutomationProperties.SetName(button, Actions.Caption(format, save));
                    actions.Wire(button, format, save);
                    bar.Children.Add(button);
                }
            }
            var source = new TextBox {
                Text = actions.Export.UnavailableReason(FormulaFormat.Latex) ?? actions.Export.Latex,
                IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(9, 7, 9, 7), Height = 76,
                BorderThickness = new Thickness(0), FontFamily = ReaderTypography.Code
            };
            source.SetResourceReference(BackgroundProperty, "Surface2");
            source.SetResourceReference(ForegroundProperty, "Text");
            AutomationProperties.SetName(source, "LaTeX 源码（已过滤注释）");
            DockPanel.SetDock(source, Dock.Bottom);
            panel.Children.Add(source);
            panel.SizeChanged += delegate { source.Height = panel.ActualHeight < 390 ? 44 : 76; };

            viewport.Background = Brushes.White;
            viewport.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            viewport.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            viewport.HorizontalContentAlignment = HorizontalAlignment.Center;
            viewport.VerticalContentAlignment = VerticalAlignment.Center;
            viewport.SizeChanged += delegate { if (fitWidth) FitWidth(); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (picture.Source == null || (Keyboard.Modifiers != ModifierKeys.Control &&
                    !(e.Key == Key.OemPlus && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)))) return;
                switch (e.Key)
                {
                    case Key.Add: case Key.OemPlus: SetZoom(zoom + 25); break;
                    case Key.Subtract: case Key.OemMinus: SetZoom(zoom - 25); break;
                    case Key.D0: case Key.NumPad0: FitWidth(); break;
                    case Key.D1: case Key.NumPad1: SetZoom(100); break;
                    default: return;
                }
                e.Handled = true;
            };
            viewport.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                e.Handled = true;
                SetZoom(zoom + Math.Sign(e.Delta) * 25);
            };
            panel.Children.Add(viewport);
            try
            {
                picture.Source = new DrawingImage(actions.Export.Artwork());
                picture.Margin = new Thickness(14);
                picture.VerticalAlignment = VerticalAlignment.Center;
                picture.HorizontalAlignment = HorizontalAlignment.Center;
                AutomationProperties.SetName(picture, info.SharedText);
                AutomationProperties.SetAutomationId(picture, "FormulaArtwork");
                viewport.Content = picture;
                SetZoom(zoom);
                viewport.Loaded += delegate
                {
                    if (viewport.ViewportHeight > 35 && viewport.ViewportWidth > 35)
                        SetZoom(Math.Min(zoom, (int)Math.Floor(100 * Math.Min((viewport.ViewportWidth - 30) / picture.Source.Width,
                            (viewport.ViewportHeight - 30) / picture.Source.Height))));
                };
            }
            catch (Exception ex)
            {
                controls.IsEnabled = false;
                Report(info.Diagnosis ?? ex.Message);
                viewport.Content = new TextBlock {
                    Text = info.Diagnosis ?? ex.Message, TextWrapping = TextWrapping.Wrap, MaxWidth = 410,
                    Margin = new Thickness(12), Foreground = Brushes.Black
                };
            }
        }

        private void FitWidth()
        {
            if (picture.Source == null) return;
            double width = viewport.ActualWidth - 30 - SystemParameters.VerticalScrollBarWidth;
            if (width > 0) SetZoom((int)Math.Floor(100 * width / picture.Source.Width));
            fitWidth = true;
        }

        private void SetZoom(int percent)
        {
            if (picture.Source == null) return;
            fitWidth = false;
            zoom = Math.Max(10, Math.Min(800, percent));
            zoomLabel.Text = zoom + "%";
            picture.Width = picture.Source.Width * zoom / 100;
            picture.Height = picture.Source.Height * zoom / 100;
        }

        private void Report(string message)
        {
            feedback.Text = message;
            feedback.ToolTip = message;
        }

        private static Button MakeButton(string label, string style)
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 0, 6, 2), MinWidth = 34 };
            button.SetResourceReference(StyleProperty, style);
            return button;
        }

        private sealed class Actions
        {
            private readonly Window owner;
            private readonly Action<string> notify;
            private readonly Action<DataObject> transfer;
            private readonly Func<FormulaFormat, string> choose;
            internal readonly FormulaExport Export;

            internal Actions(Window owner, FormulaInfo info, Brush normalInk, Action<string> notify,
                Action<DataObject> transfer, Func<FormulaFormat, string> choose)
            {
                this.owner = owner;
                this.notify = notify;
                this.transfer = transfer ?? (data => Clipboard.SetDataObject(data, true));
                this.choose = choose ?? ChooseDestination;
                Export = new FormulaExport(info, normalInk);
            }

            internal FormulaFormat[] Formats(bool save)
            {
                return save ? new[] { FormulaFormat.Word, FormulaFormat.PowerPoint, FormulaFormat.Svg, FormulaFormat.Png }
                    : new[] { FormulaFormat.Latex, FormulaFormat.MathML, FormulaFormat.Svg, FormulaFormat.Png };
            }

            internal static string ShortCaption(FormulaFormat format, bool save)
            {
                switch (format)
                {
                    case FormulaFormat.Latex: return "LaTeX";
                    case FormulaFormat.MathML: return "MathML";
                    case FormulaFormat.Svg: return save ? "SVG…" : "SVG";
                    case FormulaFormat.Png: return save ? "透明 PNG…" : "高清 PNG";
                    case FormulaFormat.PowerPoint: return "PowerPoint…";
                    default: return "Word…";
                }
            }

            internal static string Caption(FormulaFormat format, bool save)
            {
                switch (format)
                {
                    case FormulaFormat.Latex: return "复制 LaTeX 源码";
                    case FormulaFormat.MathML: return "复制 MathML";
                    case FormulaFormat.Svg: return save ? "导出公式为 SVG…" : "复制 SVG";
                    case FormulaFormat.Png: return save ? "导出透明 PNG…" : "复制高清 PNG";
                    case FormulaFormat.PowerPoint: return "导出 PowerPoint 可编辑公式…";
                    default: return "导出 Word 可编辑公式…";
                }
            }

            internal void Wire(Control control, FormulaFormat format, bool save)
            {
                AutomationProperties.SetAutomationId(control, "Formula" + (save ? "Save" : "Copy") + format);
                string issue = Export.UnavailableReason(format);
                control.IsEnabled = issue == null;
                ToolTipService.SetShowOnDisabled(control, true);
                if (!control.IsEnabled) control.ToolTip = issue;
                else if (format == FormulaFormat.Latex) control.ToolTip = "复制去除注释后的公式源码";
                else if (format == FormulaFormat.MathML) control.ToolTip = "复制 MathML 和纯文本 XML，接收软件决定粘贴格式";
                else if (format == FormulaFormat.Word) control.ToolTip = "另存为 .docx，在 Word 中编辑或复制到论文";
                else if (format == FormulaFormat.PowerPoint) control.ToolTip = "另存为单页 .pptx，支持 Office 数学公式的 PowerPoint 可继续编辑";
                else if (format == FormulaFormat.Png) control.ToolTip = "适合演示文稿，4 倍分辨率，384 DPI";
                else if (format == FormulaFormat.Svg) control.ToolTip = "保留笔画轮廓，不附带公式源码";
                RoutedEventHandler click = delegate { Execute(format, save); };
                if (control is MenuItem) ((MenuItem)control).Click += click;
                else ((Button)control).Click += click;
            }

            private void Execute(FormulaFormat format, bool save)
            {
                try
                {
                    if (save)
                    {
                        string path = choose(format);
                        if (path == null) return;
                        Export.Save(path, format);
                        if (notify != null) notify("已导出 " + Path.GetFileName(path));
                    }
                    else
                    {
                        transfer(Export.ClipboardData(format));
                        if (notify != null) notify("已" + Caption(format, false));
                    }
                }
                catch (Exception ex)
                {
                    string message = ex is System.Runtime.InteropServices.ExternalException && !save ?
                        "无法访问剪贴板，请稍后重试。" : ex.Message;
                    if (owner is FormulaDialog) ((FormulaDialog)owner).Report(message);
                    else if (owner != null && owner.IsVisible) ThemedDialog.Inform(owner, "无法处理公式", message, DialogIcon.Warning);
                    else if (notify != null) notify(message);
                }
            }

            private string ChooseDestination(FormulaFormat format)
            {
                string extension = format == FormulaFormat.Word ? ".docx" : format == FormulaFormat.PowerPoint ? ".pptx" :
                    format == FormulaFormat.Png ? ".png" : ".svg";
                string label = format == FormulaFormat.Word ? "Word 可编辑公式" : format == FormulaFormat.PowerPoint ? "PowerPoint 可编辑公式" :
                    format == FormulaFormat.Png ? "PNG 透明图片" : "SVG 矢量图";
                var dialog = new SaveFileDialog {
                    Title = "导出" + label + "（请使用新文件名）", Filter = label + " (*" + extension + ")|*" + extension,
                    FileName = "公式" + extension, DefaultExt = extension, AddExtension = true, OverwritePrompt = false
                };
                return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
            }
        }
    }
}
