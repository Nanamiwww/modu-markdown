using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.Rendering
{
    internal enum FormulaFormat { Latex, MathML, Svg, Png, Word, PowerPoint }

    internal sealed class FormulaExport
    {
        private readonly FormulaInfo info;
        private readonly Brush normalInk;
        private DrawingGroup artwork;
        private bool checkedOffice, checkedMathMl;
        private string officeIssue, mathMlIssue;

        internal FormulaExport(FormulaInfo info, Brush normalInk)
        {
            this.info = info;
            this.normalInk = normalInk;
        }

        // SearchSource is the original TeX filtered by TexSource.ForSharing.
        // SharedText can be a verbal description instead of valid TeX.
        internal string Latex { get { return info.SearchSource ?? ""; } }

        internal bool Available(FormulaFormat format)
        {
            return UnavailableReason(format) == null;
        }

        // Menus are built lazily when a formula is selected. Check only the
        // structure here, without rendering images or holding a second document.
        internal string UnavailableReason(FormulaFormat format)
        {
            if (format == FormulaFormat.Latex)
                return String.IsNullOrWhiteSpace(Latex) ? "此公式可能含隐藏参数、宏或有歧义的注释，请在原文中查看。" : null;
            if (info.Fallback) return "此公式未能排版，请先检查源码。";
            if (format == FormulaFormat.Word || format == FormulaFormat.PowerPoint)
            {
                if (!checkedOffice) { officeIssue = StructureIssue(true); checkedOffice = true; }
                return officeIssue;
            }
            if (format == FormulaFormat.MathML)
            {
                if (!checkedMathMl) { mathMlIssue = StructureIssue(false); checkedMathMl = true; }
                return mathMlIssue;
            }
            return null;
        }

        private string StructureIssue(bool office)
        {
            try
            {
                if (office) MathOffice.OfficeMath(info);
                else MathOffice.MathML(info);
                return null;
            }
            catch (NotSupportedException ex) { return ex.Message; }
            catch (ArgumentException) { return "此公式含无法写入 XML 的字符，请检查原文。"; }
            catch (System.Xml.XmlException) { return "此公式无法写入 XML，请检查原文。"; }
        }

        private FrameworkElement Prepare()
        {
            FrameworkElement visual = info.Visual;
            if (info.Fallback || visual == null) throw new NotSupportedException("请先修正未排版的公式。");
            // A source-only document or the formula browser may have no live preview.
            if (!visual.IsArrangeValid || !visual.IsMeasureValid || visual.RenderSize.IsEmpty ||
                visual.RenderSize.Width <= 0 || visual.RenderSize.Height <= 0)
            {
                visual.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
                visual.Arrange(new Rect(visual.DesiredSize));
            }
            visual.UpdateLayout();
            return visual;
        }

        internal DrawingGroup Artwork()
        {
            if (artwork == null)
            {
                var visual = Prepare();
                artwork = MathSvg.Snapshot(visual, visual.RenderSize, normalInk);
            }
            return artwork;
        }

        private string Svg()
        {
            var visual = Prepare();
            string result = MathSvg.TryWriteXml(visual, visual.RenderSize, normalInk);
            if (result == null) throw new NotSupportedException("此公式超出 SVG 的图形或尺寸限制，可尝试高清 PNG。");
            return result;
        }

        internal BitmapSource Raster(bool white)
        {
            DrawingGroup drawing = Artwork();
            Rect bounds = drawing.Bounds;
            const int scale = 4;
            int width = (int)Math.Ceiling(bounds.Width * scale), height = (int)Math.Ceiling(bounds.Height * scale);
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384 || (long)width * height > 12000000)
                throw new NotSupportedException("高清 PNG 超出尺寸限制，可改用 SVG。");
            var image = new DrawingVisual();
            using (var dc = image.RenderOpen())
            {
                if (white) dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, (double)width / scale, (double)height / scale));
                dc.PushTransform(new TranslateTransform(-bounds.Left, -bounds.Top));
                dc.DrawDrawing(drawing);
                dc.Pop();
            }
            var result = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            result.Render(image);
            result.Freeze();
            return result;
        }

        internal byte[] Png()
        {
            using (var target = new MemoryStream())
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(Raster(false)));
                encoder.Save(target);
                return target.ToArray();
            }
        }

        // Separate preparation from the one explicit user action that writes
        // the system clipboard. Do not publish source metadata or a file path.
        internal DataObject ClipboardData(FormulaFormat format)
        {
            string issue = UnavailableReason(format);
            if (issue != null) throw new NotSupportedException(issue);
            var data = new DataObject();
            switch (format)
            {
                case FormulaFormat.Latex:
                    data.SetText(Latex);
                    break;
                case FormulaFormat.MathML:
                    string ml = MathOffice.MathML(info);
                    byte[] bytes = Encoding.UTF8.GetBytes(ml);
                    data.SetData("MathML Presentation", new MemoryStream(Encoding.UTF8.GetBytes(ml + "\0"), false), false);
                    data.SetData("MathML", new MemoryStream(bytes, false), false);
                    data.SetData("application/mathml+xml", new MemoryStream(bytes, false), false);
                    data.SetText(ml);
                    break;
                case FormulaFormat.Svg:
                    string svg = Svg();
                    data.SetData("image/svg+xml", new MemoryStream(Encoding.UTF8.GetBytes(svg), false), false);
                    data.SetText(svg);
                    break;
                case FormulaFormat.Png:
                    byte[] png = Png();
                    data.SetData("PNG", new MemoryStream(png, false), false);
                    data.SetData("image/png", new MemoryStream(png, false), false);
                    // Older applications ignore PNG alpha, then composite black
                    // against black. Offer an opaque bitmap as their fallback.
                    data.SetImage(Raster(true));
                    break;
                default: throw new ArgumentOutOfRangeException("format");
            }
            return data;
        }

        internal void Save(string path, FormulaFormat format)
        {
            SaveNew(path, format, new ExportProgress());
        }

        internal void SaveNew(string path, FormulaFormat format, ExportProgress progress)
        {
            string ext = format == FormulaFormat.Svg ? ".svg" : format == FormulaFormat.Png ? ".png" :
                format == FormulaFormat.Word ? ".docx" : format == FormulaFormat.PowerPoint ? ".pptx" : null;
            if (ext == null || !String.Equals(Path.GetExtension(path), ext, StringComparison.OrdinalIgnoreCase)
                || !LinkPolicy.IsOrdinaryPath(path))
                throw new InvalidOperationException("请使用相应扩展名并保存到普通的本地文件。");
            // Reserve the no-overwrite policy before potentially expensive conversion.
            // A later arrival at this path must also win, including after staging.
            progress.Target = ExportTarget.NewFile(path);
            byte[] content = format == FormulaFormat.Word ? MathOffice.Docx(info) :
                format == FormulaFormat.PowerPoint ? FormulaPresentation.Create(info, this) :
                format == FormulaFormat.Png ? Png() : new UTF8Encoding(false).GetBytes(Svg());
            TextFileCodec.WriteAtomic(path, content, false, progress);
        }
    }
}
