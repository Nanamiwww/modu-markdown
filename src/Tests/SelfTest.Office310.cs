using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static XmlDocument OfficeXml(string xml)
        {
            var doc = new XmlDocument { XmlResolver = null };
            doc.LoadXml(xml);
            return doc;
        }

        private static XmlDocument OfficeDocument(byte[] bytes)
        {
            using (var input = new MemoryStream(bytes))
            using (var package = new ZipArchive(input, ZipArchiveMode.Read))
            {
                if (package.Entries.Count != 5 || package.GetEntry("[Content_Types].xml") == null ||
                    package.GetEntry("_rels/.rels") == null || package.GetEntry("word/settings.xml") == null ||
                    package.GetEntry("word/_rels/document.xml.rels") == null || package.GetEntry("word/document.xml") == null)
                    throw new InvalidOperationException("DOCX 包结构异常");
                using (var reader = new StreamReader(package.GetEntry("word/_rels/document.xml.rels").Open(), Encoding.UTF8))
                {
                    var relationships = OfficeXml(reader.ReadToEnd()).DocumentElement;
                    if (relationships.ChildNodes.Count != 1 || relationships.FirstChild.Attributes["Target"].Value != "settings.xml" ||
                        relationships.FirstChild.Attributes["TargetMode"] != null)
                        throw new InvalidOperationException("DOCX 设置关系异常");
                }
                using (var reader = new StreamReader(package.GetEntry("word/settings.xml").Open(), Encoding.UTF8))
                {
                    var settings = OfficeXml(reader.ReadToEnd());
                    var mode = settings.GetElementsByTagName("w:compatSetting");
                    if (mode.Count != 1 || mode[0].Attributes["w:name"].Value != "compatibilityMode" || mode[0].Attributes["w:val"].Value != "15")
                        throw new InvalidOperationException("DOCX 兼容模式异常");
                }
                using (var reader = new StreamReader(package.GetEntry("_rels/.rels").Open(), Encoding.UTF8))
                {
                    string relationships = reader.ReadToEnd();
                    if (relationships.Contains("External") || !relationships.Contains("word/document.xml"))
                        throw new InvalidOperationException("DOCX 关系异常");
                }
                using (var reader = new StreamReader(package.GetEntry("word/document.xml").Open(), Encoding.UTF8))
                    return OfficeXml(reader.ReadToEnd());
            }
        }

        private static void Office310(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, "office310")).FullName;
            const string example = "\\frac{x_i^2+\\sqrt[3]{y}}{\\sqrt{2}} % PRIVATE_OS\n=\\alpha\\tag{1}\\label{PRIVATE_KEY}";
            Check("Word 与 MathML 沿用已排版结构，保留分数、根及上下标顺序", delegate
            {
                var info = Render("$$\n" + example + "\n$$", folder).Formulas.Single();
                var math = OfficeXml(MathOffice.MathML(info));
                var word = OfficeDocument(MathOffice.Docx(info));
                var tags = word.GetElementsByTagName("sSubSup", MathOffice.OfficeNamespace)[0];
                return math.DocumentElement.NamespaceURI == MathOffice.MathMlNamespace &&
                    math.GetElementsByTagName("mfrac").Count == 1 && math.GetElementsByTagName("mroot").Count == 1 &&
                    math.GetElementsByTagName("msqrt").Count == 1 && math.GetElementsByTagName("msubsup")[0].InnerText == "xi2" &&
                    word.GetElementsByTagName("oMath", MathOffice.OfficeNamespace).Count == 1 &&
                    word.GetElementsByTagName("f", MathOffice.OfficeNamespace).Count == 1 &&
                    word.GetElementsByTagName("rad", MathOffice.OfficeNamespace).Count == 2 &&
                    tags.ChildNodes[1].LocalName == "sub" && tags.ChildNodes[1].InnerText == "i" &&
                    tags.ChildNodes[2].LocalName == "sup" && tags.ChildNodes[2].InnerText == "2" &&
                    !math.OuterXml.Contains("PRIVATE") && !word.OuterXml.Contains("PRIVATE") && !word.OuterXml.Contains("drawing");
            });
            Check("已定义宏与前向引用只写出结果，不重新解析也不导出定义", delegate
            {
                var render = Render(@"$\newcommand{\ratio}[2]{\frac{#1}{#2}}$ $\ratio{a}{b}=\eqref{PRIVATE_KEY}$

$$z\tag{42}\label{PRIVATE_KEY}$$", folder);
                var info = render.Formulas[1];
                var word = OfficeDocument(MathOffice.Docx(info));
                return word.GetElementsByTagName("f", MathOffice.OfficeNamespace).Count == 1 &&
                    word.InnerText.Contains("(42)") && !word.OuterXml.Contains("PRIVATE") &&
                    !MathOffice.MathML(info).Contains("ratio") && !info.SharedText.Contains("PRIVATE");
            });
            Check("行内小矩阵保留括号、二维单元格和列对齐，非法对齐不静默替换", delegate
            {
                var info = Render(@"$\begin{bsmallmatrix*}[r]1&2\\x&y\end{bsmallmatrix*}$", folder).Formulas.Single();
                var word = OfficeDocument(MathOffice.Docx(info));
                var ml = OfficeXml(MathOffice.MathML(info));
                return word.GetElementsByTagName("mr", MathOffice.OfficeNamespace).Count == 2 &&
                    word.GetElementsByTagName("mcJc", MathOffice.OfficeNamespace)[0].Attributes["m:val"].Value == "right" &&
                    word.GetElementsByTagName("begChr", MathOffice.OfficeNamespace)[0].Attributes["m:val"].Value == "[" &&
                    ml.GetElementsByTagName("mtd").Count == 4 && ml.GetElementsByTagName("mtable")[0].Attributes["columnalign"].Value == "right right" &&
                    Shape(@"\begin{psmallmatrix}a\\b\end{psmallmatrix}").StartsWith(@"\left(", StringComparison.Ordinal) &&
                    FallbackReason(@"\begin{pmatrix*}[invalid]a\end{pmatrix*}") != null;
            });
            Check("核素的质量数和原子序数位于元素左侧，Word 与 MathML 均保留前置上下标", delegate
            {
                var info = Render(@"$\ce{^{14}_{6}C}$", folder).Formulas.Single();
                var script = OfficeDocument(MathOffice.Docx(info)).GetElementsByTagName("sPre", MathOffice.OfficeNamespace)[0];
                return OfficeXml(MathOffice.MathML(info)).GetElementsByTagName("mprescripts").Count == 1 &&
                    script.ChildNodes[0].InnerText == "6" && script.ChildNodes[1].InnerText == "14" && script.ChildNodes[2].InnerText == "C";
            });
            Check("化学键、Unicode 反应箭头、条件和离子电荷可转换", delegate
            {
                var info = Render(@"$$\ce{H\bond{-}H + O2 ⇌[Pt][\Delta] H2O + OH-}$$", folder).Formulas.Single();
                var word = OfficeDocument(MathOffice.Docx(info));
                var ml = OfficeXml(MathOffice.MathML(info));
                return word.InnerText.Contains("⇌") && word.InnerText.Contains("Δ") && word.InnerText.Contains("Pt") &&
                    word.GetElementsByTagName("limLow", MathOffice.OfficeNamespace).Count == 1 &&
                    word.GetElementsByTagName("limUpp", MathOffice.OfficeNamespace).Count == 1 &&
                    ml.GetElementsByTagName("munderover").Count == 1 && ml.GetElementsByTagName("msup").Count == 1 &&
                    Shape(@"\ce{C\bond{=}C}") == Shape(@"\ce{C=C}") && Shape(@"\ce{N\bond{#}N}") == Shape(@"\ce{N#N}") &&
                    Shape(@"\ce{H2→[Pt]H2}") == Shape(@"\ce{H2 ->[Pt] H2}") &&
                    FallbackReason(@"\ce{A ->[Pt B}") != null && FallbackReason(@"\ce{C\bond{~}C}") != null;
            });
            Check("剂量与光谱单位可写常用缩写，斜杠模式括起多项分母", delegate
            {
                return Shape(@"\qty{25}{\keV}") == "25keV" && Shape(@"\qty{365}{\nm}") == "365nm" &&
                    Shape(@"\qty[per-mode=symbol]{1.5}{\mGy\per\minute}") == "1.5mGy/min" &&
                    Shape(@"\si[per-mode=symbol]{\joule\per\mole\per\kelvin}") == "J/(molK)" &&
                    Shape(@"\si[per-mode=fraction]{\metre\per\second\ampere}") == @"frac(mA|s)" &&
                    FallbackReason(@"\si[per-mode=symbol]{\gray\per\per\second}") != null;
            });
            Check("透明占位、隐藏参数、被宏隐藏的内容不进入分享说明及复制源码", delegate
            {
                foreach (string source in new[] { @"x\phantom{PRIVATE}z", @"y\hphantom{PRIVATE}", @"x\vphantom{PRIVATE}",
                    @"\href{PRIVATE}{visible}", @"\class{PRIVATE}{x}", @"\style{PRIVATE}{x}", @"x\label{PRIVATE}",
                    @"\bbox[red,PRIVATE]{x}", @"\smash[PRIVATE]{x}", @"\framebox[PRIVATE]{x}", @"\cfrac[PRIVATE]{a}{b}",
                    @"x\tag{PRIVATE}\tag{2}", @"x\tag*{PRIVATE}\tag*{2}", @"\hskip1em plus 0PRIVATE x", @"\mskip1mu minus 0PRIVATE y",
                    "\\phantom{PRIVATE}% PRIVATE\n+x" })
                {
                    var doc = MarkdownParser.Parse("# Note $" + source + "$\n\n[TOC]");
                    var info = new FlowDocumentRenderer(Options(folder)).Render(doc).Formulas.Single();
                    if (info.Fallback || info.SharedText.Contains("PRIVATE") || doc.FirstHeadingText().Contains("PRIVATE") ||
                        new FormulaExport(info, Brushes.Black).Latex.Contains("PRIVATE") ||
                        new HtmlExporter(folder, MathImageRenderer.RenderVector).Export(doc, doc.FirstHeadingText()).Contains("PRIVATE") ||
                        new HtmlExporter(folder, null).Export(doc, "test").Contains("PRIVATE")) return false;
                }
                var formulas = Render(@"$\def\hide#1{\phantom{#1}}$ $x\hide{PRIVATE}$ $\frac{3}{4}$", folder).Formulas;
                var hidden = formulas[1];
                return !hidden.Fallback && !hidden.SharedText.Contains("PRIVATE") &&
                    !new FormulaExport(hidden, Brushes.Black).Available(FormulaFormat.Latex) &&
                    new FormulaExport(formulas[2], Brushes.Black).Latex == @"\frac{3}{4}";
            });
            Check("多行公式按排版结果保留每行编号，覆盖的标签不进入标题、网页或复制源码", delegate
            {
                var doc = MarkdownParser.Parse(@"# Eq $x\tag{PRIVATE}\tag{2}$

$$\begin{align}a&=b\tag{1}\\c&=d\tag{2}\end{align}$$");
                var formulas = new FlowDocumentRenderer(Options(folder)).Render(doc).Formulas;
                var table = LatexMathLayout.Find<MathTable>(((Border)formulas[1].Visual).Child);
                return formulas.Count == 2 && !formulas[0].Fallback && !formulas[1].Fallback &&
                    table.RowTags.Count == 2 && table.RowTags[0].Describe(false) == "(1)" && table.RowTags[1].Describe(false) == "(2)" &&
                    !new FormulaExport(formulas[0], Brushes.Black).Available(FormulaFormat.Latex) &&
                    !doc.FirstHeadingText().Contains("PRIVATE") &&
                    !new HtmlExporter(folder, MathImageRenderer.RenderVector).Export(doc, doc.FirstHeadingText()).Contains("PRIVATE");
            });
            Check("透明占位、划消与带分隔线的矩阵不伪装成可编辑结构，也不留下空文件", delegate
            {
                string target = Path.Combine(folder, "unsupported.docx");
                foreach (string tex in new[] { @"a\phantom{PRIVATE}b", @"\cancel{x}", @"\begin{array}{r|c}a&b\end{array}", @"\ce{A <=>> B}" })
                {
                    var info = Render("$$" + tex + "$$", folder).Formulas.Single();
                    if (info.Fallback) return false;
                    try { new FormulaExport(info, Brushes.Black).Save(target, FormulaFormat.Word); return false; }
                    catch (NotSupportedException) { }
                    try { MathOffice.MathML(info); return false; }
                    catch (NotSupportedException) { }
                }
                return !File.Exists(target);
            });
            Check("Word、SVG、PNG 均拒绝覆盖，转换后才出现的同名文件和目录也保留", delegate
            {
                var export = new FormulaExport(Render(@"$\frac{a}{b}$", folder).Formulas.Single(), Brushes.Black);
                foreach (var format in new[] { FormulaFormat.Word, FormulaFormat.Svg, FormulaFormat.Png })
                {
                    string ext = format == FormulaFormat.Word ? ".docx" : format == FormulaFormat.Png ? ".png" : ".svg";
                    string target = Path.Combine(folder, "existing" + ext);
                    File.WriteAllText(target, "unchanged");
                    try { export.Save(target, format); return false; } catch (IOException) { }
                    if (File.ReadAllText(target) != "unchanged") return false;
                    string existingFolder = Directory.CreateDirectory(Path.Combine(folder, "directory" + ext)).FullName;
                    try { export.Save(existingFolder, format); return false; } catch (IOException) { }
                    if (!Directory.Exists(existingFolder)) return false;
                    string race = Path.Combine(folder, "race" + ext);
                    var progress = new ExportProgress();
                    progress.Changed = delegate { if (!File.Exists(race)) File.WriteAllText(race, "external"); };
                    try { export.SaveNew(race, format, progress); return false; } catch (IOException) { }
                    if (File.ReadAllText(race) != "external" || Directory.GetFiles(folder, "*.tmp").Length != 0) return false;
                }
                return true;
            });
            Check("无效的 genfrac 样式不给出误导性排版，不发布被忽略的参数", delegate
            {
                var doc = MarkdownParser.Parse(@"$\genfrac{}{}{}{PRIVATE}{1}{2}$");
                var info = new FlowDocumentRenderer(Options(folder)).Render(doc).Formulas.Single();
                return info.Fallback && !info.SharedText.Contains("PRIVATE") && !info.Diagnosis.Contains("PRIVATE") &&
                    !new HtmlExporter(folder, MathImageRenderer.RenderVector).Export(doc, "test").Contains("PRIVATE") &&
                    Shape(@"\genfrac{}{}{}{0}{1}{2}") == "frac(1|2)";
            });
            Check("导出受本地普通文件、扩展名与像素预算限制", delegate
            {
                var info = Render(@"$$\hspace{2000px}\hspace{2000px}\hspace{2000px}abc$$", folder).Formulas.Single();
                var export = new FormulaExport(info, Brushes.Black);
                string wrong = Path.Combine(folder, "wrong.md");
                if (info.Fallback) return false;
                try { export.Save(wrong, FormulaFormat.Word); return false; } catch (InvalidOperationException) { }
                try { export.Save(@"\\localhost\test\file.docx", FormulaFormat.Word); return false; } catch (InvalidOperationException) { }
                try { export.Raster(false); return false; } catch (NotSupportedException) { }
                return !File.Exists(wrong);
            });
            Check("未排版时保留安全的 LaTeX，禁用结构和图片导出", delegate
            {
                var info = Render("$$\n\\unknownstyle{z}% PRIVATE\n$$", folder).Formulas.Single();
                var menu = FormulaDialog.CreateMenu(null, info, Brushes.Black, null);
                return info.Fallback && OfficeItem(menu, "FormulaCopyLatex").IsEnabled &&
                    !OfficeItem(menu, "FormulaSaveWord").IsEnabled && !OfficeItem(menu, "FormulaCopyMathML").IsEnabled &&
                    !OfficeItem(menu, "FormulaCopyPng").IsEnabled && !new FormulaExport(info, Brushes.Black).Latex.Contains("PRIVATE");
            });
            Check("深色主题的高清 PNG 保留负坐标、透明底和可见深色笔画", delegate
            {
                var options = Options(folder);
                options.Palette = Palette.Create(true);
                var info = new FlowDocumentRenderer(options).Render(MarkdownParser.Parse(@"$$\llap{abc}x+\frac{3}{4}$$")).Formulas.Single();
                var export = new FormulaExport(info, options.Palette["Text"]);
                var image = export.Raster(false);
                var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
                image.CopyPixels(pixels, image.PixelWidth * 4, 0);
                bool clear = false, dark = false;
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    clear |= pixels[i + 3] == 0;
                    dark |= pixels[i + 3] == 255 && pixels[i] < 100 && pixels[i + 1] < 100 && pixels[i + 2] < 100;
                }
                return dark && clear && image.PixelWidth > info.Visual.RenderSize.Width * 4 && Math.Abs(image.DpiX - 384) < 1;
            });
            Check("真实窗口公式菜单依次复制四种格式、保存三类文件，隔离剪贴板与对话框", delegate
            {
                MainWindow main = null;
                ViewMode previous = ReaderApp.Settings.View;
                try
                {
                    ReaderApp.Settings.View = ViewMode.Preview;
                    main = new MainWindow(WriteText(folder, "office310.md", "$$\n" + example + "\n$$"), null, false);
                    LayoutReadingWindow(main);
                    var info = main.ScienceForTest.Formulas.Single();
                    DataObject copied = null;
                    string message = "";
                    var menu = FormulaDialog.CreateMenu(main, info, ReaderApp.Palette["Text"], s => message = s, data => copied = data,
                        format => Path.Combine(folder, "item." + (format == FormulaFormat.Word ? "docx" : format == FormulaFormat.Svg ? "svg" : "png")));
                    foreach (string action in new[] { "CopyLatex", "CopyMathML", "CopySvg", "CopyPng", "SaveWord", "SaveSvg", "SavePng" })
                    {
                        copied = null;
                        OfficeItem(menu, "Formula" + action).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        if (!message.StartsWith("已", StringComparison.Ordinal)) throw new InvalidOperationException(action + " " + message);
                        if (action == "CopyLatex" && (copied.GetText().Contains("PRIVATE") || !copied.GetText().Contains(@"\frac"))) return false;
                        if (action == "CopyMathML" && (!copied.GetDataPresent("MathML") || !copied.GetText().Contains("<mfrac"))) return false;
                        if (action == "CopySvg" && (!copied.GetDataPresent("image/svg+xml") || !copied.GetText().Contains("<path"))) return false;
                        if (action == "CopyPng" && (!copied.GetDataPresent("PNG") || !copied.ContainsImage())) return false;
                    }
                    var word = OfficeDocument(File.ReadAllBytes(Path.Combine(folder, "item.docx")));
                    string svg = File.ReadAllText(Path.Combine(folder, "item.svg"));
                    using (var stream = File.OpenRead(Path.Combine(folder, "item.png")))
                    {
                        var image = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                        return !svg.Contains("PRIVATE") && svg.Contains("<path") && !word.OuterXml.Contains("PRIVATE") &&
                            word.InnerText.Contains("α") && Math.Abs(image.DpiX - 384) < 1 && image.PixelHeight > 50;
                    }
                }
                finally { CloseQuietly(main); ReaderApp.Settings.View = previous; }
            });
            Check("放大窗口独立缩放并复用同一套导出命令，原预览节点保持原位", delegate
            {
                var info = Render(@"$\ce{H2O}$", folder).Formulas.Single();
                var original = info.Visual.Parent;
                DataObject copied = null;
                var dialog = new FormulaDialog(null, info, Brushes.Black, data => copied = data);
                try
                {
                    var content = (FrameworkElement)dialog.Content;
                    content.Measure(new Size(620, 430));
                    content.Arrange(new Rect(0, 0, 620, 430));
                    content.UpdateLayout();
                    var image = FindLogical<Image>(content);
                    double old = image.Width;
                    OfficeButton(content, "FormulaZoomIn").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    OfficeButton(content, "FormulaCopyMathML").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return image.Width > old && info.Visual.Parent == original && copied.GetText().Contains("<msub") &&
                        CountAutomationId(content, "FormulaSaveWord") == 1;
                }
                finally { dialog.Close(); }
            });
        }

        private static MenuItem OfficeItem(ContextMenu menu, string id)
        {
            return menu.Items.OfType<MenuItem>().Single(x => AutomationProperties.GetAutomationId(x) == id);
        }

        private static Button OfficeButton(DependencyObject root, string id)
        {
            if (root == null) return null;
            if (root is Button && AutomationProperties.GetAutomationId(root) == id) return (Button)root;
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                var result = OfficeButton(child as DependencyObject, id);
                if (result != null) return result;
            }
            return null;
        }
    }
}
