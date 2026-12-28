using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Rendering
{
    // A deliberately limited Mermaid reader. It understands text and geometry only.
    // Unrecognised statements invalidate the entire drawing so no source is silently lost.
    internal sealed partial class LocalDiagram
    {
        private static readonly LocalDiagram Day = new LocalDiagram(false), Night = new LocalDiagram(true);
        private readonly Brush Paper, Ink, Muted, Indigo, Lavender, Blue, Ice, Amber, Sand, Light, DoneLine, DoneFill;

        private LocalDiagram(bool dark)
        {
            var palette = Palette.Create(dark);
            Paper = palette["PreviewBg"];
            Ink = palette["Text"];
            Muted = palette["Muted"];
            Indigo = palette["Accent"];
            Lavender = palette["AccentSoft"];
            DoneLine = ColorBrush(dark ? 0xbda987 : 0x755e39);
            DoneFill = ColorBrush(dark ? 0x3c352b : 0xf4efe4);
            Blue = ColorBrush(dark ? 0xa6b4c2 : 0x55697c);
            Ice = ColorBrush(dark ? 0x2b333c : 0xf2f4f6);
            Amber = ColorBrush(dark ? 0xe3ac63 : 0x945005);
            Sand = ColorBrush(dark ? 0x49351e : 0xfff2d9);
            Light = palette["Border"];
        }
        private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

        private static Brush ColorBrush(int rgb)
        {
            var b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            b.Freeze();
            return b;
        }

        internal static FrameworkElement TryRender(string raw, bool print, double width, double height, bool dark = false)
        {
            var drawing = (!print && dark ? Night : Day).Make(raw);
            if (drawing == null) return null;
            var image = new Image { Source = new DrawingImage(drawing), Width = drawing.Bounds.Width,
                Height = drawing.Bounds.Height, Stretch = Stretch.Fill, SnapsToDevicePixels = true };
            var box = new Viewbox { Child = image, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Center };
            if (width > 0 && !Double.IsInfinity(width)) box.MaxWidth = width;
            if (height > 0 && !Double.IsInfinity(height)) box.MaxHeight = height;
            AutomationProperties.SetName(box, "Mermaid 图表");
            AutomationProperties.SetHelpText(box, AccessibleDiagramText(raw));
            if (!print) box.ToolTip = "离线绘制的图表，可在源码区查看或编辑";
            return box;
        }

        private static string AccessibleDiagramText(string raw)
        {
            var rows = new List<string>();
            foreach (string row in raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                if (!row.TrimStart().StartsWith("%%", StringComparison.Ordinal)) rows.Add(row);
            return String.Join("\n", rows).Trim();
        }

        internal static string TryImage(string raw)
        {
            var drawing = Day.Make(raw);
            if (drawing == null) return null;
            try
            {
                double w = drawing.Bounds.Width, h = drawing.Bounds.Height;
                double scale = Math.Min(2, Math.Min(4096 / Math.Max(w, h), Math.Sqrt(8000000 / (w * h))));
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.PushTransform(new ScaleTransform(scale, scale));
                    dc.DrawDrawing(drawing);
                    dc.Pop();
                }
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale),
                    96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using (var buffer = new MemoryStream())
                {
                    png.Save(buffer);
                    return "data:image/png;base64," + Convert.ToBase64String(buffer.ToArray());
                }
            }
            catch (Exception) { return null; }
        }

        private DrawingGroup Make(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw) || raw.Length > 20000) return null;
            try
            {
                var rows = new List<string>();
                foreach (string original in raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                {
                    string line = original.Trim();
                    if (line.Length == 0) continue;
                    if (line.StartsWith("%%{", StringComparison.Ordinal) || line.Length > 1200 || rows.Count >= 180) return null;
                    if (!line.StartsWith("%%", StringComparison.Ordinal)) rows.Add(line);
                }
                if (rows.Count == 0) return null;
                var group = new DrawingGroup();
                using (var dc = group.Open())
                {
                    if (rows[0] == "sequenceDiagram") Sequence(dc, rows);
                    else if (rows[0] == "gantt") Gantt(dc, rows);
                    else Flow(dc, rows);
                }
                if (group.Bounds.IsEmpty || group.Bounds.Width > 5000 || group.Bounds.Height > 5000 ||
                    group.Bounds.Left < -0.01 || group.Bounds.Top < -0.01) return null;
                group.Freeze();
                return group;
            }
            catch (Exception) { return null; }
        }

        private static void Require(bool valid)
        {
            if (!valid) throw new FormatException();
        }

        private void Sheet(DrawingContext dc, double width, double height)
        {
            Require(width <= 5000 && height <= 5000 && width > 0 && height > 0);
            dc.DrawRoundedRectangle(Paper, null, new Rect(0, 0, width, height), 9, 9);
            dc.DrawRoundedRectangle(null, new Pen(Light, 1), new Rect(0.5, 0.5, width - 1, height - 1), 9, 9);
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
        }

        private static FormattedText Label(string value, double width, double size, Brush color, bool bold = false)
        {
            Require(!String.IsNullOrWhiteSpace(value) && value.Length <= 240);
            var face = new Typeface(ReaderTypography.Body, FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
            var ft = new FormattedText(value, Chinese, FlowDirection.LeftToRight, face, size, color, 1.0);
            ft.MaxTextWidth = width;
            Require(ft.Height <= 140);
            return ft;
        }

        private static void Center(DrawingContext dc, FormattedText label, double x, double y)
        {
            label.TextAlignment = TextAlignment.Center;
            dc.DrawText(label, new Point(x - label.MaxTextWidth / 2, y - label.Height / 2));
        }

        private static Pen Stroke(Brush ink, double width = 1.5, bool dashed = false)
        {
            var pen = new Pen(ink, width) { LineJoin = PenLineJoin.Round };
            if (dashed) pen.DashStyle = new DashStyle(new double[] { 4, 3 }, 0);
            return pen;
        }

        private static void Poly(DrawingContext dc, Brush fill, Pen stroke, params Point[] points)
        {
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(points[0], fill != null, fill != null);
                for (int i = 1; i < points.Length; ++i) g.LineTo(points[i], true, false);
            }
            shape.Freeze();
            dc.DrawGeometry(fill, stroke, shape);
        }

        private static void Arrow(DrawingContext dc, Point from, Point to, Brush color, bool open = false)
        {
            Vector end = to - from;
            if (!(end.LengthSquared > 0) || Double.IsInfinity(end.LengthSquared)) return;
            end.Normalize();
            Vector side = new Vector(-end.Y, end.X);
            Point a = to - end * 8 + side * 4, b = to - end * 8 - side * 4;
            Poly(dc, open ? null : color, Stroke(color, 1.3), a, to, b);
        }

        private static void Diamond(DrawingContext dc, double x, double y, double w, double h, Brush fill, Brush line)
        {
            Poly(dc, fill, Stroke(line), new Point(x, y - h / 2), new Point(x + w / 2, y),
                new Point(x, y + h / 2), new Point(x - w / 2, y));
        }
    }
}
