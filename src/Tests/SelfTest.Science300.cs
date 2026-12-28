using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Xml;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;
using LinkTarget = CodexMarkdownReader.Rendering.LinkTarget;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal void LoadBibForTest(Bibliography library) { CurrentBibliography = library; RenderNow(false); }
        internal Bibliography BibForTest { get { return CurrentBibliography; } }
        internal RenderResult ScienceForTest { get { return ScienceSnapshot(); } }
        internal void LocateFormulaForTest(int index, bool sourceMode) { LocateFormula(index, sourceMode); }
    }
}

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Science300Checks(string temp)
        {
            var library = ScienceBibliographyChecks(temp);
            ScienceFormulaChecks(temp);
            ScienceFindChecks(temp, library);
        }

        private static Bibliography ScienceBibliographyChecks(string temp)
        {
            string data = @"% @article{comment, title={ignored}}
@comment{ @article{secret, title={ignored}} }
@String{journal = ""ignored""}
@article{alpha_23,
   author={李明 and Chen, Y.}, year=2023,
   title = {A {UV} test \& <script>}, journal=""Photons, A"",
   doi={https://doi.org/10.1234/ab(5).x}, pages={13--18}, file={PRIVATE_attachment.pdf}}
@book(beta:1, title=""第二条"", year={2021}, url={https://doi.org/10.2777/2021})
@misc{private, title={PRIVATE_unused}}
@article{alpha_23, title={DUPLICATE}}
@article{bad, title={unclosed";
            string path = WriteText(temp, "references.bib", data);
            Bibliography library = Bibliography.Load(path);
            Check("BibTeX 支持嵌套括号、引号、数字、Unicode 与注释，重复键取首条",
                library.Entries.Count == 3 && library.Ignored == 2 && library.Find("alpha_23").Description.Contains("A UV test & <script>")
                && library.Find("alpha_23").Description.Contains("李明, Chen, Y.") && library.Find("alpha_23").Description.Contains("13–18"));
            Check("DOI 字段只接受 DOI 或解析器链接，保留后缀括号",
                library.Find("alpha_23").Doi == "10.1234/ab(5).x" && library.Find("beta:1").Doi == "10.2777/2021"
                && DoiReference.FromField("javascript:10.1234/x") == null && DoiReference.FromField("https://doi.org.evil.invalid/10.5555/x") == null
                && DoiReference.FromField("10.1234/../../evil") == null && DoiReference.FromField("10.1234/a?x") == null);
            bool blocked = false;
            try { Bibliography.Load(@"\\example.invalid\share\hidden.bib"); }
            catch (IOException) { blocked = true; }
            Check("不会读取 UNC 文献库", blocked);
            var markdown = MarkdownParser.Parse("文献 [@beta:1] 和 **[@alpha_23]**。[@beta:1]，[@unknown]。 (10.1234/ab(5).x).\n\n"
                + "代码 " + '\u0060' + "[@private] 10.2222/no" + '\u0060' + " 和 [10.6666/no](https://example.org/)。");
            var options = Options(temp);
            options.Bibliography = library;
            var result = new FlowDocumentRenderer(options).Render(markdown);
            string preview = new TextRange(result.Document.ContentStart, result.Document.ContentEnd).Text;
            Check("正文、粗体与重复引用共用编号，文献编号可返回首处引用",
                result.Citations.Used.Count == 2 && result.Citations.Used[0].Entry.Key == "beta:1" && result.Citations.Missing.SetEquals(new[] { "unknown" })
                && result.Anchors.ContainsKey("bib:2") && result.Anchors.ContainsKey("cite:2")
                && ((LinkTarget)((Hyperlink)result.Anchors["cite:1"]).Tag).Fragment == "bib:1"
                && preview.Contains("[1] 和 [2]。[1]") && preview.Contains("参考文献") && !preview.Contains("PRIVATE_"));
            options.PrintMode = true;
            var printed = new FlowDocumentRenderer(options).Render(markdown);
            Check("打印与预览使用同一份参考文献", printed.Citations.Used.Count == 2 &&
                new TextRange(printed.Document.ContentStart, printed.Document.ContentEnd).Text.Contains("第二条"));
            var exporter = new HtmlExporter(temp, null) { Bibliography = library };
            string html = exporter.Export(markdown, "paper");
            Check("HTML 引用锚点唯一且互相链接，未知引用保留，元数据经过转义",
                exporter.ReferenceCount == 2 && exporter.MissingCitationCount == 1 &&
                Regex.Matches(html, "id=\"cite:1\"").Count == 1 && Regex.Matches(html, "href=\"#bib:1\"").Count == 2 &&
                html.Contains("href=\"#cite:1\"") && html.Contains("[@unknown]") && html.Contains("&lt;script&gt;") &&
                !html.Contains("PRIVATE_") && !html.Contains("DUPLICATE") && !html.Contains("references.bib"));
            Check("裸 DOI 保留平衡括号且排除行文标点，代码和已有链接不产生嵌套链接",
                html.Contains(">10.1234/ab(5).x</a>).") && !html.Contains("doi.org/10.2222") && !html.Contains("doi.org/10.6666"));
            string unavailable = new HtmlExporter(temp, null).Export(markdown, "no library");
            Check("未载入文献库时保留引用文本，仍能识别 DOI", unavailable.Contains("[@beta:1]") &&
                !unavailable.Contains("id=\"bib:1\"") && unavailable.Contains("https://doi.org/10.1234/ab(5).x"));
            html = exporter.Export(MarkdownParser.Parse("| 试样 |\n|---|\n|[@beta:1]|\n\n脚注[^1]\n\n[^1]: [@alpha_23]"), "table");
            Check("表格和脚注参与统一编号，每次导出重置未找到的引用键",
                exporter.ReferenceCount == 2 && exporter.MissingCitationCount == 0 && html.Contains("第二条") && html.Contains("A UV test"));
            html = exporter.Export(MarkdownParser.Parse(@"字面量 \[@private] 与 [\@alpha_23]，引用 [@beta:1]"), "escapes");
            Check("转义的引用保持为字面量，不会意外导出文献库记录",
                exporter.ReferenceCount == 1 && html.Contains("[@private]") && html.Contains("[@alpha_23]") && !html.Contains("PRIVATE_unused"));
            return library;
        }

        private static void ScienceFormulaChecks(string temp)
        {
            string formulas = "前文 $\\eqref{a}$。\n第二行 **$x^2$**。\n第三行 [$x_i$](https://example.org/)\n\n"
                + "$$\nx=1\\tag{1}\\label{a} % PRIVATE_comment\n$$\n\n"
                + "$$y=2\\tag{2}\\label{a}$$\n\n$\\ref{absent}$ 和 $\\unknowncmd{z}$ 和 $s\\label{lone}$";
            RenderResult render = Render(formulas, temp);
            var rows = render.Formulas;
            Check("公式目录保留文档顺序与源码物理行号，包括嵌套的行内公式和多行块",
                rows.Count == 8 && rows[1].Line == 1 && rows[2].Line == 2 && rows[3].Line == 4 && rows[3].EndLine == 6 && rows[3].Tag == "(1)");
            Check("前向引用、重复标签、未知引用、排版失败和缺少编号按实际解析结果报告",
                rows[0].Diagnosis == null && rows[4].Diagnosis.Contains("重复") && rows[5].Diagnosis.Contains("absent")
                && rows[6].Fallback && rows[6].Diagnosis.Contains("unknowncmd") && rows[7].Diagnosis.Contains("lone"));
            var table = Render("| $h$ |\n|---|\n| $a$ |\n| $b$ |\n\n> $c$\n\n- $d$\n\n正文[^1]\n\n[^1]: $e$", temp);
            Check("表头、单元格、引用块、列表和脚注的公式可定位", table.Formulas.Select(f => f.Line).SequenceEqual(new[] { 0, 2, 3, 5, 7, 11 }));
            int attempts = 0;
            var exporter = new HtmlExporter(temp, delegate(string latex, bool block)
            {
                attempts++;
                if (latex == "a") return MathImageRenderer.RenderVector(latex, block);
                if (latex == "b") return MathImageRenderer.Render(latex, block);
                return null;
            });
            exporter.Export(MarkdownParser.Parse("$a$ $a$ $b$ $\\badcmd$"), "summary");
            Check("按导出结果逐处统计 SVG、PNG 和源码，缓存不减少出现次数",
                attempts == 3 && exporter.FormulaSummary.Contains("公式 4 处") && exporter.FormulaSummary.Contains("SVG 2")
                && exporter.FormulaSummary.Contains("PNG 1") && exporter.FormulaFallbackCount == 1 && exporter.FormulaSummary.Contains("显示原文 1"));
            var hidden = exporter.Export(MarkdownParser.Parse(@"$\newcommand{\x}{z}\ce{99%}$"), "private");
            Check("可能泄露注释的源码单独统计省略次数", exporter.FormulaSummary.Contains("省略源码 1") &&
                exporter.FormulaFallbackCount == 1 && !hidden.Contains("99%"));
            var printOptions = Options(temp);
            printOptions.PrintMode = true;
            var failedPrint = new FlowDocumentRenderer(printOptions).Render(MarkdownParser.Parse(
                "$\\nosuch{a}% PRIVATE_note\n+b$\n\n$$\n\\nosuch{x}% PRIVATE_block\n+y\n$$"));
            var failedInline = (InlineUIContainer)((Paragraph)failedPrint.Document.Blocks.FirstBlock).Inlines.FirstInline;
            var failedBlock = (BlockUIContainer)failedPrint.Document.Blocks.LastBlock;
            Check("PDF 和打印的行内、块级公式回退不泄露 TeX 注释", failedPrint.FormulaFallbackCount == 2 &&
                !FindLogical<TextBlock>(failedInline.Child).Text.Contains("PRIVATE_") &&
                !FindLogical<TextBlock>(failedBlock.Child).Text.Contains("PRIVATE_"));
            exporter.Export(MarkdownParser.Parse("text"), "empty");
            Check("无公式文档不会沿用先前统计", exporter.FormulaSummary.Length == 0 && exporter.FormulaFallbackCount == 0);
            string tag;
            var host = FlowDocumentRenderer.CreateMathVisual(@"\frac{a+b}{c} % PRIVATE_comment", true, Brushes.White, 16, out tag);
            host.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
            host.Arrange(new Rect(new Point(700, 340), host.DesiredSize));
            host.UpdateLayout();
            string xml = MathSvg.TryWriteXml(host, host.RenderSize, Brushes.White);
            var parsed = new XmlDocument();
            parsed.LoadXml(xml);
            Check("独立 SVG 是透明矢量路径，无文档偏移、文字、注释和外部引用",
                parsed.DocumentElement.LocalName == "svg" && xml.Contains("<path ") && xml.Contains("#1f2328") && !xml.Contains("PRIVATE_")
                && !xml.Contains("<text") && !xml.Contains("href") && !xml.Contains(" 700 340)"));
        }

        private static void ScienceFindChecks(string temp, Bibliography library)
        {
            ViewMode original = ReaderApp.Settings.View;
            MainWindow window = null;
            try
            {
                ReaderApp.Settings.View = ViewMode.Preview;
                string text = "水 H2O H₂O H~2~O 和 $\\ce{H2O}$，再看 $H_{2}O$。\n\n"
                    + "$$\\ce{2H2 + O2 -> 2H2O}\\tag{7}$$\n\n"
                    + "行内 $\\alpha+\\beta$。\n下行 $\\doesnotexist$。\n\n"
                    + "| 物质 |\n|---|\n|$\\ce{NaCl}$|\n\n文献 [@alpha_23]。";
                string path = WriteText(temp, "science-find.md", text);
                window = new MainWindow(path, null, false);
                LayoutReadingWindow(window);
                window.ShowFindForTest("H2O");
                bool six = window.FindCountForTest == "1 / 6";
                window.SetFindTextForTest("H₂O");
                six &= window.FindCountForTest == "1 / 6";
                window.SetFindTextForTest(@"\ce{H2O}");
                Check("预览查找统一普通数字、Unicode 下标、Markdown 下标、化学命令和 TeX，按公式去重",
                    six && window.FindCountForTest == "1 / 6");
                window.SetFindTextForTest("α");
                var matches = window.FindHighlightDrawingForTest();
                Check("可查找公式中排版出的希腊字母，整式显示高亮", window.FindCountForTest == "1 / 1" && !matches.Bounds.IsEmpty && matches.Bounds.Width > 8);
                window.SetFindTextForTest("2H2");
                Check("滚动块级公式可查找并高亮", window.FindCountForTest == "1 / 1" && !window.FindHighlightDrawingForTest().Bounds.IsEmpty);
                window.SetFindTextForTest("NaCl");
                Check("表格公式可以查找", window.FindCountForTest == "1 / 1");
                window.SetFindTextForTest(@"\doesnotexist");
                Check("回退到原文的公式也能按命令查找", window.FindCountForTest == "1 / 1");
                window.CloseFindForTest();
                var formula = window.ScienceForTest.Formulas[0];
                string svg = MathSvg.TryWriteXml(formula.Visual, formula.Visual.RenderSize);
                Check("直接从排版后的行内公式可生成独立 SVG", svg != null && svg.Contains("<path "));
                window.LocateFormulaForTest(4, true);
                Check("诊断可直接切换到分栏并选中精确公式源码", window.CurrentViewMode == ViewMode.Split && window.SourceBoxForTest.SelectedText == @"\doesnotexist");
                LayoutReadingWindow(window);
                Check("定位公式时提示对应整式，区别同一行其他公式", !window.FindHighlightDrawingForTest().Bounds.IsEmpty);
                window.SetViewMode(ViewMode.Source);
                window.ShowFindForTest("H₂O");
                Check("源码查找保留字面匹配，选区不受预览的数字归一化影响",
                    window.FindCountForTest == "1 / 1" && window.SourceBoxForTest.SelectedText == "H₂O");
                window.CloseFindForTest();
                window.LoadBibForTest(library);
                Check("纯源码模式可检查目录与引用且无需改变视图",
                    window.ScienceForTest.Citations.Used.Count == 1 && window.CurrentViewMode == ViewMode.Source);
                window.ReloadForTest();
                Check("F5 同一文档保留已显式载入的文献库", window.BibForTest == library);
                window.SetViewMode(ViewMode.Split);
                File.WriteAllText(path, "[@alpha_23] $n$ 和 $n$\r\n\r\n|甲|乙|\r\n|---|---|\r\n|$r$|$r$|", Encoding.UTF8);
                window.CheckDiskStateForTest();
                var updated = window.ScienceForTest;
                Check("外部刷新重建目录并更新公式，沿用本文的文献库",
                    window.BibForTest == library && updated.Citations.Used.Count == 1 && updated.Formulas.Count == 4 && updated.Formulas[0].Source == "n");
                window.LocateFormulaForTest(1, true);
                bool second = window.SourceBoxForTest.SelectionStart == window.SourceBoxForTest.Text.LastIndexOf("$n$", StringComparison.Ordinal) + 1;
                window.LocateFormulaForTest(3, true);
                Check("段落或表格同一行出现重复公式时准确选中第 2 处",
                    second && window.SourceBoxForTest.SelectionStart == window.SourceBoxForTest.Text.LastIndexOf("$r$", StringComparison.Ordinal) + 1);
                window.LoadFileForTest(WriteText(temp, "science-next.md", "[@alpha_23]"));
                Check("新文档不会继承上一个文档的文献库和旧公式目录",
                    window.BibForTest == null && window.ScienceForTest.Citations.Used.Count == 0 && window.ScienceForTest.Formulas.Count == 0);
            }
            finally
            {
                CloseQuietly(window);
                ReaderApp.Settings.View = original;
            }
        }
    }
}
