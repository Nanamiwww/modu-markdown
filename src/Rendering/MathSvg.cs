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

        internal static string TryWrite(Visual visual, Size size)
        {
            try
            {
                var svg = new MathSvg();
                svg.Walk(visual, Matrix.Identity);
                if (svg.paths == 0) return null;
                string xml = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 " + Number(size.Width) + " " + Number(size.Height) +
                    "\" width=\"" + Number(size.Width) + "\" height=\"" + Number(size.Height) + "\">" + svg.body + "</svg>";
                return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(xml));
            }
            catch (Exception) { return null; } // Unsupported effects use the normal rasteriser.
        }

        private static string Number(double value) { return value.ToString("0.#####", CultureInfo.InvariantCulture); }

        private static Matrix Combine(Transform transform, Matrix parent)
        {
            return transform == null ? parent : Matrix.Multiply(transform.Value, parent);
        }

        private void Walk(Visual node, Matrix parent)
        {
            if (VisualTreeHelper.GetClip(node) != null || VisualTreeHelper.GetOpacity(node) != 1) throw new NotSupportedException();
            Vector offset = VisualTreeHelper.GetOffset(node);
            parent.TranslatePrepend(offset.X, offset.Y);
            parent = Combine(VisualTreeHelper.GetTransform(node), parent);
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
                if (group.ClipGeometry != null || group.Opacity != 1 || group.OpacityMask != null) throw new NotSupportedException();
                foreach (Drawing child in group.Children) Draw(child, Combine(group.Transform, parent));
                return;
            }
            GlyphRunDrawing run = drawing as GlyphRunDrawing;
            if (run != null) { Fill(run.GlyphRun.BuildGeometry(), run.ForegroundBrush, parent); return; }
            GeometryDrawing shape = drawing as GeometryDrawing;
            if (shape == null) throw new NotSupportedException();
            if (shape.Brush != null) Fill(shape.Geometry, shape.Brush, parent);
            if (shape.Pen != null) Fill(shape.Geometry.GetWidenedPathGeometry(shape.Pen), shape.Pen.Brush, parent);
        }

        private void Fill(Geometry geometry, Brush brush, Matrix parent)
        {
            var ink = brush as SolidColorBrush;
            if (ink == null) throw new NotSupportedException();
            if (ink.Color.A == 0 || geometry == null || geometry.IsEmpty()) return;
            var path = PathGeometry.CreateFromGeometry(geometry);
            Matrix m = Combine(path.Transform, parent);
            Color c = ink.Color;
            body.Append("<path fill=\"#").Append(c.R.ToString("x2")).Append(c.G.ToString("x2")).Append(c.B.ToString("x2"))
                .Append("\" fill-opacity=\"").Append(Number(c.A / 255.0 * ink.Opacity))
                .Append("\" fill-rule=\"").Append(path.FillRule == FillRule.EvenOdd ? "evenodd" : "nonzero")
                .Append("\" transform=\"matrix(").Append(Number(m.M11)).Append(' ').Append(Number(m.M12)).Append(' ')
                .Append(Number(m.M21)).Append(' ').Append(Number(m.M22)).Append(' ').Append(Number(m.OffsetX)).Append(' ').Append(Number(m.OffsetY))
                .Append(")\" d=\"").Append(path.Figures.ToString(CultureInfo.InvariantCulture)).Append("\"/>");
            if (++paths > 6000 || body.Length > 3000000) throw new NotSupportedException();
        }
    }
}
