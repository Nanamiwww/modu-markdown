using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Documents;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Patch312(string temp)
        {
            var previous = ReaderApp.Settings;
            MainWindow page = null;
            try
            {
                ReaderApp.InitializeForTests(new AppSettings { View = ViewMode.Split, SidebarVisible = false });
                ThemedDialog.TestResponder = delegate { return 1; };
                var suffix = new StringBuilder();
                for (int i = 0; i < 64; i++)
                    suffix.Append("重复记录 ").Append(i).Append(" 样品的测量值与条件保存在正文，每次只改变一个位置。").Append("\r\n\r\n");
                const string paragraph = "相同 **记录**，<mark>对照</mark>  \r缩进与软换行\n重复源 $x_1$，重复源 $x_1$ 和 \\( y^2 \\)。";
                string prefix = "## 标题\r\n" + paragraph + "\r\n\r\n" + paragraph + "\r\n\r\n";
                string path = WriteText(temp, "patch312.md", prefix + suffix);
                page = new MainWindow(path, null, false);
                var preview = LayoutReadingWindow(page);
                var source = page.SourceBoxForTest;
                var initial = preview.Document;
                var math = page.ScienceForTest.Formulas;
                var lastVisual = math.Last().Visual;
                int offset = source.Text.LastIndexOf("记录**", StringComparison.Ordinal);
                source.Select(offset, 2);
                source.SelectedText = "修订记录";
                Check("多行段落内加粗文字支持增量编辑，保留原段落和公式对象",
                    page.PatchForTest() && page.PreviewCurrentForTest && preview.Document == initial &&
                    page.ScienceForTest.Formulas.Last().Visual == lastVisual);
                int middle = source.Text.LastIndexOf("重复源", StringComparison.Ordinal);
                source.Select(middle, 3);
                source.SelectedText = "重新测量🙂";
                Check("混合换行及同名重复公式前插入非 BMP 文字后仍命中原段", page.PatchForTest() &&
                    page.PreviewCurrentForTest && preview.Document == initial);
                page.LocateFormulaForTest(4, true);
                Check("连续编辑更新每个公式的原段和 UTF-16 偏移，精确选中第二段第二处同式",
                    source.SelectedText == "x_1" && source.SelectionStart == source.Text.LastIndexOf("x_1", StringComparison.Ordinal));
                page.LocateFormulaForTest(5, true);
                Check("连续编辑后圆括号公式仍选中实际内容", source.SelectedText == "y^2" &&
                    source.SelectionStart == source.Text.LastIndexOf("y^2", StringComparison.Ordinal));

                var rendered = page.ScienceForTest;
                string text = new TextRange(initial.ContentStart, initial.ContentEnd).Text;
                page.RenderForTest();
                var full = page.ScienceForTest;
                Check("重复段落的可见文字、原文、行号、公式目录和源码范围与全量一致",
                    text == new TextRange(full.Document.ContentStart, full.Document.ContentEnd).Text &&
                    rendered.Markdown.Blocks.Select(x => x.RawText).SequenceEqual(full.Markdown.Blocks.Select(x => x.RawText)) &&
                    rendered.Formulas.Count == full.Formulas.Count && rendered.Formulas.Zip(full.Formulas,
                        (a,b) => a.RawBlock == b.RawBlock && a.Offset == b.Offset && a.Line == b.Line &&
                            a.EndLine == b.EndLine && a.SourceLength == b.SourceLength && a.SearchText == b.SearchText).All(x => x));

                source.Text = "正文 *斜体* 和 **加粗** 以及 $x$" + "\n\n" + suffix;
                page.RenderForTest();
                var flow = preview.Document;
                source.Select(source.Text.IndexOf("$x$", StringComparison.Ordinal) + 3, 0);
                source.SelectedText = "追加";
                bool appended = page.PatchForTest();
                bool removed = source.Undo() && page.PatchForTest();
                bool restored = source.Redo() && page.PatchForTest();
                Check("公式末尾新增或移除文字均支持增量，撤销和重做保留原预览",
                    appended && removed && restored && preview.Document == flow &&
                    new TextRange(flow.ContentStart, flow.ContentEnd).Text.Contains("追加"));
                source.Select(0, 1);
                source.SelectedText = "改";
                Check("防抖到期前撤销可直接沿用一致的预览",
                    source.Undo() && page.PatchForTest() && page.PreviewCurrentForTest && preview.Document == flow);
                page.SetViewMode(ViewMode.Preview);
                page.ShowFindForTest("追加");
                bool found = page.FindCountForTest == "1 / 1";
                source.Text = source.Text.Replace("追加", "新结果");
                bool patched = page.PatchForTest();
                page.SetFindTextForTest("新结果");
                Check("增量改字后预览查找不复用旧文字", found && patched && page.FindCountForTest == "1 / 1");
                page.CloseFindForTest();
                page.SetViewMode(ViewMode.Split);

                string[] oldValues = { "正文 $a$，后文", "正文", "正文", "正文", "正文", "正文", "正文", "正文", "正文\n续行", "正文\n续行", "正文 [标题](#one)", "正文", "正文" };
                string[] newValues = { "新文 $b$，后文", "正文 [@key]", "正文 10.1234/example", "# 标题", "[id]: target", "[TOC]", "正文\n续行", "正文\\newcommand", "正文\n---", "正文  \n续行", "正文 [标题](#two)", "正文 -->", "正文 $$" };
                bool guarded = true;
                for (int i = 0; i < oldValues.Length; i++)
                {
                    source.Text = oldValues[i] + "\n\n" + suffix;
                    page.RenderForTest();
                    var original = preview.Document;
                    string visible = new TextRange(original.ContentStart, original.ContentEnd).Text;
                    source.Text = newValues[i] + "\n\n" + suffix;
                    guarded &= !page.PatchForTest() && !page.PreviewCurrentForTest &&
                        new TextRange(original.ContentStart, original.ContentEnd).Text == visible;
                }
                Check("公式、文献、DOI、标题、目录、宏、链接和换行结构改变时不提交半成品", guarded);
                source.Text = "首段\n\n尾段\n\n" + suffix;
                page.RenderForTest();
                source.Text = "首改\n\n尾改\n\n" + suffix;
                Check("一次通知中不同段等长修改不会只更新第一段", !page.PatchForTest());

                source.Text = "---\ntitle: Notes\n---\n取样 10.25 mL，记录 $t$。\n \t\n" + suffix;
                page.RenderForTest();
                source.Text = source.Text.Replace("10.25", "10.35");
                Check("已闭合 YAML 下的普通小数支持增量，不误作 DOI", page.PatchForTest() &&
                    page.PreviewCurrentForTest && page.ScienceForTest.Markdown.FrontMatterLines == 3 &&
                    preview.Document.Blocks.FirstBlock is Paragraph &&
                    new TextRange(preview.Document.ContentStart, preview.Document.ContentEnd).Text.Contains("10.35"));

                source.Text = "## 记录\n正文 **浓度** $a$ 与 $b$。\n换行后继续\n\n" + suffix;
                page.RenderForTest();
                int edit = source.Text.IndexOf("浓度", StringComparison.Ordinal);
                flow = preview.Document;
                var timer = Stopwatch.StartNew();
                for (int i = 0; i < 16; i++)
                {
                    source.Select(edit, 1);
                    source.SelectedText = i % 2 == 0 ? "强" : "亮";
                }
                while (!page.PreviewCurrentForTest && timer.ElapsedMilliseconds < 5000)
                {
                    page.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                    System.Threading.Thread.Sleep(2);
                }
                preview.UpdateLayout();
                Check("分栏源码连续 16 次输入后原预览显示最终文字，未回退完整排版",
                    page.PreviewCurrentForTest && preview.Document == flow &&
                    new TextRange(flow.ContentStart, flow.ContentEnd).Text.Contains("亮度"));
                Report.Add(String.Format(CultureInfo.InvariantCulture,
                    "  计时  多行、粗体及行内公式混排段落，16 次连续输入至预览布局完成 {0:F1} ms（含防抖，无显示器刷新）",
                    timer.Elapsed.TotalMilliseconds));
            }
            finally
            {
                if (page != null) page.Close();
                ThemedDialog.TestResponder = null;
                ReaderApp.InitializeForTests(previous);
            }
        }
    }
}
