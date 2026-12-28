using System;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace CodexMarkdownReader.Rendering
{
    // Serialize only the geometry that WPF drew. Never copy TeX, filenames, fonts or markup into the SVG.
    internal sealed class MathSvg
    {
        private readonly StringBuilder body = new StringBuilder();
        private int paths;
        private Brush defaultInk;
        private Rect bounds;
        private bool hasInvisibleLayout;
        private DrawingGroup outlines;

        // An independent, vector-only copy for the zoom window and PNG encoder.
        // Drawing the document or a VisualBrush would carry live scroll offsets,
        // dark-mode ink, and possibly a selection or an ancestor's clipping.
        internal static DrawingGroup Snapshot(Visual visual, Size size, Brush defaultInk)
        {
            if (!(size.Width > 0 && size.Height > 0 && size.Width <= 32000 && size.Height <= 16000))
                throw new NotSupportedException("此公式超出图片尺寸限制。");
            var copy = new MathSvg { defaultInk = defaultInk, bounds = new Rect(size), outlines = new DrawingGroup() };
            copy.Walk(visual, Matrix.Identity, true);
            if (copy.paths == 0 || !(copy.bounds.Width <= 32000 && copy.bounds.Height <= 16000))
                throw new NotSupportedException("此公式没有可导出的笔画，或已超出图片尺寸限制。");
            copy.outlines.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(copy.bounds)));
            copy.outlines.Freeze();
            return copy.outlines;
        }

        internal static string TryWrite(Visual visual, Size size, out Rect bounds)
        {
            string xml = Serialize(visual, size, null, out bounds);
            return xml == null ? null : "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(xml));
        }

        // Use the measured preview itself. Its glyphs already contain document-local macro expansions
        // and resolved references. The host's offset in the scrolled document is not part of the SVG.
        internal static string TryWriteXml(Visual visual, Size size, Brush defaultInk = null)
        {
            Rect bounds;
            return Serialize(visual, size, defaultInk, out bounds);
        }

        private static string Serialize(Visual visual, Size size, Brush defaultInk, out Rect bounds)
        {
            bounds = Rect.Empty;
            try
            {
                if (!(size.Width > 0 && size.Height > 0 && size.Width <= 32000 && size.Height <= 16000)) return null;
                var svg = new MathSvg { defaultInk = defaultInk, bounds = new Rect(size) };
                svg.Walk(visual, Matrix.Identity, true);
                if (svg.paths == 0 && !svg.hasInvisibleLayout) return null;
                bounds = svg.bounds;
                if (!(bounds.Width <= 32000 && bounds.Height <= 16000)) return null;
                string xml = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"" + Number(bounds.X) + " " + Number(bounds.Y) +
                    " " + Number(bounds.Width) + " " + Number(bounds.Height) + "\" width=\"" + Number(bounds.Width) +
                    "\" height=\"" + Number(bounds.Height) + "\">" + svg.body + "</svg>";
                return xml;
            }
            catch (Exception) { return null; } // Unsupported effects use the normal rasteriser.
        }

        private static string Number(double value)
        {
            if (Double.IsNaN(value) || Double.IsInfinity(value)) throw new NotSupportedException();
            return value.ToString("0.#####", CultureInfo.InvariantCulture);
        }

        private static Matrix Combine(Transform transform, Matrix parent)
        {
            return transform == null ? parent : Matrix.Multiply(transform.Value, parent);
        }

        private void Walk(Visual node, Matrix parent, bool root = false)
        {
            if (!root)
            {
                if (VisualTreeHelper.GetOpacity(node) == 0) { hasInvisibleLayout = true; return; }
                if (VisualTreeHelper.GetClip(node) != null || VisualTreeHelper.GetOpacity(node) != 1) throw new NotSupportedException();
                Vector offset = VisualTreeHelper.GetOffset(node);
                parent.TranslatePrepend(offset.X, offset.Y);
                parent = Combine(VisualTreeHelper.GetTransform(node), parent);
            }
            Drawing drawing = VisualTreeHelper.GetDrawing(node);
            if (drawing != null) Draw(drawing, parent);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                Walk((Visual)VisualTreeHelper.GetChild(node, i), parent);
        }

        private void Draw(Drawing drawing, Matrix parent)
        {
            DrawingGroup group = drawing as DrawingGroup;
            if (group != null)
            {
                if (group.Opacity == 0) { hasInvisibleLayout = true; return; }
                if (group.ClipGeometry != null || group.Opacity != 1 || group.OpacityMask != null) throw new NotSupportedException();
                foreach (Drawing child in group.Children) Draw(child, Combine(group.Transform, parent));
                return;
            }
            GlyphRunDrawing run = drawing as GlyphRunDrawing;
            if (run != null) { Fill(run.GlyphRun.BuildGeometry(), run.ForegroundBrush, parent, true); return; }
            GeometryDrawing shape = drawing as GeometryDrawing;
            if (shape == null) throw new NotSupportedException();
            if (shape.Brush != null) Fill(shape.Geometry, shape.Brush, parent);
            if (shape.Pen != null) Fill(shape.Geometry.GetWidenedPathGeometry(shape.Pen), shape.Pen.Brush, parent);
        }

        private void Fill(Geometry geometry, Brush brush, Matrix parent, bool glyph = false)
        {
            var ink = brush as SolidColorBrush;
            if (ink == null) throw new NotSupportedException();
            if (ink.Color.A == 0 || geometry == null || geometry.IsEmpty()) return;
            var path = PathGeometry.CreateFromGeometry(geometry);
            Matrix m = Combine(path.Transform, parent);
            // Bounds includes the geometry's own transform. Apply only the ancestor
            // matrix here and keep the original allocation for invisible spacers.
            Rect inkBounds = new MatrixTransform(parent).TransformBounds(path.Bounds);
            if (!inkBounds.IsEmpty)
            {
                inkBounds.Inflate(.25, .25);
                bounds.Union(inkBounds);
            }
            Color c = ink.Color;
            if (defaultInk != null && (Object.ReferenceEquals(brush, defaultInk) ||
                ((glyph || (defaultInk is SolidColorBrush && ((SolidColorBrush)defaultInk).Color == c)) && c.R > 235 && c.G > 235 && c.B > 235)))
                c = Color.FromArgb(c.A, 0x1F, 0x23, 0x28);
            if (++paths > 6000) throw new NotSupportedException("此公式的笔画过多，请分段导出。");
            if (outlines != null)
            {
                path = path.Clone();
                path.Transform = new MatrixTransform(m);
                outlines.Children.Add(new GeometryDrawing(new SolidColorBrush(c) { Opacity = ink.Opacity }, null, path));
                return;
            }
            string figures = path.Figures.ToString(CultureInfo.InvariantCulture);
            if (figures.Contains("NaN") || figures.Contains("Infinity") || figures.Length > 3000000 - body.Length)
                throw new NotSupportedException();
            body.Append("<path fill=\"#").Append(c.R.ToString("x2")).Append(c.G.ToString("x2")).Append(c.B.ToString("x2"))
                .Append("\" fill-opacity=\"").Append(Number(c.A / 255.0 * ink.Opacity))
                .Append("\" fill-rule=\"").Append(path.FillRule == FillRule.EvenOdd ? "evenodd" : "nonzero")
                .Append("\" transform=\"matrix(").Append(Number(m.M11)).Append(' ').Append(Number(m.M12)).Append(' ')
                .Append(Number(m.M21)).Append(' ').Append(Number(m.M22)).Append(' ').Append(Number(m.OffsetX)).Append(' ').Append(Number(m.OffsetY))
                .Append(")\" d=\"").Append(figures).Append("\"/>");
            if (body.Length > 3000000) throw new NotSupportedException();
        }
    }
}
