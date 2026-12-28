using System;
using System.Collections.Generic;
using System.Text;
using System.Linq;
using CodexMarkdownReader.Rendering;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using CodexMarkdownReader.Markdown;
using MdBlock = CodexMarkdownReader.Markdown.Block;
using MdInline = CodexMarkdownReader.Markdown.Inline;
using Inline = System.Windows.Documents.Inline;

namespace CodexMarkdownReader.UI
{
    // A text block can be round-tripped only when every node is supported. A block
    // containing a citation, image, equation, etc. stays in the source/preview editor.
    internal static class VisualText
    {
        internal static bool Supports(MdBlock block)
        {
            return block != null && (block.Kind == BlockKind.Paragraph || block.Kind == BlockKind.Heading)
                && Supported(block.Inlines);
        }
        private static bool Supported(List<MdInline> nodes)
        {
            if (nodes == null) return false;
            foreach (var n in nodes)
            {
                if (n.Kind == InlineKind.SoftBreak || n.Kind == InlineKind.HardBreak) continue;
                if (n.Kind == InlineKind.Text && !n.EscapedCitationMark)
                {
                    if (n.Text.IndexOfAny(new[]{'[',']'}) >= 0 || new CitationIndex(null).Read(n.Text,true).Any()) return false;
                    continue;
                }
                if (n.Kind != InlineKind.Strong && n.Kind != InlineKind.Emphasis && n.Kind != InlineKind.Strikethrough || !Supported(n.Children)) return false;
            }
            return true;
        }

        private static void Add(InlineCollection parent, List<MdInline> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Kind == InlineKind.Text) parent.Add(new Run(node.Text));
                else if (node.Kind == InlineKind.SoftBreak || node.Kind == InlineKind.HardBreak)
                    parent.Add(new LineBreak { Tag = node.Kind == InlineKind.SoftBreak ? "soft" : "hard" });
                else
                {
                    Span span = node.Kind == InlineKind.Emphasis ? (Span)new Italic() :
                        node.Kind == InlineKind.Strong ? (Span)new Bold() : new Span { TextDecorations=TextDecorations.Strikethrough };
                    Add(span.Inlines,node.Children);
                    parent.Add(span);
                }
            }
        }
        internal static bool Eligible(string raw, MdBlock block)
        {
            if (raw.Length == 0) return true;
            if (!Supports(block) || raw.IndexOfAny(new[]{'[',']','<','>'})>=0 || block.SourceLine != 0) return false;
            int breaks=raw.Replace("\r\n","\n").Replace('\r','\n').Split('\n').Length-1;
            if (block.SourceEndLine != breaks) return false;
            // Setext markers and CJK soft wraps may be suppressed by the reading parser.
            // Such blocks must retain their literal lines when edited.
            return breaks == 0 || breaks == block.Inlines.Count(n=>n.Kind==InlineKind.HardBreak || n.Kind==InlineKind.SoftBreak);
        }

        internal static FlowDocument Create(MdBlock block)
        {
            var p = new Paragraph { Margin = new Thickness(0,6,0,6) };
            if (block != null) Add(p.Inlines,block.Inlines);
            return new FlowDocument(p) { PagePadding = new Thickness(18), ColumnWidth = Double.PositiveInfinity };
        }

        private static bool Struck(Run run)
        {
            for (Inline x=run; x!=null; x=x.Parent as Inline)
                if (x.TextDecorations != null)
                    foreach (var d in x.TextDecorations) if (d.Location == TextDecorationLocation.Strikethrough) return true;
            return false;
        }
        private static void WriteText(StringBuilder output, string text, int mask)
        {
            if (text.Length == 0) return;
            int a = 0, b = text.Length;
            while (a<b && Char.IsWhiteSpace(text[a])) a++;
            while (a<b && Char.IsWhiteSpace(text[b-1])) b--;
            output.Append(text,0,a);
            if (a==b) return;
            if ((mask & 4) != 0) output.Append("~~");
            if ((mask & 1) != 0) output.Append("**");
            if ((mask & 2) != 0) output.Append("*");
            for (int i=a;i<b;i++)
            {
                char c=text[i];
                if (c=='#') {output.Append("\\#");continue;}
                if (c=='&') {output.Append("&amp;");continue;}
                if ("\\*_~[]<>!|$^=`".IndexOf(c)>=0 ||
                    (i==a && "#+->".IndexOf(c)>=0) || (c=='.' && i>0 && Char.IsDigit(text[i-1]))) output.Append('\\');
                output.Append(c);
            }
            if ((mask & 2) != 0) output.Append("*");
            if ((mask & 1) != 0) output.Append("**");
            if ((mask & 4) != 0) output.Append("~~");
            output.Append(text,b,text.Length-b);
        }
        private static IEnumerable<Inline> Leaves(InlineCollection collection)
        {
            foreach (Inline item in collection)
            {
                Span span = item as Span;
                if (span == null) yield return item;
                else foreach (var part in Leaves(span.Inlines)) yield return part;
            }
        }
        internal static string Serialize(FlowDocument doc,int level,string newline)
        {
            var text = new StringBuilder();
            bool first=true;
            foreach (var child in doc.Blocks)
            {
                var p = child as Paragraph;
                if (p==null) throw new InvalidOperationException("请在源码模式编辑列表与表格。");
                if (!first) text.Append(newline).Append(newline);
                if (first && level>0) text.Append('#',level).Append(' ');
                first=false;
                int mask=0;
                var segment=new StringBuilder();
                foreach (Inline inline in Leaves(p.Inlines))
                {
                    var run=inline as Run;
                    if (run!=null)
                    {
                        int style=(run.FontWeight.ToOpenTypeWeight()>=700 ? 1 : 0) |
                            (run.FontStyle==FontStyles.Italic ? 2 : 0) | (Struck(run) ? 4 : 0);
                        if(style!=mask) { WriteText(text,segment.ToString(),mask); segment.Clear(); mask=style; }
                        segment.Append(run.Text);
                    }
                    else if (inline is LineBreak)
                    {
                        WriteText(text,segment.ToString(),mask); segment.Clear();
                        if ((inline.Tag as string)!="soft") text.Append("  ");
                        text.Append(newline);
                    }
                    else throw new InvalidOperationException("请使用源码插入特殊内容。");
                }
                WriteText(text,segment.ToString(),mask);
            }
            return text.ToString();
        }
    }
}
