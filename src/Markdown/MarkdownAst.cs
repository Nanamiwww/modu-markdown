using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CodexMarkdownReader.Markdown
{
    public enum BlockKind
    {
        Paragraph,
        Heading,
        CodeBlock,
        MathBlock,
        List,
        ListItem,
        Quote,
        Table,
        ThematicBreak
    }

    public enum TableAlign { None, Left, Center, Right }

    /// <summary>A parsed block. Container blocks keep their children in <see cref="Children"/>.</summary>
    public sealed class Block
    {
        public BlockKind Kind;
        public int SourceLine;          // zero-based line in the original text
        public int SourceEndLine;       // zero-based, inclusive

        // Leaf content (paragraph, heading, table cells are parsed separately).
        public List<Inline> Inlines;
        public string RawText;          // code, math source, heading raw text

        // Heading
        public int Level;
        public string Id;

        // Code block
        public string Info;

        // List
        public bool Ordered;
        public int Start = 1;
        public bool Tight = true;
        public char BulletChar;

        // List item
        public bool IsTask;
        public bool TaskChecked;
        public int TaskColumn = -1;    // UTF-16 source offset of the space or x within [ ]

        // Quote alert: NOTE, TIP, IMPORTANT, WARNING, CAUTION or null
        public string AlertKind;

        // Table
        public List<TableAlign> Aligns;
        public List<List<Inline>> HeaderCells;
        public List<List<List<Inline>>> Rows;
        internal List<string> RawHeader;
        internal List<List<string>> RawRows;

        public List<Block> Children = new List<Block>();

        public Block(BlockKind kind, int line)
        {
            Kind = kind;
            SourceLine = line;
            SourceEndLine = line;
        }
    }

    public enum InlineKind
    {
        Text,
        Code,
        Emphasis,
        Strong,
        Strikethrough,
        Link,
        Image,
        Math,
        SoftBreak,
        HardBreak,
        FootnoteRef,
        Subscript,
        Superscript,
        Keyboard,
        Mark
    }

    public sealed class Inline
    {
        public InlineKind Kind;
        public string Text;             // text, code, math source, image alt
        internal string MathLabel;
        internal int MathSourceOffset = -1; // Opening delimiter in the containing block's RawText.
        internal int MathSourceLength; // Includes delimiters and whitespace removed from \(...\).
        internal bool EscapedCitationMark;
        public string Href;             // link / image destination (raw, unresolved)
        public string WikiTarget;       // [[path#heading|alias]], excluding the alias and brackets
        internal int LinkOffset = -1;   // link start in the block's inline source
        public string Title;
        public int FootnoteNumber;      // footnote reference display number
        public int FootnoteOccurrence;
        internal FootnoteDefinition Footnote;
        public string FootnoteId;
        public List<Inline> Children;

        // Levels of nested containers below and including this node (0 for text), -1 until measured.
        // Set while parsing so that the depth limit for emphasis can be checked cheaply.
        internal int CachedHeight = -1;

        // Delimiter bookkeeping used only while parsing emphasis.
        internal char DelimiterChar;
        internal int DelimiterCount;
        internal int DelimiterOriginal;
        internal bool CanOpen;
        internal bool CanClose;
        internal bool IsDelimiter;

        public Inline(InlineKind kind)
        {
            Kind = kind;
        }

        public static Inline MakeText(string value)
        {
            Inline node = new Inline(InlineKind.Text);
            node.Text = value;
            return node;
        }

        public static string PlainText(IEnumerable<Inline> inlines)
        {
            StringBuilder builder = new StringBuilder();
            AppendPlain(builder, inlines);
            return builder.ToString();
        }

        private static void AppendPlain(StringBuilder builder, IEnumerable<Inline> inlines)
        {
            if (inlines == null) return;
            foreach (Inline inline in inlines)
            {
                switch (inline.Kind)
                {
                    case InlineKind.Text:
                    case InlineKind.Code:
                        builder.Append(inline.Text);
                        break;
                    case InlineKind.Math:
                        builder.Append(inline.MathLabel ?? inline.Text);
                        break;
                    case InlineKind.Image:
                        builder.Append(inline.Text);
                        break;
                    case InlineKind.SoftBreak:
                    case InlineKind.HardBreak:
                        builder.Append(' ');
                        break;
                    case InlineKind.FootnoteRef:
                        break;
                    default:
                        AppendPlain(builder, inline.Children);
                        break;
                }
            }
        }
    }

    public sealed class FootnoteDefinition
    {
        public string Id;
        public string Label;
        public int Number;
        public int ReferenceCount;
        private string anchorPrefix = "";
        public List<Block> Blocks = new List<Block>();

        internal string Anchor { get { return anchorPrefix + "fn-" + Number.ToString(CultureInfo.InvariantCulture); } }

        internal string ReferenceAnchor(int occurrence)
        {
            string anchor = anchorPrefix + "fnref-" + Number.ToString(CultureInfo.InvariantCulture);
            return occurrence > 1 ? anchor + "-" + occurrence.ToString(CultureInfo.InvariantCulture) : anchor;
        }

        internal void AvoidHeadingCollisions(HashSet<string> headingIds)
        {
            if (headingIds.Contains(Anchor)) anchorPrefix = "footnote:";
            for (int i = 1; i <= ReferenceCount && anchorPrefix.Length == 0; i++)
                if (headingIds.Contains(ReferenceAnchor(i))) anchorPrefix = "footnote:";
            // The colon cannot occur in a heading slug. Number and occurrence distinguish notes.
        }

        internal string ReturnLabel(int occurrence)
        {
            return ReferenceCount > 1 ? "↩" + occurrence.ToString(CultureInfo.InvariantCulture) : "↩";
        }
    }

    public sealed class LinkReference
    {
        public string Destination;
        public string Title;
    }

    public sealed class HeadingInfo
    {
        public int Level;
        public string Text;
        public string Id;
        public int SourceLine;
        public Block Block;
    }

    public sealed class MarkdownDocument
    {
        internal bool MayDefineMathMacros;
        internal int FrontMatterLines;
        public List<Block> Blocks = new List<Block>();
        public Dictionary<string, LinkReference> References = new Dictionary<string, LinkReference>(StringComparer.Ordinal);
        public Dictionary<string, FootnoteDefinition> Footnotes = new Dictionary<string, FootnoteDefinition>(StringComparer.Ordinal);
        public List<FootnoteDefinition> UsedFootnotes = new List<FootnoteDefinition>();
        public List<HeadingInfo> Headings = new List<HeadingInfo>();

        public string FirstHeadingText()
        {
            foreach (HeadingInfo heading in Headings)
                if (heading.Level == 1 && !String.IsNullOrWhiteSpace(heading.Text)) return heading.Text;
            return Headings.Count > 0 ? Headings[0].Text : null;
        }
    }
}
