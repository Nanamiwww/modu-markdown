using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CodexMarkdownReader.UI
{
    // Retain the native TextBox for IME, scrolling, selection, search and clipboard behaviour.
    internal sealed class TextDecorationsLayer : FrameworkElement
    {
        private readonly TextBox box;
        private readonly Palette colors;
        private readonly Regex tokens;
        private readonly Func<int,int> lineOf;
        private readonly Func<int,int> lineStart;
        private static readonly Regex Supported = new Regex(@"^(cs|csharp|c#|c|cpp|c\+\+|java|javascript|js|ts|typescript|python|py|sh|bash|powershell|ps1|sql|json|yaml|yml|r|rust|go)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Code = new Regex(@"(?<comment>//[^\r\n]*|\#[^\r\n]*|--[ \t][^\r\n]*)|(?<str>""(?:\\.|[^""\\\r\n])*""|'(?:\\.|[^'\\\r\n])*')|(?<num>\b(?:0x[\da-f]+|\d+(?:\.\d+)?)\b)|\b(?:async|await|var|new|function|class|public|return|throw|def|import|from|using|namespace|static|const|void|let|int|string|double|bool|true|false|null|none|if|else|elif|for|while|in|try|except|catch|break|continue|print|select|where|join|insert|update|as|fn|func|package)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(60));

        public TextDecorationsLayer(TextBox editor, Palette palette, string language, Func<int,int> lineOf, Func<int,int> lineStart)
        {
            IsHitTestVisible = false;
            ClipToBounds = true;
            box = editor;
            colors = palette;
            tokens = Supported.IsMatch(language ?? "") ? Code : null;
            this.lineOf = lineOf;
            this.lineStart = lineStart;
            // The first arrange can precede TextBox.Loaded, before its line geometry exists.
            Loaded += delegate { InvalidateVisual(); };
            box.Loaded += delegate { InvalidateVisual(); };
            if (lineOf == null) box.SelectionChanged += delegate { InvalidateVisual(); };
            box.TextChanged += delegate { InvalidateVisual(); };
            box.SizeChanged += delegate { InvalidateVisual(); };
            box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(delegate { InvalidateVisual(); }));
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (!box.IsArrangeValid || !box.IsLoaded || box.ActualWidth < 1 || box.LineCount < 1) return;
            Palette p = colors ?? ReaderApp.Palette;
            if (p == null) return;
            Typeface face = new Typeface(box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch);
            double dpi = VisualTreeHelper.GetDpi(box).PixelsPerDip;
            double size = box.FontSize;
            try
            {
                // WPF's line-index helpers can duplicate or omit lines with explicit LineHeight.
                // Use the first visible character and the document's actual logical line starts.
                int at = Math.Max(0, box.GetCharacterIndexFromPoint(new Point(box.Padding.Left + 1, 1), true));
                string code = box.Text ?? "";
                if (lineOf != null)
                {
                    int first = lineOf(at);
                    for (int n = first; n < first + 400; n++)
                    {
                        int start = lineStart(n);
                        if (start < 0 || start > code.Length) break;
                        Rect r = box.GetRectFromCharacterIndex(start);
                        if (r.IsEmpty) continue;
                        if (r.Top > ActualHeight) break;
                        if (r.Bottom < 0) continue;
                        var number = new FormattedText((n + 1).ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                            face, Math.Min(13, size * .86), p["Muted"], dpi);
                        dc.DrawText(number, new Point(ActualWidth - 6 - number.Width, r.Top + (r.Height - number.Height) / 2));
                    }
                    return;
                }
                if (tokens == null || p.IsHighContrast) return;
                int position = at > 0 ? code.LastIndexOf('\n', at - 1) + 1 : 0;
                for (int line = 0; position < code.Length && line < 400; line++)
                {
                    int start = position;
                    int end = code.IndexOf('\n', start);
                    if (end < 0) end = code.Length;
                    position = end + 1;
                    if (end - start > 8192) continue;
                    Rect r = box.GetRectFromCharacterIndex(start);
                    if (r.IsEmpty) continue;
                    if (r.Top > ActualHeight) break;
                    string value = code.Substring(start, end - start).TrimEnd('\r');
                    foreach (Match token in tokens.Matches(value))
                    {
                        int index = start + token.Index;
                        if (box.SelectionLength > 0 && index < box.SelectionStart + box.SelectionLength && index + token.Length > box.SelectionStart) continue;
                        Rect a = box.GetRectFromCharacterIndex(index), z = box.GetRectFromCharacterIndex(index + token.Length - 1, true);
                        if (a.IsEmpty || z.IsEmpty || a.Left < 0 || z.Left > ActualWidth || z.Left <= a.Left) continue;
                        string color = token.Groups["str"].Success ? "Accent" : token.Groups["comment"].Success ? "Muted" :
                            token.Groups["num"].Success ? "AlertImportant" : "AlertNote";
                        var text = new FormattedText(token.Value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, p[color], dpi);
                        if (Math.Abs(text.WidthIncludingTrailingWhitespace - (z.Left - a.Left)) > 2) continue;
                        dc.DrawRectangle(p["CodeBg"], null, new Rect(a.Left, a.Top, z.Left - a.Left, a.Height));
                        dc.DrawText(text, new Point(a.Left, a.Top + (a.Height - text.Height) / 2));
                    }
                }
            }
            catch (RegexMatchTimeoutException) { }
            catch (InvalidOperationException) { }
            catch (ArgumentException) { }
        }
    }
}
