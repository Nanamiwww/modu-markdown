using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Office312(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, "office312")).FullName;
            Func<string, FormulaInfo> formula = tex => Render("$$\n" + tex + "\n$$", folder).Formulas.Single();
            const string omml = MathOffice.OfficeNamespace;
            const string example = "\\boxed{\\frac{x_i^2}{\\sqrt[3]{y}}}=\\alpha % PRIVATE_COMMENT\n\\label{PRIVATE_KEY}";
            Check("带框公式在 Word 与 MathML 中保留框内分式、根指数及外侧等号", delegate
            {
                var info = formula(example);
                var word = OfficeDocument(MathOffice.Docx(info));
                var ml = OfficeXml(MathOffice.MathML(info));
                XmlNode box = word.GetElementsByTagName("borderBox", omml)[0];
                XmlNode enclosure = ml.GetElementsByTagName("menclose")[0];
                return box.InnerText == "xi23y" && word.InnerText.Contains("α") && enclosure.InnerText == "xi2y3" &&
                    enclosure.Attributes["notation"].Value == "box" && !word.OuterXml.Contains("PRIVATE") && !ml.OuterXml.Contains("PRIVATE");
            });
            Check("上下花括号和说明分层保留，左右方向箭头置于下方", delegate
            {
                var info = formula(@"\underbrace{x+x}_{2}+\overbrace{y+y}^{n}+\underleftarrow{AB}+\underrightarrow{CD}+\underleftrightarrow{EF}+\utilde{z}");
                var word = OfficeDocument(MathOffice.Docx(info));
                var ml = OfficeXml(MathOffice.MathML(info));
                var marks = word.GetElementsByTagName("chr", omml).Cast<XmlNode>().Select(n => n.Attributes["m:val"].Value);
                var positions = word.GetElementsByTagName("pos", omml).Cast<XmlNode>().Select(n => n.Attributes["m:val"].Value);
                return marks.SequenceEqual(new[] { "⏟", "⏞", "←", "→", "↔", "∼" }) &&
                    positions.SequenceEqual(new[] { "bot", "top", "bot", "bot", "bot", "bot" }) &&
                    word.GetElementsByTagName("limLow", omml)[0].LastChild.InnerText == "2" &&
                    word.GetElementsByTagName("limUpp", omml)[0].LastChild.InnerText == "n" &&
                    ml.GetElementsByTagName("mo").Cast<XmlNode>().Count(n => n.Attributes["stretchy"] != null) == 6;
            });
            Check("多行对齐将逐行编号放在最右侧，保留无编号的空位并过滤引用键", delegate
            {
                var info = formula(@"\begin{align}x&=1\tag{A}\label{PRIVATE_A}\\y\\z&=3\tag*{B}\end{align}");
                var word = OfficeDocument(MathOffice.Docx(info));
                var ml = OfficeXml(MathOffice.MathML(info));
                var rows = word.GetElementsByTagName("mr", omml).Cast<XmlNode>().ToList();
                return rows.Count == 3 && rows.All(x => x.ChildNodes.Count == 3) &&
                    rows[0].LastChild.InnerText == "(A)" && rows[1].LastChild.InnerText == "" &&
                    rows[2].LastChild.InnerText == "B" && ml.GetElementsByTagName("mtd").Count == 9 &&
                    ml.GetElementsByTagName("mtable")[0].Attributes["columnalign"].Value == "right left right" &&
                    !word.OuterXml.Contains("PRIVATE") && !ml.OuterXml.Contains("PRIVATE");
            });
            Check("矩阵尾部空格不移动下一行，标签和分隔线不擅自改变矩阵维数", delegate
            {
                var info = formula(@"\begin{matrix}a&b&c\\d\\e&f\end{matrix}");
                var ml = OfficeXml(MathOffice.MathML(info));
                var rows = OfficeDocument(MathOffice.Docx(info)).GetElementsByTagName("mr", omml).Cast<XmlNode>().ToList();
                return rows.Count == 3 && rows.All(x => x.ChildNodes.Count == 3) && rows[1].FirstChild.InnerText == "d" &&
                    rows[1].LastChild.InnerText == "" && ml.GetElementsByTagName("mtd").Count == 9 &&
                    !new FormulaExport(formula(@"\begin{matrix}x\tag{1}\\y\tag{2}\end{matrix}"), Brushes.Black).Available(FormulaFormat.Word);
            });
            Check("中英文说明、粗体和数学变量模式可区分，积分符号不套用斜体变量", delegate
            {
                var info = formula(@"\text{剂量 } \textbf{PLQY}=\int_0^1 x\,\mathrm{d}x");
                var word = OfficeDocument(MathOffice.Docx(info));
                var ml = OfficeXml(MathOffice.MathML(info));
                return ml.GetElementsByTagName("mtext").Count == 2 && ml.GetElementsByTagName("mtext")[1].Attributes["mathvariant"].Value == "bold" &&
                    ml.GetElementsByTagName("mo").Cast<XmlNode>().Single(n => n.InnerText == "∫").Attributes["mathvariant"] == null &&
                    word.GetElementsByTagName("nor", omml).Count == 1 && word.InnerText.Contains("剂量 ");
            });
            Check("PowerPoint 从公式菜单另存单页，原生 OMML 和独立备用图片均可读取", delegate
            {
                var info = formula(example);
                string target = Path.Combine(folder, "menu.pptx"), status = "";
                var menu = FormulaDialog.CreateMenu(null, info, Brushes.Black, s => status = s, null,
                    kind => kind == FormulaFormat.PowerPoint ? target : null);
                OfficeItem(menu, "FormulaSavePowerPoint").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                if (!status.StartsWith("已导出", StringComparison.Ordinal)) return false;
                using (var zip = ZipFile.OpenRead(target))
                {
                    if (zip.Entries.Count != 12) return false;
                    foreach (var file in zip.Entries)
                    {
                        if (file.FullName.EndsWith(".png", StringComparison.Ordinal)) continue;
                        using (var reader = new StreamReader(file.Open()))
                        {
                            string text = reader.ReadToEnd();
                            var xml = OfficeXml(text);
                            if (text.Contains("PRIVATE") || text.Contains("External") || text.Contains("file:") || text.Contains(folder)) return false;
                            if (file.FullName == "ppt/presentation.xml" && xml.GetElementsByTagName("p:sldId").Count != 1) return false;
                            if (file.FullName != "ppt/slides/slide1.xml") continue;
                            if (xml.GetElementsByTagName("a14:m").Count != 1 ||
                                xml.GetElementsByTagName("mc:Choice")[0].Attributes["Requires"].Value != "a14" ||
                                xml.GetElementsByTagName("mc:Fallback").Count != 1 ||
                                xml.GetElementsByTagName("oMath", omml).Count != 1 ||
                                xml.GetElementsByTagName("oMath", omml)[0].OuterXml !=
                                    OfficeDocument(MathOffice.Docx(info)).GetElementsByTagName("oMath", omml)[0].OuterXml) return false;
                        }
                    }
                    using (var input = zip.GetEntry("ppt/media/equation.png").Open())
                    {
                        var image = new PngBitmapDecoder(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                        return image.PixelWidth > 40 && image.PixelHeight > 40 && Math.Abs(image.DpiX - 384) < 1;
                    }
                }
            });
            Check("PowerPoint 复用普通本地路径、新文件原子写入和竞争保护", delegate
            {
                var export = new FormulaExport(formula(@"\ce{^{14}_{6}C}"), Brushes.Black);
                string target = Path.Combine(folder, "race.pptx");
                var progress = new ExportProgress();
                progress.Changed = delegate { if (!File.Exists(target)) File.WriteAllText(target, "external"); };
                try { export.SaveNew(target, FormulaFormat.PowerPoint, progress); return false; } catch (IOException) { }
                try { export.Save(target, FormulaFormat.PowerPoint); return false; } catch (IOException) { }
                try { export.Save(Path.Combine(folder, "other.docx"), FormulaFormat.PowerPoint); return false; } catch (InvalidOperationException) { }
                return File.ReadAllText(target) == "external" && Directory.GetFiles(folder, "*.tmp").Length == 0;
            });
            Check("不可靠转换在选择文件之前禁用，图片仍可用，提示不回显隐藏文字", delegate
            {
                foreach (string tex in new[] { @"x\phantom{PRIVATE}z", @"\cancel{x}", @"\begin{array}{r|r}x&y\end{array}", @"\ce{A <=>> B}" })
                {
                    var info = formula(tex);
                    var menu = FormulaDialog.CreateMenu(null, info, Brushes.Black, null);
                    foreach (string id in new[] { "FormulaSaveWord", "FormulaSavePowerPoint", "FormulaCopyMathML" })
                    {
                        var action = OfficeItem(menu, id);
                        if (action.IsEnabled || action.ToolTip == null || action.ToolTip.ToString().Contains("PRIVATE")) return false;
                    }
                    if (!OfficeItem(menu, "FormulaSaveSvg").IsEnabled) return false;
                    try { new FormulaExport(info, Brushes.Black).Save(Path.Combine(folder, "blocked.pptx"), FormulaFormat.PowerPoint); return false; }
                    catch (NotSupportedException) { }
                }
                return !File.Exists(Path.Combine(folder, "blocked.pptx"));
            });
            Check("Word 中间分隔符受限时 MathML 仍独立可用", delegate
            {
                var export = new FormulaExport(formula(@"\left(a\middle|b\middle\Vert c\right)"), Brushes.Black);
                return !export.Available(FormulaFormat.Word) && !export.Available(FormulaFormat.PowerPoint) && export.Available(FormulaFormat.MathML) &&
                    export.ClipboardData(FormulaFormat.MathML).GetText().Contains("‖");
            });
            Check("MathML Presentation、MathML 与 MIME 数据各自独立，PNG 别名保留透明原件", delegate
            {
                var export = new FormulaExport(formula(example), Brushes.Black);
                var ml = export.ClipboardData(FormulaFormat.MathML);
                string text = ml.GetText();
                if (text.Contains("PRIVATE") || !text.Contains("α")) return false;
                foreach (string type in new[] { "MathML Presentation", "MathML", "application/mathml+xml" })
                {
                    var stream = (MemoryStream)ml.GetData(type, false);
                    if (stream.Position != 0 || stream.CanWrite ||
                        Encoding.UTF8.GetString(stream.ToArray()) != text + (type == "MathML Presentation" ? "\0" : "")) return false;
                    stream.ReadByte();
                }
                var png = export.ClipboardData(FormulaFormat.Png);
                var image = (MemoryStream)png.GetData("image/png", false);
                return png.ContainsImage() && image.ReadByte() == 0x89 && ((MemoryStream)png.GetData("PNG", false)).Position == 0 &&
                    image.ToArray().SequenceEqual(((MemoryStream)png.GetData("PNG", false)).ToArray());
            });
            Check("公式窗口可复位倍率、随窗口适应宽度，独立触发 PowerPoint 导出", delegate
            {
                string file = Path.Combine(folder, "dialog.pptx");
                var dialog = new FormulaDialog(null, formula(@"\underbrace{x+x+x+x+x}_{5}+a+b+c+d+e+f+g"), Brushes.Black,
                    null, kind => kind == FormulaFormat.PowerPoint ? file : null);
                try
                {
                    var panel = (FrameworkElement)dialog.Content;
                    Action<double> resize = w =>
                    {
                        panel.Measure(new Size(w, 355));
                        panel.Arrange(new Rect(0, 0, w, 355));
                        panel.UpdateLayout();
                    };
                    resize(500);
                    var image = FindLogical<Image>(panel);
                    OfficeButton(panel, "FormulaFit").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    double narrow = image.Width;
                    resize(765);
                    if (image.Width <= narrow) return false;
                    OfficeButton(panel, "FormulaZoomReset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    OfficeButton(panel, "FormulaSavePowerPoint").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return Math.Abs(image.Source.Width - image.Width) < 0.01 && File.Exists(file);
                }
                finally { dialog.Close(); }
            });
        }
    }
}
