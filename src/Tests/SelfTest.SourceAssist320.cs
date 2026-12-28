using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal bool AssistText320(string value, bool composition = false)
        {
            var input = new TextComposition(InputManager.Current, source, value,
                composition ? TextCompositionAutoComplete.Off : TextCompositionAutoComplete.On);
            var args = new TextCompositionEventArgs(Keyboard.PrimaryDevice, input);
            args.RoutedEvent = TextCompositionManager.PreviewTextInputStartEvent;
            source.RaiseEvent(args);
            args = new TextCompositionEventArgs(Keyboard.PrimaryDevice, input);
            args.RoutedEvent = TextCompositionManager.PreviewTextInputEvent;
            source.RaiseEvent(args);
            return args.Handled;
        }
        internal bool AssistKey320(Key key, ModifierKeys modifiers = ModifierKeys.None) { return SourceAssistKey(key, modifiers); }
        internal bool AssistIndent320() { return InsertSourceIndent(); }
        internal MenuItem AssistMenu320() { return SourceAssistMenu(); }
        internal int AssistCount320 { get { return suggestions == null ? 0 : suggestions.Count; } }
        internal DrawingGroup AssistDraw320()
        {
            var drawing = new DrawingGroup();
            using (var context = drawing.Open()) sourceSyntax.Paint(context);
            return drawing;
        }
    }
}

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void SourceAssist320(string temp)
        {
            var previous = ReaderApp.Settings;
            string originalDirectory = AppSettings.TestDataDirectory;
            bool originalPrivate = AppSettings.PrivateSession;
            MainWindow page = null;
            try
            {
                string folder = Directory.CreateDirectory(Path.Combine(temp, "assist320")).FullName;
                AppSettings.TestDataDirectory = Path.Combine(folder, "profile");
                AppSettings.PrivateSession = false;
                ReaderApp.InitializeForTests(new AppSettings { View = ViewMode.Split, SidebarVisible = false });
                ThemedDialog.TestResponder = delegate { return 1; };
                const string article = "# 分析记录\r\n\r\n**加粗** [原始记录](#section) 与 $\\alpha$、[@Lee2025] 和 \u0060x + y\u0060。";
                page = new MainWindow(WriteText(folder, "辅助编辑.md", article), null, false);
                var source = page.SourceBoxForTest;
                LayoutReadingWindow(page);
                var menu = page.AssistMenu320();
                bool colors = !page.AssistDraw320().Bounds.IsEmpty;
                ((MenuItem)menu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                bool disabled = page.AssistDraw320().Bounds.IsEmpty;
                Check("源码语法高亮绘制在原生文本框上，开关即时生效且不改文稿",
                    colors && disabled && source.Text == article && !page.IsDirtyForTest);
                Check("源码辅助设置独立存储，不写正文或文献键",
                    !SourceAssistSettings.For(new AppSettings()).Syntax &&
                    !File.ReadAllText(Path.Combine(AppSettings.DataDirectory, "source-assist.ini")).Contains("Lee2025"));

                source.Text = "";
                bool open = page.AssistText320("(");
                source.SelectedText = "数据";
                // TextBox.SelectedText leaves a programmatic insertion selected.
                // Move to the same caret position as a committed input operation.
                source.Select(source.SelectionStart + source.SelectionLength, 0);
                bool closed = page.AssistText320(")");
                Check("文本输入事件自动配对括号，输入内容后只跳过本编辑器生成的闭括号",
                    open && closed && source.Text == "(数据)" && source.CaretIndex == 4);
                source.Text = "X[]";
                source.Select(2, 0);
                Check("原有配对、粘贴和输入法提交保留原生输入行为",
                    !page.AssistKey320(Key.Back) && !page.AssistText320("]") && !page.AssistText320("[]") &&
                    !page.AssistText320("(", true) && source.Text == "X[]");
                source.Text = "";
                bool nested = page.AssistText320("[") && page.AssistText320("{");
                bool erased = page.AssistKey320(Key.Back) && source.Text == "[]" && page.AssistKey320(Key.Back);
                Check("嵌套的空括号逐层退格，撤销单次退格恢复一对", nested && erased && source.Text == "" &&
                    source.Undo() && source.Text == "[]");
                source.Text = "甲🙂乙";
                source.Select(1, 2);
                Check("包围选区不拆开代理对，撤销一次恢复原文", page.AssistText320("（") &&
                    source.SelectedText == "🙂" && source.Text == "甲（🙂）乙" && source.Undo() && source.Text == "甲🙂乙");
                source.Text = @"\";
                source.CaretIndex = 1;
                Check("反斜杠后的 LaTeX 括号交给原编辑器", !page.AssistText320("(") && !page.AssistText320("["));

                source.Text = "\tif (x) {}";
                source.CaretIndex = source.Text.IndexOf('}');
                Check("成对花括号间回车增加缩进并保留闭括号对齐", page.AssistIndent320() &&
                    source.Text == "\tif (x) {\r\n\t\t\r\n\t}" && source.CaretIndex == source.Text.IndexOf("\r\n\t}", StringComparison.Ordinal));
                source.Text = "一\r  缩进文字";
                source.CaretIndex = source.Text.Length;
                Check("混合行尾下延续相同缩进", page.AssistIndent320() && source.Text.EndsWith("\r\n  ", StringComparison.Ordinal));
                source.Text = "\u0060\u0060\u0060python\nif x:";
                source.CaretIndex = source.Text.Length;
                Check("代码围栏内冒号换行追加一级缩进", page.AssistIndent320() && source.Text.EndsWith("\r\n    ", StringComparison.Ordinal));

                source.Text = @"$\fr$";
                source.Select(4, 0);
                LayoutReadingWindow(page);
                bool menuShown = page.AssistKey320(Key.J, ModifierKeys.Control) && page.AssistCount320 == 1;
                bool accepted = page.AssistKey320(Key.Tab);
                Check("Ctrl+J 筛选 TeX 命令，Tab 补全并定位首个参数，一步撤销",
                    menuShown && accepted && source.Text == @"$\frac{}{}$" && source.CaretIndex == 7 &&
                    source.Undo() && source.Text == @"$\fr$");
                source.Text = "/ta";
                source.CaretIndex = source.Text.Length;
                LayoutReadingWindow(page);
                page.AssistKey320(Key.J, ModifierKeys.Control);
                bool navigated = page.AssistCount320 == 2 && page.AssistKey320(Key.Down) && page.AssistKey320(Key.Enter);
                Check("方向键切换 Markdown 模板，回车插入当前候选", navigated && source.Text == "- [ ] ");
                source.Text = "/ma";
                source.CaretIndex = source.Text.Length;
                LayoutReadingWindow(page);
                page.AssistKey320(Key.J, ModifierKeys.Control);
                bool cancel = page.AssistKey320(Key.Escape) && source.Text == "/ma";
                page.AssistKey320(Key.J, ModifierKeys.Control);
                source.SelectedText = "X";
                Check("Esc 或继续改字均撤销原候选，旧弹层不能覆盖新文字",
                    cancel && !page.AssistKey320(Key.Tab) && page.AssistCount320 == 0 && source.Text == "/maX");
                var bib = Bibliography.Load(WriteText(folder, "data.bib", "@article{Lee2025, title={An X-ray study}, year={2025}}"));
                page.LoadBibForTest(bib);
                source.Text = "参考 [@Le]";
                source.CaretIndex = source.Text.Length - 1;
                LayoutReadingWindow(page);
                page.AssistKey320(Key.J, ModifierKeys.Control);
                Check("从本文已载入的本地文献库补全引用键，复用配对右括号", page.AssistCount320 == 1 &&
                    page.AssistKey320(Key.Enter) && source.Text == "参考 [@Lee2025]");
                int first;
                Check("自动补全仅匹配显式前缀，文件路径和普通文字不触发",
                    SourceSuggestion.Find(@"\fr", 3, false, null, out first).Single().Insert == @"\frac{}{}" &&
                    SourceSuggestion.Find(@"C:\fr", 5, false, null, out first).Count == 0 &&
                    SourceSuggestion.Find(@"C:\work\fr", 10, false, null, out first).Count == 0 &&
                    SourceSuggestion.Find(@"\\server\fr", 11, false, null, out first).Count == 0 &&
                    SourceSuggestion.Find("正常书写", 4, false, null, out first).Count == 0);
                Check("已有公式参数不另加花括号，键中间不追加重复引用",
                    SourceSuggestion.Find(@"\fr{a}{b}", 3, true, null, out first).Single().Insert == @"\frac" &&
                    SourceSuggestion.Find("[@Lee2025]", 4, true, bib, out first).Count == 0);
                ((MenuItem)page.AssistMenu320().Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check("关闭配对后输入事件不再拦截括号", !page.AssistText320("{"));
                page.Close();
                page = null;

                var file = Path.Combine(AppSettings.DataDirectory, "source-assist.ini");
                string saved = File.ReadAllText(file);
                AppSettings.PrivateSession = true;
                var isolated = SourceAssistSettings.For(new AppSettings());
                Check("临时会话不读取或持久化辅助偏好", isolated.Syntax && isolated.Pairs &&
                    isolated.Save() && File.ReadAllText(file) == saved);
            }
            finally
            {
                if (page != null) page.Close();
                ThemedDialog.TestResponder = null;
                AppSettings.PrivateSession = originalPrivate;
                AppSettings.TestDataDirectory = originalDirectory;
                ReaderApp.InitializeForTests(previous);
            }
        }
    }
}
