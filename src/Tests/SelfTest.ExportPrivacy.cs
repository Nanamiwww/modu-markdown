using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private const string SyntheticImageNote = "SYNTHETIC_HIDDEN_FIELD";

        private static byte[] ExportedImage(HtmlExporter exporter, string name)
        {
            string html = exporter.Export(MarkdownParser.Parse("![plot](" + name + ")"), "Images");
            Match match = Regex.Match(html, "<img src=\"data:image/[^;]+;base64,([^\"]+)\"");
            return Convert.FromBase64String(match.Groups[1].Value);
        }

        private static void ExportPrivacyChecks(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, "export-image-metadata")).FullName;
            HtmlExporter exporter = new HtmlExporter(folder, MathImageRenderer.Render);
            byte[] pixels = new byte[16 * 8 * 4];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                bool left = (i / 4) % 16 < 8;
                pixels[i + (left ? 2 : 1)] = 255;
                pixels[i + 3] = (byte)(left ? 255 : 128);
            }
            BitmapSource bitmap = BitmapSource.Create(16, 8, 96, 96, PixelFormats.Bgra32, null, pixels, 64);
            var png = new PngBitmapEncoder();
            var text = new BitmapMetadata("png");
            text.SetQuery("/tEXt/{str=Comment}", SyntheticImageNote);
            png.Frames.Add(BitmapFrame.Create(bitmap, null, text, null));
            string pngPath = Path.Combine(folder, "test.png");
            using (Stream stream = File.Create(pngPath)) png.Save(stream);
            File.AppendAllText(pngPath, SyntheticImageNote);
            byte[] cleanPng = ExportedImage(exporter, "test.png");
            using (var stream = new MemoryStream(cleanPng))
            {
                BitmapFrame decoded = BitmapFrame.Create(stream);
                byte[] rgba = new byte[pixels.Length];
                new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0).CopyPixels(rgba, 64, 0);
                Check("HTML 图片清除 PNG 注释和尾部数据，保留像素与透明度",
                    !Encoding.ASCII.GetString(cleanPng).Contains(SyntheticImageNote) && rgba.SequenceEqual(pixels));
            }
            var jpg = new JpegBitmapEncoder();
            var exif = new BitmapMetadata("jpg");
            exif.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
            exif.SetQuery("/app1/ifd/{ushort=315}", SyntheticImageNote);
            jpg.Frames.Add(BitmapFrame.Create(bitmap, null, exif, null));
            using (Stream stream = File.Create(Path.Combine(folder, "test.jpg"))) jpg.Save(stream);
            BitmapSource rotated;
            int width, height;
            Check("预览与导出按同一 EXIF 方向显示", new ImageCache().TryGet(Path.Combine(folder, "test.jpg"), out rotated, out width, out height) &&
                rotated.PixelWidth == 8 && rotated.PixelHeight == 16 && width == 8 && height == 16);
            byte[] cleanJpeg = ExportedImage(exporter, "test.jpg");
            using (var stream = new MemoryStream(cleanJpeg))
            {
                BitmapFrame decoded = BitmapFrame.Create(stream);
                var rgba = new byte[pixels.Length];
                new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0).CopyPixels(rgba, 8 * 4, 0);
                Check("HTML 按 JPEG 的 EXIF 方向旋转像素，去掉作者字段",
                    decoded.PixelWidth == 8 && decoded.PixelHeight == 16 && rgba[2] > rgba[1] &&
                    rgba[rgba.Length - 3] > rgba[rgba.Length - 2] && !Encoding.ASCII.GetString(cleanJpeg).Contains(SyntheticImageNote));
            }
            // Two synthetic transparent frames, with a comment, 100/200 ms delays and two loops.
            byte[] gif = Convert.FromBase64String("R0lGODlhAwACAIEAAAAAAP8AAAAAAAAAACH/C05FVFNDQVBFMi4wAwECAAAh/hZTWU5USEVUSUNfSElEREVOX0ZJRUxEACH5BAkKAAAALAAAAAADAAIAAAgHAAMAGDgwIAAh+QQJFAAAACwAAAAAAwACAIEAAAAA/wAAAAAAAAAICAABBABAEEBAADs=");
            File.WriteAllBytes(Path.Combine(folder, "test.gif"), gif);
            File.AppendAllText(Path.Combine(folder, "test.gif"), SyntheticImageNote);
            byte[] cleanGif = ExportedImage(exporter, "test.gif");
            using (var stream = new MemoryStream(cleanGif))
            {
                var decoded = new GifBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                string bytes = Encoding.ASCII.GetString(cleanGif);
                Check("HTML 清除 GIF 的附加信息并保留动画帧、时序、透明度与循环",
                    decoded.Frames.Count == 2 && !bytes.Contains(SyntheticImageNote) && bytes.Contains("NETSCAPE2.0\u0003\u0001\u0002") &&
                    (ushort)((BitmapMetadata)decoded.Frames[0].Metadata).GetQuery("/grctlext/Delay") == 10 &&
                    (ushort)((BitmapMetadata)decoded.Frames[1].Metadata).GetQuery("/grctlext/Delay") == 20 &&
                    (bool)((BitmapMetadata)decoded.Frames[0].Metadata).GetQuery("/grctlext/TransparencyFlag"));
            }
            File.WriteAllText(Path.Combine(folder, "diagram.svg"), "<svg xmlns='http://www.w3.org/2000/svg'><metadata>" + SyntheticImageNote + "</metadata></svg>");
            string omit = exporter.Export(MarkdownParser.Parse("![diagram](diagram.svg)"), "Diagram");
            Check("未能安全处理的图片给出占位，不回退到原始字节", exporter.MissingImageCount == 1 &&
                omit.Contains("无法在清除附带信息后导出") && !omit.Contains("data:image/") && !omit.Contains(SyntheticImageNote));

            string math = "$\\num{1%" + SyntheticImageNote + "\n23}$ and $\\SI{98}{%}$";
            string rendered = exporter.Export(MarkdownParser.Parse(math), "Math");
            string fallback = exporter.Export(MarkdownParser.Parse("$$\n\\unsupported+x%" + SyntheticImageNote + "\ny\n$$"), "Math");
            string literal = new HtmlExporter(folder, null).Export(MarkdownParser.Parse(
                "$$\n\\ce{98% H2SO4}+\\pu{5 %}+\\SI{3%" + SyntheticImageNote + "\n4}{%}+z\\%\n$$"), "Math");
            MarkdownDocument heading = MarkdownParser.Parse("Heading $x%" + SyntheticImageNote + "\n+y$\n=======");
            Check("HTML 公式的替代文字、回退源码及标题锚点移除注释，保留科学百分号",
                rendered.Contains("alt=\"123\"") && rendered.Contains("98%") && !rendered.Contains(SyntheticImageNote) &&
                fallback.Contains("math-source") && !fallback.Contains(SyntheticImageNote) && !literal.Contains(SyntheticImageNote) &&
                literal.Contains(@"\ce{98% H2SO4}") && literal.Contains(@"\pu{5 %}") && literal.Contains("}{%}") && literal.Contains(@"z\%") &&
                !exporter.Export(heading, heading.FirstHeadingText()).Contains(SyntheticImageNote));
            string define = @"\newcommand{\wrap}[1]{z}";
            string nested = @"\wrap{\ce{1% " + SyntheticImageNote + "\n23}}+\\unsupported";
            string sameBlock = exporter.Export(MarkdownParser.Parse("$$\n" + define + nested + "\n$$"), "Macro");
            MarkdownDocument earlierBlock = MarkdownParser.Parse("$$\n" + define + "\n$$\n\nHeading $" + nested +
                "$\n======\n\n![alt $" + nested + "$](test.png)");
            string headings = exporter.Export(earlierBlock, earlierBlock.FirstHeadingText());
            Check("宏参数中看似化学式的注释不进入回退源码、文档标题、锚点及图片说明",
                !sameBlock.Contains(SyntheticImageNote) && sameBlock.Contains("已省略可能含注释的源码") &&
                !headings.Contains(SyntheticImageNote) && headings.Contains("id=\"heading-公式\"") && headings.Contains("alt=\"alt 公式\""));
            foreach (string opener in new string[] { "$$", @"\[" })
            {
                string closer = opener == "$$" ? "$$" : @"\]";
                string expression = "\\num{1% ignored " + closer + "\n% " + SyntheticImageNote + "\n23}+\\SI{98}{%}";
                string md = opener + "\n" + expression + "\n" + closer + "\n\n$19.99";
                MarkdownDocument parsed = MarkdownParser.Parse(md);
                string html = exporter.Export(parsed, "Sample");
                Check(opener + " 块级公式注释中的伪结尾保持在公式内，保留单位与货币",
                    parsed.Blocks.Count == 2 && parsed.Blocks[0].Kind == BlockKind.MathBlock &&
                    parsed.Blocks[0].RawText == expression && html.Contains("123+98%") &&
                    html.Contains("$19.99") && !html.Contains(SyntheticImageNote));
                string incomplete = opener == "$$" ? @"\si{" : @"\si";
                parsed = MarkdownParser.Parse(opener + "\nx% " + SyntheticImageNote + "\n" + incomplete + "\n" + closer);
                html = exporter.Export(parsed, "Incomplete");
                Check(opener + " 畸形 TeX 的独占行结束符仍封住整个块并移除注释",
                    parsed.Blocks.Count == 1 && parsed.Blocks[0].Kind == BlockKind.MathBlock && !html.Contains(SyntheticImageNote));
                parsed = MarkdownParser.Parse(opener + "\nx% fake " + closer + " % more\n+y\n" +
                    closer + "  % " + SyntheticImageNote + "\n\nafter");
                html = exporter.Export(parsed, "Trailing comment");
                Check(opener + " 分隔符后的行尾注释不占用后续正文", parsed.Blocks.Count == 2 &&
                    parsed.Blocks[0].Kind == BlockKind.MathBlock && parsed.Blocks[0].RawText.EndsWith("+y", StringComparison.Ordinal) &&
                    html.Contains("<p>after</p>") && !html.Contains(SyntheticImageNote));
            }
        }
    }
}
