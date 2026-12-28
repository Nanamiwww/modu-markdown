using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private void ShowPersonalization()
        {
            var dialog = new PersonalizationWindow(Host, settings);
            reviewModalDepth++;
            try { dialog.ShowDialog(); }
            finally { reviewModalDepth--; ResumeExternalCheck(); }
            if (!dialog.Accepted || windowClosed) return;
            settings.Save();
            foreach (var page in ReaderApp.MainWindows)
            {
                foreach (var refresh in page.refreshGestureLabels) refresh();
                if (dialog.Restyle) page.ApplySharedSettings();
            }
            if (dialog.Restyle) ReaderApp.ApplyTheme();
            SetStatus(AppSettings.PrivateSession ? "已应用个性化设置，仅本次会话有效" : "已应用个性化设置", true);
        }
    }

    // All changes remain on the dialog until every value has been validated.
    internal sealed partial class PersonalizationWindow : ReviewWindow
    {
        private readonly AppSettings settings;
        private readonly RadioButton appearance = Section("外观与排版"), shortcuts = Section("快捷键");
        private readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        private readonly ComboBox mode = Choice("主题"), body = Choice("正文字体"), source = Choice("源码字体");
        private readonly TextBox accent = Input("强调色", 7), size = Input("正文字号", 5), codeSize = Input("源码字号", 5),
            width = Input("阅读宽度", 4), inset = Input("左右边距", 2), leading = Input("行距百分比", 3), gap = Input("段后间距", 2);
        private readonly TextBlock error = LabelText("", "Danger");
        private readonly List<string> bodyNames = new List<string>(), sourceNames = new List<string>();
        private readonly Border preview = new Border { CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(20, 3, 2, 0), Padding = new Thickness(18) };
        private readonly TextBlock chapter = new TextBlock { Text = "研究笔记", FontSize = 20, FontWeight = FontWeights.SemiBold };
        private readonly TextBlock paragraph = new TextBlock { Text = "观察光谱变化，比较不同样品的吸收峰与发射峰。", TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock link = new TextBlock { Text = "查看图表与公式", FontSize = 13 };
        private readonly TextBlock code = new TextBlock { Text = "## Results\n\n**样品 A**  405 nm", TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock accentDemo = new TextBlock { Text = "示例", Margin = new Thickness(10, 4, 10, 4) };
        private readonly Border swatch = new Border { HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(5) };
        private readonly Border codePanel = new Border { Padding = new Thickness(12), CornerRadius = new CornerRadius(5) };
        private readonly Dictionary<string, Button> shortcutButtons = new Dictionary<string, Button>();
        private readonly Grid appearancePane;
        private readonly StackPanel shortcutsPane;
        private ShortcutSet pending;
        private string capturing;
        private bool loading;
        internal bool Accepted, Restyle;

        internal PersonalizationWindow(MainWindow owner, AppSettings preferences)
            : base(owner, "个性化  ·  墨读 Markdown", 814, 558)
        {
            settings = preferences;
            pending = new ShortcutSet(settings.ShortcutBindings);
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 15) };
            var sections = new StackPanel { Orientation = Orientation.Horizontal };
            sections.Children.Add(appearance);
            sections.Children.Add(shortcuts);
            var strip = new Border { Padding = new Thickness(3), CornerRadius = new CornerRadius(7), Child = sections,
                HorizontalAlignment = HorizontalAlignment.Left };
            strip.SetResourceReference(Border.BackgroundProperty, "Surface2");
            header.Children.Add(strip);
            var reset = ActionButton("恢复本页默认", ResetPage, false);
            reset.HorizontalAlignment = HorizontalAlignment.Right;
            header.Children.Add(reset);
            DockHeader(header);
            error.Margin = new Thickness(0, 8, 0, 0);
            error.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
            DockPanel.SetDock(error, Dock.Bottom);
            Layout.Children.Add(error);
            Actions.Children.Add(ActionButton("取消", Close, false));
            var apply = ActionButton("应用", Apply, true);
            AutomationProperties.SetAutomationId(apply, "ApplyPersonalization");
            Actions.Children.Add(apply);
            appearancePane = BuildAppearance();
            shortcutsPane = BuildShortcuts();
            Layout.Children.Add(scroll);
            appearance.Checked += delegate { SwitchTo(appearancePane); };
            shortcuts.Checked += delegate { SwitchTo(shortcutsPane); };
            appearance.IsChecked = true;
            Populate(settings);
        }

        private static RadioButton Section(string name)
        {
            var section = new RadioButton { Content = name, MinWidth = 104 };
            section.SetResourceReference(StyleProperty, "SegmentButton");
            return section;
        }

        private void SwitchTo(FrameworkElement page)
        {
            EndCapture();
            error.Text = "";
            scroll.Content = page;
            scroll.ScrollToTop();
        }

        private static ComboBox Choice(string label)
        {
            var field = new ComboBox { IsTextSearchEnabled = true, MaxDropDownHeight = 280 };
            field.SetResourceReference(StyleProperty, "ChoiceBox");
            AutomationProperties.SetName(field, label);
            return field;
        }

        private static TextBox Input(string name, int max)
        {
            var field = new TextBox { MaxLength = max, Padding = new Thickness(8,0,6,0) };
            field.SetResourceReference(StyleProperty, "InputBox");
            AutomationProperties.SetName(field, name);
            return field;
        }

        private static DockPanel Row(string name, UIElement editor, double labelWidth = 84)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), LastChildFill = true };
            var label = LabelText(name, "Text");
            label.Width = labelWidth;
            row.Children.Add(label);
            row.Children.Add(editor);
            return row;
        }

        private static UniformGrid Pair(string a, TextBox x, string b, TextBox y)
        {
            var row = new UniformGrid { Columns = 2 };
            row.Children.Add(Row(a, x));
            var right = Row(b, y);
            right.Margin = new Thickness(18, 4, 0, 4);
            row.Children.Add(right);
            return row;
        }

        private Grid BuildAppearance()
        {
            var page = new Grid();
            page.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(384) });
            page.ColumnDefinitions.Add(new ColumnDefinition());
            var form = new StackPanel { Margin = new Thickness(2,0,2,0) };
            mode.ItemsSource = new[] { "跟随系统", "浅色", "深色" };
            form.Children.Add(Row("主题", mode));
            var colorRow = new DockPanel();
            foreach (var preset in new[] { "", "#4B6075", "#635F73", "#835B5A", "#806742" })
            {
                string color = preset;
                var sample = new Button { Width = color == "" ? 52 : 30, Height = 30, Margin = new Thickness(0,0,4,0),
                    Padding = new Thickness(0), ToolTip = color == "" ? "恢复默认强调色" : color };
                sample.SetResourceReference(StyleProperty, "GhostButton");
                AutomationProperties.SetName(sample, (string)sample.ToolTip);
                if (color == "") sample.Content = "默认";
                else sample.Content = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
                    Background = Palette.Create(false, color)["Accent"] };
                sample.Click += delegate { accent.Text = color; };
                colorRow.Children.Add(sample);
            }
            accent.ToolTip = "输入 #RRGGBB 或留空。自动适配深浅背景与文字对比度。";
            colorRow.Children.Add(accent);
            form.Children.Add(Row("强调色", colorRow));
            body.Items.Add("默认"); body.Items.Add("微软雅黑"); body.Items.Add("宋体"); body.Items.Add("楷体");
            bodyNames.AddRange(new[] { "", "", "", "" });
            source.Items.Add("默认等宽字体"); sourceNames.Add("");
            foreach (var pair in ReaderTypography.FontChoices)
            {
                string display = pair.Value == pair.Key ? pair.Key : pair.Value + " · " + pair.Key;
                body.Items.Add(display); bodyNames.Add(pair.Key);
                source.Items.Add(display); sourceNames.Add(pair.Key);
            }
            form.Children.Add(Row("正文字体", WithSize(body, size)));
            form.Children.Add(Row("源码字体", WithSize(source, codeSize)));
            form.Children.Add(Pair("阅读宽度", width, "左右边距", inset));
            form.Children.Add(Pair("行距（%）", leading, "段后间距", gap));
            var hint = LabelText("字号和间距以像素为单位。阅读宽度填 0 时铺满窗口。强调色会根据背景调整亮度，留空使用默认颜色。", "Muted");
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 10, 0, 0);
            hint.LineHeight = 21;
            form.Children.Add(hint);
            if (AppSettings.PrivateSession || SystemParameters.HighContrast)
            {
                var note = LabelText((AppSettings.PrivateSession ? "临时会话仅本次生效。" : "") +
                    (SystemParameters.HighContrast ? "系统高对比度优先于主题配色。" : ""), "Muted");
                note.TextWrapping = TextWrapping.Wrap;
                form.Children.Add(note);
            }
            page.Children.Add(form);
            var stack = new StackPanel();
            swatch.Child = accentDemo;
            stack.Children.Add(swatch);
            chapter.Margin = new Thickness(0, 15, 0, 8);
            stack.Children.Add(chapter);
            stack.Children.Add(paragraph);
            stack.Children.Add(link);
            codePanel.Margin = new Thickness(0, 16, 0, 0);
            codePanel.Child = code;
            stack.Children.Add(codePanel);
            preview.Child = stack;
            Grid.SetColumn(preview, 1);
            page.Children.Add(preview);
            foreach (var list in new[] { mode, body, source }) list.SelectionChanged += delegate { PreviewStyle(); };
            foreach (var field in new[] { accent, size, codeSize, leading, gap, inset, width }) field.TextChanged += delegate { PreviewStyle(); };
            return page;
        }

        private static DockPanel WithSize(ComboBox font, TextBox fontSize)
        {
            var row = new DockPanel();
            fontSize.Width = 64;
            fontSize.Margin = new Thickness(8, 0, 0, 0);
            fontSize.ToolTip = AutomationProperties.GetName(fontSize) + "（像素）";
            DockPanel.SetDock(fontSize, Dock.Right);
            row.Children.Add(fontSize);
            row.Children.Add(font);
            return row;
        }

        private void Populate(AppSettings value)
        {
            loading = true;
            mode.SelectedIndex = Enum.IsDefined(typeof(ThemeMode), value.Theme) ? (int)value.Theme : 0;
            Color parsed;
            accent.Text = Palette.ParseAccent(value.AccentColor, out parsed) ? value.AccentColor : "";
            int selected = bodyNames.IndexOf(value.ReadingFamily);
            body.SelectedIndex = selected >= 4 ? selected : Math.Max(0, Math.Min(3, value.ReadingTypeface));
            source.SelectedIndex = Math.Max(0, sourceNames.IndexOf(value.SourceFamily));
            size.Text = value.ReadingFontSize.ToString("0.##", CultureInfo.InvariantCulture);
            codeSize.Text = value.SourceFontSize.ToString("0.##", CultureInfo.InvariantCulture);
            width.Text = value.ReadingWidth.ToString(CultureInfo.InvariantCulture);
            inset.Text = value.PageInset.ToString(CultureInfo.InvariantCulture);
            leading.Text = value.Leading.ToString(CultureInfo.InvariantCulture);
            gap.Text = value.ParagraphGap.ToString(CultureInfo.InvariantCulture);
            loading = false;
            PreviewStyle();
        }

        private void PreviewStyle()
        {
            if (loading || mode.SelectedIndex < 0 || body.SelectedIndex < 0 || source.SelectedIndex < 0) return;
            bool dark = mode.SelectedIndex == (int)ThemeMode.Dark || mode.SelectedIndex == 0 && ThemeManager.SystemUsesDarkTheme();
            var p = SystemParameters.HighContrast ? Palette.CreateHighContrast() : Palette.Create(dark, accent.Text);
            preview.Background = p["PreviewBg"];
            preview.BorderBrush = p["BorderStrong"];
            chapter.Foreground = paragraph.Foreground = code.Foreground = p["Text"];
            link.Foreground = p["Link"];
            swatch.Background = p["Accent"];
            accentDemo.Foreground = p["AccentText"];
            codePanel.Background = p["CodeBg"];
            paragraph.FontFamily = body.SelectedIndex < 4 ? ReaderTypography.PresetFont(body.SelectedIndex) :
                ReaderTypography.InstalledFamily(bodyNames[body.SelectedIndex], ReaderTypography.Body);
            code.FontFamily = ReaderTypography.InstalledFamily(sourceNames[source.SelectedIndex], ReaderTypography.Code);
            double point;
            int space;
            if (Number(size, 12, 32, out point)) paragraph.FontSize = point;
            if (Number(codeSize, 10, 28, out point)) code.FontSize = point;
            if (Integer(leading, 120, 240, out space)) paragraph.LineHeight = Math.Round(paragraph.FontSize * space / 100);
            if (Integer(gap, 0, 48, out space)) link.Margin = new Thickness(0, space, 0, 0);
        }

        private StackPanel BuildShortcuts()
        {
            var list = new StackPanel { Margin = new Thickness(3, 0, 10, 2) };
            var help = LabelText("单击组合键后按新快捷键，按 Esc 取消录入。复制、粘贴、输入法和审阅等专用按键保留原操作。", "Muted");
            help.TextWrapping = TextWrapping.Wrap;
            help.Margin = new Thickness(0,0,0,10);
            list.Children.Add(help);
            foreach (var item in ShortcutSet.Commands)
            {
                var command = item;
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var reset = ActionButton("还原", delegate { Assign(command.Default, command.Default); }, false);
                reset.ToolTip = "还原为 " + command.Default;
                DockPanel.SetDock(reset, Dock.Right);
                row.Children.Add(reset);
                var button = ActionButton(pending.Display(command.Default), delegate { Capture(command.Default); }, false);
                button.Width = 176;
                button.LostKeyboardFocus += delegate { if (capturing == command.Default) EndCapture(); };
                shortcutButtons.Add(command.Default, button);
                AutomationProperties.SetName(button, "更改" + command.Label + "快捷键");
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
                row.Children.Add(LabelText(command.Label, "Text"));
                list.Children.Add(row);
            }
            return list;
        }

        private void Capture(string id)
        {
            EndCapture();
            capturing = id;
            var button = shortcutButtons[id];
            button.Focus();
            button.Content = "请按组合键…";
            error.Text = "";
        }

        private void EndCapture()
        {
            if (capturing != null) shortcutButtons[capturing].Content = pending.Display(capturing);
            capturing = null;
        }

        private void Assign(string id, string gesture)
        {
            string reason;
            if (!pending.Assign(id, gesture, out reason)) { error.Text = reason; return; }
            EndCapture();
            shortcutButtons[id].Content = pending.Display(id);
            error.Text = "";
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (capturing == null) { base.OnPreviewKeyDown(e); return; }
            Key key = MainWindow.RealKey(e);
            if (key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None) { EndCapture(); return; }
            e.Handled = true;
            if (key == Key.Escape) { EndCapture(); error.Text = ""; return; }
            if (e.IsRepeat || key == Key.LeftShift || key == Key.RightShift || key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LWin || key == Key.RWin) return;
            Assign(capturing, ShortcutSet.Gesture(key, Keyboard.Modifiers));
        }

        private void ResetPage()
        {
            EndCapture();
            error.Text = "";
            if (shortcuts.IsChecked == true)
            {
                pending = new ShortcutSet("");
                foreach (var pair in shortcutButtons) pair.Value.Content = pair.Key;
            }
            else Populate(new AppSettings());
        }

        private static bool Number(TextBox field, double min, double max, out double value)
        {
            return Double.TryParse(field.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
                && value >= min && value <= max;
        }

        private static bool Integer(TextBox field, int min, int max, out int value)
        {
            return Int32.TryParse(field.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;
        }

        private void Invalid(TextBox field, string reason)
        {
            appearance.IsChecked = true;
            error.Text = reason;
            field.BringIntoView();
            field.Focus();
            field.SelectAll();
        }

        private void Apply()
        {
            int readWidth, padding, line, spacing;
            double bodySize, sourceSize;
            Color color;
            string requested = accent.Text.Trim();
            if (requested.Length != 0)
            {
                if (!Palette.ParseAccent(requested, out color)) { Invalid(accent, "强调色请输入 #RRGGBB 格式的六位颜色值，或留空。"); return; }
                requested = "#" + requested.TrimStart('#').ToUpperInvariant();
            }
            if (!Number(size, 12, 32, out bodySize)) { Invalid(size, "正文字号范围为 12 到 32。"); return; }
            if (!Number(codeSize, 10, 28, out sourceSize)) { Invalid(codeSize, "源码字号范围为 10 到 28。"); return; }
            if (!Integer(width, 0, 1600, out readWidth) || readWidth != 0 && readWidth < 560)
            { Invalid(width, "阅读宽度范围为 560 到 1600，填 0 铺满窗口。"); return; }
            if (!Integer(inset, 8, 90, out padding)) { Invalid(inset, "左右边距范围为 8 到 90。"); return; }
            if (!Integer(leading, 120, 240, out line)) { Invalid(leading, "行距范围为 120% 到 240%。"); return; }
            if (!Integer(gap, 0, 48, out spacing)) { Invalid(gap, "段后间距范围为 0 到 48。"); return; }
            if (body.SelectedIndex < 0 || source.SelectedIndex < 0 || mode.SelectedIndex < 0) return;
            int preset = body.SelectedIndex < 4 ? body.SelectedIndex : 0;
            string reading = bodyNames[body.SelectedIndex], editor = sourceNames[source.SelectedIndex];
            Restyle = settings.Theme != (ThemeMode)mode.SelectedIndex || settings.AccentColor != requested ||
                settings.ReadingTypeface != preset || settings.ReadingFamily != reading || settings.SourceFamily != editor ||
                settings.ReadingFontSize != bodySize || settings.SourceFontSize != sourceSize ||
                settings.ReadingWidth != readWidth || settings.PageInset != padding || settings.Leading != line || settings.ParagraphGap != spacing;
            settings.Theme = (ThemeMode)mode.SelectedIndex;
            settings.AccentColor = requested;
            settings.ReadingTypeface = preset;
            settings.ReadingFamily = reading;
            settings.SourceFamily = editor;
            settings.ReadingFontSize = bodySize;
            settings.SourceFontSize = sourceSize;
            settings.ReadingWidth = readWidth;
            settings.PageInset = padding;
            settings.Leading = line;
            settings.ParagraphGap = spacing;
            settings.ShortcutBindings = pending.Serialize();
            Accepted = true;
            Close();
        }
    }
}
