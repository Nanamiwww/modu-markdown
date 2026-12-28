using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CodexMarkdownReader.Markdown;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        // Transparent range highlights use the actual TextBox geometry. Replacing the
        // glyphs with a second text layout breaks CJK shaping, IME and wrapped selections.
        private sealed class SourceSyntaxLayer : FrameworkElement
        {
            private readonly MainWindow page;
            private readonly TextBox editor;
            private static readonly DependencyProperty ThemeBrush = DependencyProperty.Register(
                "ThemeBrush", typeof(Brush), typeof(SourceSyntaxLayer),
                new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
            private static readonly Regex syntax = new Regex(
                @"(?<heading>^ {0,3}#{1,6}(?:[ \t]+.*|$))" +
                @"|(?<marker>^[ \t]*(?:>|(?:[-*+]|\d{1,8}[.)])[ \t]+(?:\[[ xX]\][ \t]+)?))" +
                @"|(?<code>^(?: {0,3})(?:\x60{3,}|~{3,}).*|\x60[^\x60]+\x60)" +
                @"|(?<math>\$\$.*?\$\$|\$[^\s$](?:[^$\\]|\\.)*\$|\\\(.*?\\\)|\\[A-Za-z]+)" +
                @"|(?<cite>\[(?:@|\^)[^\]]{1,200}\])" +
                @"|(?<link>!?\[[^\]]{0,512}\]\([^)]{1,1024}\)|\[\[[^\]]{1,512}\]\])" +
                @"|(?<em>\*\*[^*]+\*\*|__[^_]+__|~~[^~]+~~|\*[^*]+\*)",
                RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(15));

            internal SourceSyntaxLayer(MainWindow owner)
            {
                page = owner;
                editor = page.source;
                IsHitTestVisible = false;
                ClipToBounds = true;
                SetResourceReference(ThemeBrush, "Text");
                Loaded += delegate { InvalidateVisual(); };
            }

            protected override void OnRender(DrawingContext drawing)
            {
                base.OnRender(drawing);
                if (editor.IsArrangeValid) Paint(drawing);
            }

            internal void Paint(DrawingContext drawing)
            {
                Palette palette = ReaderApp.Palette;
                if (!page.sourceAssist.Syntax || palette == null || palette.IsHighContrast ||
                    editor.ActualWidth < 1 || editor.ActualHeight < 1 || editor.Text.Length == 0) return;
                var clip = new Rect(editor.Margin.Left, 0, editor.ActualWidth, editor.ActualHeight);
                drawing.PushClip(new RectangleGeometry(clip));
                try
                {
                    int at = editor.GetCharacterIndexFromPoint(new Point(editor.Padding.Left + 1, 1), true);
                    if (at < 0) return;
                    int first = page.LogicalLineOf(at), remaining = 256;
                    string text = editor.Text;
                    int block = -1;
                    var doc = page.lastMarkdown;
                    if (doc != null && page.lastMarkdownText == text)
                    {
                        int lo = 0, hi = doc.Blocks.Count;
                        while (lo < hi)
                        {
                            int mid = lo + (hi - lo) / 2;
                            if (doc.Blocks[mid].SourceEndLine < first) lo = mid + 1; else hi = mid;
                        }
                        block = lo;
                    }
                    for (int line = first; line < first + 240 && remaining > 0; line++)
                    {
                        int start = page.LogicalLineStart(line);
                        if (start < 0 || start >= text.Length) break;
                        int end = page.LogicalLineEnd(line);
                        if (start == end || end - start > 8192) continue;
                        Rect r = editor.GetRectFromCharacterIndex(start);
                        if (!r.IsEmpty && r.Top > editor.ActualHeight) break;
                        if (block >= 0)
                        {
                            while (block < doc.Blocks.Count && doc.Blocks[block].SourceEndLine < line) block++;
                            if (block < doc.Blocks.Count && doc.Blocks[block].SourceLine <= line)
                            {
                                var kind = doc.Blocks[block].Kind;
                                if (kind == BlockKind.CodeBlock || kind == BlockKind.MathBlock || kind == BlockKind.Heading)
                                {
                                    Mark(drawing, start, end, palette[kind == BlockKind.CodeBlock ? "AlertTip" :
                                        kind == BlockKind.MathBlock ? "AlertImportant" : "Accent"], false, ref remaining);
                                    continue;
                                }
                            }
                        }
                        foreach (Match token in syntax.Matches(text.Substring(start, end - start)))
                        {
                            if (remaining <= 0) break;
                            string key = token.Groups["math"].Success ? "AlertImportant" :
                                token.Groups["cite"].Success ? "AlertWarning" : token.Groups["code"].Success ? "AlertTip" :
                                token.Groups["link"].Success ? "Link" : token.Groups["em"].Success ? "Modified" : "Accent";
                            int left = start + token.Index;
                            Mark(drawing, left, left + token.Length, palette[key], token.Groups["link"].Success, ref remaining);
                        }
                    }
                }
                catch (RegexMatchTimeoutException) { }
                catch (InvalidOperationException) { }
                catch (ArgumentException) { }
                finally { drawing.Pop(); }
            }

            private void Mark(DrawingContext dc, int start, int end, Brush color, bool underline, ref int remaining)
            {
                if (editor.SelectionLength > 0 && start < editor.SelectionStart + editor.SelectionLength &&
                    end > editor.SelectionStart) return;
                // Split wrapped ranges using actual character rectangles, not visual line
                // numbers (the latter can skip lines at non-default line spacing).
                while (start < end && remaining-- > 0)
                {
                    Rect a = editor.GetRectFromCharacterIndex(start);
                    Rect b = editor.GetRectFromCharacterIndex(end - 1, true);
                    if (a.IsEmpty || b.IsEmpty || a.Top > editor.ActualHeight) return;
                    int stop = end;
                    if (Math.Abs(a.Top - b.Top) > 1)
                    {
                        int lo = start + 1, hi = end;
                        while (lo < hi)
                        {
                            int mid = lo + (hi - lo) / 2;
                            Rect m = editor.GetRectFromCharacterIndex(mid);
                            if (m.IsEmpty || Math.Abs(a.Top - m.Top) > 1) hi = mid;
                            else lo = mid + 1;
                        }
                        stop = lo;
                        b = editor.GetRectFromCharacterIndex(stop - 1, true);
                    }
                    if (!b.IsEmpty && b.Left > a.Left && a.Bottom > 0 && Math.Abs(a.Top - b.Top) <= 1)
                    {
                        double left = editor.Margin.Left + a.Left;
                        var rect = new Rect(left, a.Top, b.Left - a.Left, a.Height);
                        dc.PushOpacity(.14);
                        dc.DrawRoundedRectangle(color, null, rect, 3, 3);
                        dc.Pop();
                        dc.PushOpacity(underline ? .68 : .42);
                        dc.DrawRectangle(color, null, new Rect(left, a.Bottom - 1.3, rect.Width, 1.3));
                        dc.Pop();
                    }
                    start = stop;
                }
            }
        }
    }
}
