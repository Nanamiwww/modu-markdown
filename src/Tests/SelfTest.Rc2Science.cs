using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal int ImportBibForTest(string path)
        {
            int missing = -1;
            ScienceDialog(delegate { missing = ImportBibliography(path); });
            return missing;
        }
    }
}

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Rc2Science(string temp)
        {
            foreach (string caption in new[] { "![badge](https://example.invalid/icon.png)", "<https://example.invalid/inner>",
                "<author@example.invalid>", "文字[^a]" })
            {
                Check("链接内的图片、自动链接和脚注只保留外层跳转 " + caption, delegate
                {
                    string text = "[" + caption + "](https://example.invalid/outer)\n\n[^a]: 说明";
                    MarkdownDocument doc = MarkdownParser.Parse(text);
                    var options = Options(temp);
                    var preview = new FlowDocumentRenderer(options).Render(doc);
                    options.PrintMode = true;
                    var print = new FlowDocumentRenderer(options).Render(doc);
                    string html = new HtmlExporter(temp, null).Export(doc, "links");
                    int outer = html.IndexOf("<a href=\"https://example.invalid/outer\"", StringComparison.Ordinal);
                    int end = html.IndexOf("</a>", outer, StringComparison.Ordinal);
                    return ((Paragraph)preview.Document.Blocks.FirstBlock).Inlines.FirstInline is Hyperlink
                        && ((Paragraph)print.Document.Blocks.FirstBlock).Inlines.FirstInline is Hyperlink
                        && CountInlinesDeep(doc.Blocks, InlineKind.Link) == 1
                        && html.Substring(outer, end - outer).LastIndexOf("<a ", StringComparison.Ordinal) == 0;
                });
            }
            Check("普通列格式重复可嵌套，转义括号不改变分组", delegate
            {
                bool[] lines;
                return LatexMathLayout.ParseColumnSpec(@"*{2}{l@{\}}*{2}{r}|}", out lines) == "lrrlrr"
                    && lines.Length == 7 && lines[3] && lines[6];
            });
            Check("列数边界可排版，超限单式诊断后继续正常阅读", delegate
            {
                var view = Render(@"$\begin{array}{*{16}{cccccccc}}q\end{array}$ 和 "
                    + @"$\begin{array}{*{16}{cccccccc}l}r\end{array}$ 后文 $s$", temp);
                return view.Formulas.Count == 3 && !view.Formulas[0].Fallback && view.Formulas[1].Fallback
                    && view.Formulas[1].Diagnosis.Contains("列") && !view.Formulas[2].Fallback;
            });
            Check("常用宏与参数的分隔不受展开预算影响", Shape(@"\newcommand{\pair}[1]{#1+#1}\pair{y}") == "y+y");
            Check("宏参数的剩余预算在拼接前核对", delegate
            {
                LatexMathLayout.CheckExpansion(40000, 39999, 1);
                try { LatexMathLayout.CheckExpansion(40000, 39999, 2); }
                catch (InvalidOperationException) { return true; }
                return false;
            });
            Check("排版失败的公式不会改变文档中已有的宏定义", delegate
            {
                var view = Render(@"$\def\demo{a}$ $\def\demo{b}\badcommand$ $\demo$", temp);
                return view.Formulas.Count == 3 && view.Formulas[1].Fallback && !view.Formulas[2].Fallback
                    && view.Formulas[2].SearchText.Contains("a");
            });
            Check("长文本不驻留字形缓存，短字符仍能复用", delegate
            {
                var face = new Typeface("Cambria");
                string longRun = new string('m', 140);
                return !Object.ReferenceEquals(GlyphMetrics.Get(longRun, face, 15), GlyphMetrics.Get(longRun, face, 15))
                    && Object.ReferenceEquals(GlyphMetrics.Get("m", face, 15), GlyphMetrics.Get("m", face, 15));
            });
            Check("跨行公式查找累计计算工作量，常用相邻公式仍可正常识别", delegate
            {
                const string sample = "a % ignored $$\n+b $$";
                long budget = 128;
                int reuse;
                int end = TexSource.FindBlockClose(sample, 0, "$$", out reuse, ref budget);
                return end == sample.Length - 2 && budget <= 128 - end
                    && MarkdownParser.Parse("$$x$$\n$$y$$").Blocks.Count == 2;
            });
            Rc2Sharing(temp);
            Rc2ScienceImages(temp);
            Rc2Bib(temp);
            Rc2FormulaPosition(temp);
        }

        private static void Rc2Sharing(string temp)
        {
            const string marker = "StudyBlue";
            foreach (string tex in new[] { "a+b % StudyBlue\n=c", "\\ce{Cl- + $q % StudyBlue\n+ n$}",
                "\\class{label % StudyBlue\n}{P}" })
            {
                Check("标题、目录、图片说明及无障碍描述不包含注释 " + tex.Substring(0, 4), delegate
                {
                    var doc = MarkdownParser.Parse("Note $" + tex + "$\n====\n\n[TOC]\n\n![test $" + tex + "$](missing.png)");
                    var view = new FlowDocumentRenderer(Options(temp)).Render(doc);
                    var formula = view.Formulas[0];
                    string html = new HtmlExporter(temp, MathImageRenderer.RenderVector).Export(doc, doc.FirstHeadingText());
                    return !formula.Fallback && !html.Contains(marker) && !doc.FirstHeadingText().Contains(marker)
                        && !doc.Headings[0].Id.ToLowerInvariant().Contains(marker.ToLowerInvariant())
                        && !new TextRange(view.Document.ContentStart, view.Document.ContentEnd).Text.Contains(marker)
                        && !AutomationProperties.GetName(formula.Visual).Contains(marker)
                        && !AutomationProperties.GetHelpText(formula.Visual).Contains(marker)
                        && !AutomationProperties.GetName(formula.Container).Contains(marker)
                        && !AutomationProperties.GetHelpText(formula.Container).Contains(marker);
                });
                Check("排版回退时预览、打印和网页不包含注释 " + tex.Substring(0, 4), delegate
                {
                    var doc = MarkdownParser.Parse("$$\n" + tex + "\\unknownstyle{x}\n$$");
                    var options = Options(temp);
                    var preview = new FlowDocumentRenderer(options).Render(doc);
                    var formula = preview.Formulas.Single();
                    options.PrintMode = true;
                    var print = new FlowDocumentRenderer(options).Render(doc);
                    var printed = (BlockUIContainer)print.Document.Blocks.FirstBlock;
                    string html = new HtmlExporter(temp, MathImageRenderer.RenderVector).Export(doc, "test");
                    return formula.Fallback && print.FormulaFallbackCount == 1
                        && !FindLogical<TextBlock>(formula.Visual).Text.Contains(marker)
                        && !FindLogical<TextBlock>(printed.Child).Text.Contains(marker) && !html.Contains(marker);
                });
            }
            Check("字面百分号、单位与浓度的化学式保留", delegate
            {
                string html = new HtmlExporter(temp, null).Export(MarkdownParser.Parse(
                    @"$\ce{98% H2SO4}$ $\pu{5 %}$ $\SI{8}{%}$ $z\%$"), "percent");
                return html.Contains("98% H2SO4") && html.Contains("5 %") && html.Contains("}{%}") && html.Contains(@"z\%");
            });
            Check("含跨行注释的井号标题保留完整行内公式，不把普通下一段合并进来", delegate
            {
                var doc = MarkdownParser.Parse("# Data $\\ce{Cl + $q % StudyBlue\n+n$}$\nOrdinary prose");
                string html = new HtmlExporter(temp, MathImageRenderer.RenderVector).Export(doc, doc.FirstHeadingText());
                return doc.Blocks.Count == 2 && doc.Blocks[0].SourceEndLine == 1 && doc.FirstHeadingText() == "Data 公式"
                    && !html.Contains(marker) && html.Contains("Ordinary prose");
            });
            Check("不支持选项的命令不会把后续普通注释当字面百分号", delegate
            {
                foreach (string command in new[] { "ce", "pu", "url", "href", "style", "class", "require", "cssId" })
                {
                    var doc = MarkdownParser.Parse("$$\n\\" + command + "[draft]{2 % StudyBlue\n+4}\\unknownstyle{x}\n$$");
                    string html = new HtmlExporter(temp, MathImageRenderer.RenderVector).Export(doc, "lab");
                    if (html.Contains(marker)) return false;
                }
                return true;
            });
            Check("分享包网页、默认页眉和 PDF 标题书签只使用过滤后的公式说明", delegate
            {
                var doc = MarkdownParser.Parse("Study $\\ce{Br- + $q % StudyBlue\n+n$}$\n====\n\n[TOC]\n\n"
                    + "$$\n\\class{label % StudyBlue\n}{P}\\unknownstyle{x}\n$$\n\nDose $\\SI{15}{%}$.");
                string title = doc.FirstHeadingText();
                string html = new HtmlExporter(temp, MathImageRenderer.RenderVector).Export(doc, title);
                string zip = Path.Combine(temp, "rc2-science.zip");
                new WebBundle().Save(zip, html);
                using (var archive = ZipFile.OpenRead(zip))
                using (var reader = new StreamReader(archive.GetEntry("index.html").Open(), Encoding.UTF8))
                    if (reader.ReadToEnd() != html || html.Contains(marker) || !html.Contains("15%")) return false;
                var options = Options(temp);
                options.PrintMode = true;
                var print = new FlowDocumentRenderer(options).Render(doc);
                var layout = new PaperLayout(print, new Size(710, 810), 54, title, "", true);
                string path = Path.Combine(temp, "rc2-science.pdf");
                PortablePdf.Save(path, layout);
                string pdf = Encoding.ASCII.GetString(File.ReadAllBytes(path));
                string bookmark = BitConverter.ToString(Encoding.BigEndianUnicode.GetBytes(title)).Replace("-", "");
                return !title.Contains(marker) && layout.Headings.Count == 1 && layout.Headings[0].Key == title
                    && pdf.Contains("/Title <FEFF" + bookmark + ">") && layout.Unrendered == 1;
            });
        }

        private static void Rc2ScienceImages(string temp)
        {
            Check("300 DPI 的位图按像素显示，打印保留物理尺寸", delegate
            {
                var image = BitmapSource.Create(720, 360, 300, 300, PixelFormats.Bgr24, null, new byte[720 * 360 * 3], 720 * 3);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(image));
                using (var stream = File.Create(Path.Combine(temp, "dpi300.png"))) enc.Save(stream);
                var doc = MarkdownParser.Parse("![chart](dpi300.png)");
                var options = Options(temp);
                var view = new FlowDocumentRenderer(options).Render(doc);
                var box = (Viewbox)((BlockUIContainer)view.Document.Blocks.FirstBlock).Child;
                box.Measure(new Size(1024, 600));
                options.PrintMode = true;
                var page = new FlowDocumentRenderer(options).Render(doc);
                var print = (Viewbox)((BlockUIContainer)page.Document.Blocks.FirstBlock).Child;
                print.Measure(new Size(1024, 600));
                return Math.Abs(box.DesiredSize.Width - 720) < .5 && Math.Abs(box.DesiredSize.Height - 360) < .5
                    && Math.Abs(print.DesiredSize.Width - 230.4) < .5;
            });
            Check("含透明占位的单式 SVG 保留布局，不画占位字符", delegate
            {
                return new[] { @"a\phantom{q}+b", @"a\hphantom{q}+b", @"a\vphantom{q}+b", @"a\mathstrut+b" }
                    .All(tex => MathImageRenderer.RenderVector(tex, true).DataUri.StartsWith("data:image/svg+xml", StringComparison.Ordinal));
            });
            Check("单式 SVG 包含负坐标，并使深色主题的浅色前景在白底可见", delegate
            {
                var options = Options(temp);
                options.Palette = Palette.Create(true);
                var doc = MarkdownParser.Parse(@"$$\llap{abc}\textcolor{white}{y}$$");
                var v = new FlowDocumentRenderer(options).Render(doc).Formulas.Single().Visual;
                v.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
                v.Arrange(new Rect(v.DesiredSize));
                v.UpdateLayout();
                string xml = MathSvg.TryWriteXml(v, v.RenderSize, options.Palette["Text"]);
                var parsed = new XmlDocument();
                parsed.LoadXml(xml);
                string[] bounds = parsed.DocumentElement.GetAttribute("viewBox").Split(' ');
                return Double.Parse(bounds[0], CultureInfo.InvariantCulture) < 0
                    && !xml.Contains("#ffffff") && !xml.Contains("NaN") && !xml.Contains("Infinity");
            });
        }

        private static void Rc2Bib(string temp)
        {
            const string two = "@book{n1,title={Ref One}}\n@book{n2,title={Ref Two}}\n";
            Check("BibTeX 注释里的孤立双引号不影响后续记录",
                Bibliography.Parse("@comment{Model 12\" display}\n" + two).Entries.Count == 2);
            var broken = Bibliography.Parse("@book{draft,title={Work in progress\n" + two);
            Check("BibTeX 未完成字段之后的独立记录可恢复且计入跳过数", broken.Ignored == 1 && broken.Entries.Count == 2);
            Check("BibTeX 支持字面拼接、转义花括号和常用重音，去除方向控制符", delegate
            {
                var library = Bibliography.Parse("@article{p,title={G{\\\"o}del \\{A\\}} # \" \u202ePart 2\"}");
                return library.Find("p").Description == "Gödel {A} Part 2";
            });
            Check("显式选择的本地 BibTeX 可与允许共享的写句柄共存", delegate
            {
                string file = WriteText(temp, "active.bib", two);
                using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
                    return Bibliography.Load(file).Entries.Count == 2;
            });
            Check("无文献库时原文保留、缺失键去重，代码、链接和转义不计入", delegate
            {
                var doc = MarkdownParser.Parse("文献 [@n1] [@n1] " + '\u0060' + "[@code]" + '\u0060'
                    + @" [[@link]](https://example.invalid) \[@escaped]" + "\n\n|正文|\n|---|\n|[@n2]|");
                var options = Options(temp);
                options.PrintMode = true;
                var print = new FlowDocumentRenderer(options).Render(doc);
                var layout = new PaperLayout(print, new Size(710, 810), 54, "", "", false);
                var exporter = new HtmlExporter(temp, null);
                string html = exporter.Export(doc, "paper");
                return print.Citations.Missing.SetEquals(new[] { "n1", "n2" }) && layout.MissingReferences == 2
                    && exporter.MissingCitationCount == 2 && html.Contains("[@n1] [@n1]") && html.Contains("[@n2]");
            });
            Check("可确认西文编码，取消和错误均保留已载入文献库，源码模式统计缺失键", delegate
            {
                ViewMode original = ReaderApp.Settings.View;
                var responder = ThemedDialog.TestResponder;
                MainWindow window = null;
                try
                {
                    ReaderApp.Settings.View = ViewMode.Source;
                    string path = Path.Combine(temp, "latin.bib");
                    File.WriteAllText(path, "@book{n1,title={Caféine et théine}}", Encoding.GetEncoding(1252));
                    bool choice = false;
                    var library = Bibliography.LoadChecked(path, delegate(DecodedText guess) { choice = true; return 1252; });
                    window = new MainWindow(WriteText(temp, "science-library.md", "[@n1] [@n3]"), null, false);
                    ThemedDialog.TestResponder = delegate { return 0; };
                    int missing = window.ImportBibForTest(WriteText(temp, "valid.bib", two));
                    var previous = window.BibForTest;
                    ThemedDialog.TestResponder = delegate { return -1; };
                    bool cancelled = window.ImportBibForTest(path) == -1 && window.BibForTest == previous;
                    bool failed = window.ImportBibForTest(WriteText(temp, "invalid.bib", "unfinished")) == -1 && window.BibForTest == previous;
                    return choice && library.Find("n1").Description == "Caféine et théine" && missing == 1
                        && window.CurrentViewMode == ViewMode.Source && previous != null && cancelled && failed;
                }
                finally
                {
                    CloseQuietly(window);
                    ThemedDialog.TestResponder = responder;
                    ReaderApp.Settings.View = original;
                }
            });
        }

        private static void Rc2FormulaPosition(string temp)
        {
            Check("化学式的内嵌数学片段不截断外层行内公式", delegate
            {
                var list = Render(@"Na $\ce{H+ + $m$}$ done", temp).Formulas;
                return list.Count == 1 && list[0].Source == @"\ce{H+ + $m$}" && !list[0].Fallback;
            });
            Check("紧凑查找保留函数和化学式括号，支持排版结果的多层上下标",
                FormulaSearch.Compact("z^(g(v))") == "zg(v)" && FormulaSearch.Compact("Ca(OH)₂") == "Ca(OH)2");
            ViewMode original = ReaderApp.Settings.View;
            MainWindow window = null;
            try
            {
                ReaderApp.Settings.View = ViewMode.Split;
                string text = "前文 \\(\n  a + b\n\\) 后文 $p$\n\n| A | B |\n|---|---|\n|$a\\|b$|$r$|\n|末尾\\\\|$t$|";
                window = new MainWindow(WriteText(temp, "inline-spans.md", text), null, false);
                LayoutReadingWindow(window);
                window.LocateFormulaForTest(0, true);
                Check("跨行行内公式选中内容，计算行数时保留首尾换行", window.SourceBoxForTest.SelectedText == "a + b"
                    && window.ScienceForTest.Formulas[0].EndLine == 2);
                window.LocateFormulaForTest(2, true);
                bool escaped = window.SourceBoxForTest.SelectedText == @"a\|b";
                window.LocateFormulaForTest(3, true);
                Check("表格转义竖线前后的公式选中实际源码", escaped && window.SourceBoxForTest.SelectedText == "r");
                window.LocateFormulaForTest(4, true);
                Check("单元格末尾的成对反斜杠不会干扰下一列公式", window.SourceBoxForTest.SelectedText == "t");
            }
            finally
            {
                CloseQuietly(window);
                ReaderApp.Settings.View = original;
            }
        }
    }
}
