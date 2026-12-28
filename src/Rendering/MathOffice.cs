using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows.Controls;
using System.Xml;

namespace CodexMarkdownReader.Rendering
{
    // Export the very same tree the reader typeset. This also handles scoped macros,
    // forward references and chemistry without evaluating TeX a second time.
    internal sealed class MathOffice
    {
        internal const string MathMlNamespace = "http://www.w3.org/1998/Math/MathML";
        internal const string OfficeNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/math";
        private const string WordNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private readonly bool word;
        private readonly XmlWriter xml;
        private int nodes, tokens;

        private MathOffice(bool word, XmlWriter xml) { this.word = word; this.xml = xml; }

        private static string Write(FormulaInfo info, bool word)
        {
            var border = info.Visual as Border;
            var root = border == null ? null : border.Child as MathBox;
            if (root == null || info.Fallback) throw new NotSupportedException("公式未排版，无法转换为可编辑结构。");
            var result = new StringBuilder();
            using (var writer = XmlWriter.Create(result, new XmlWriterSettings { OmitXmlDeclaration = true }))
            {
                var output = new MathOffice(word, writer);
                if (word)
                {
                    output.Begin("oMathPara");
                    output.Begin("oMath");
                }
                else
                {
                    output.Begin("math");
                    writer.WriteAttributeString("display", info.Display ? "block" : "inline");
                }
                output.WriteBox(root, 0);
                if (output.tokens == 0) throw new NotSupportedException("该公式没有可转换的可见符号。");
                writer.WriteEndDocument();
            }
            if (result.Length > 2000000) throw new NotSupportedException("公式过大，请分段导出。");
            return result.ToString();
        }

        internal static string MathML(FormulaInfo info) { return Write(info, false); }
        internal static string OfficeMath(FormulaInfo info) { return Write(info, true); }
        internal static byte[] Docx(FormulaInfo info)
        {
            string main = "<w:document xmlns:w=\"" + WordNamespace + "\"><w:body><w:p>" +
                OfficeMath(info) + "</w:p></w:body></w:document>";
            using (var target = new MemoryStream())
            {
                using (var package = new ZipArchive(target, ZipArchiveMode.Create, true))
                {
                    // Just one equation. No core properties, links, macros, embedded
                    // source document, previews, external resources or custom XML.
                    AddPart(package, "[Content_Types].xml",
                        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                        "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
                        "<Override PartName=\"/word/settings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml\"/></Types>");
                    AddPart(package, "_rels/.rels",
                        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
                    AddPart(package, "word/document.xml", main);
                    // Word otherwise opens a minimal package in its legacy compatibility
                    // mode. Keep this one setting explicit, with no machine/user defaults.
                    AddPart(package, "word/_rels/document.xml.rels",
                        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings\" Target=\"settings.xml\"/></Relationships>");
                    AddPart(package, "word/settings.xml", "<w:settings xmlns:w=\"" + WordNamespace + "\"><w:compat>" +
                        "<w:compatSetting w:name=\"compatibilityMode\" w:uri=\"http://schemas.microsoft.com/office/word\" w:val=\"15\"/>" +
                        "</w:compat></w:settings>");
                }
                return target.ToArray();
            }
        }

        internal static void AddPart(ZipArchive archive, string name, string text)
        {
            using (var file = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false)))
                file.Write(text);
        }

        private void Begin(string name)
        {
            if (word) xml.WriteStartElement("m", name, OfficeNamespace);
            else xml.WriteStartElement(name, MathMlNamespace);
        }

        private void End() { xml.WriteEndElement(); }

        private void Property(string name, string value)
        {
            Begin(name);
            xml.WriteAttributeString("m", "val", OfficeNamespace, value);
            End();
        }

        private void Argument(string name, MathBox box, int depth)
        {
            if (word) Begin(name);
            if (box != null) WriteBox(box, depth + 1);
            else if (!word) { Begin("mrow"); End(); }
            if (word) End();
        }

        private void Token(string kind, string text, string style, bool literal = false)
        {
            if (text.Length == 0) return;
            if (!String.IsNullOrWhiteSpace(text)) tokens++;
            if (word)
            {
                Begin("r");
                Begin("rPr");
                // Keep prose runs, punctuation in labels, and CJK in text mode.
                if (literal && style == "p") Property("nor", "1");
                else Property("sty", style);
                End();
                Begin("t");
                if (Char.IsWhiteSpace(text[0]) || Char.IsWhiteSpace(text[text.Length - 1]))
                    xml.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
                xml.WriteString(text);
                End();
                End();
            }
            else
            {
                Begin(kind);
                if (kind == "mi" || style != "p")
                    xml.WriteAttributeString("mathvariant", style == "b" ? "bold" : style == "bi" ? "bold-italic" :
                        style == "i" ? "italic" : "normal");
                xml.WriteString(text);
                End();
            }
        }

        private void Glyph(MathGlyph glyph)
        {
            // Never normalize an entire expression to ASCII. For script, blackboard,
            // fraktur etc. preserve the mathematical Unicode alphabet chosen by WPF.
            string text = glyph.Text, style = "p";
            switch (glyph.Variant)
            {
                case MathVariant.Default: case MathVariant.Roman: case MathVariant.Italic:
                case MathVariant.Bold: case MathVariant.BoldItalic:
                    text = glyph.Original ?? glyph.Text;
                    style = glyph.Variant == MathVariant.Bold ? "b" :
                        glyph.Variant == MathVariant.BoldItalic ? "bi" : glyph.Slanted ? "i" : "p";
                    break;
            }
            if (text.Length == 0) return;
            if (!Equals(glyph.Face, LatexMathLayout.MathFace))
            {
                if (glyph.Face.Weight == System.Windows.FontWeights.Bold) style = glyph.Slanted ? "bi" : "b";
                Token("mtext", text, style, true);
                return;
            }
            string kind = Char.IsDigit(text, 0) ? "mn" : Char.IsLetter(text, 0) ? "mi" : "mo";
            // The layout slants the ink bounds of large integrals for script placement.
            // That does not turn an operator into an italic variable.
            if (kind == "mo" && glyph.Variant == MathVariant.Roman) style = "p";
            if (text.Length > 1 && (text.IndexOf(' ') >= 0 || (kind == "mo" && !Char.IsSurrogatePair(text, 0)))) kind = "mtext";
            Token(kind, text, style);
        }

        private void WriteBox(MathBox box, int depth)
        {
            if (++nodes > 8000 || depth > 80) throw new NotSupportedException("公式过长或嵌套过深，请分段导出。");
            if (box.Opacity != 1) throw Unsupported("含隐藏或半透明内容");
            var row = box as MathRow;
            if (row != null)
            {
                if (!word) Begin("mrow");
                for (int i = 0; i < row.Count; i++)
                {
                    // Empty nuclei immediately before an element represent a leading isotope.
                    var pre = row[i] as MathScripts;
                    if (pre != null && Child(pre, 0).IsEmpty && i + 1 < row.Count && IsPrescriptBase(row[i + 1]))
                        PreScripts(row[++i], pre, depth);
                    else WriteBox(row[i], depth + 1);
                }
                if (!word) End();
                return;
            }
            var glyph = box as MathGlyph;
            if (glyph != null) { Glyph(glyph); return; }
            var gap = box as MathSpace;
            if (gap != null)
            {
                if (word)
                {
                    if (gap.EmWidth > 0) Token("mtext", gap.EmWidth > .5 ? " " : "\u2009", "p");
                }
                else
                {
                    Begin("mspace");
                    xml.WriteAttributeString("width", gap.EmWidth.ToString("0.###", CultureInfo.InvariantCulture) + "em");
                    End();
                }
                return;
            }
            var fraction = box as MathFraction;
            if (fraction != null)
            {
                Begin(word ? "f" : "mfrac");
                if (!fraction.HasBar)
                {
                    if (word) { Begin("fPr"); Property("type", "noBar"); End(); }
                    else xml.WriteAttributeString("linethickness", "0");
                }
                Argument("num", Child(box, 0), depth);
                Argument("den", Child(box, 1), depth);
                End();
                return;
            }
            if (box is MathRadical)
            {
                MathBox index = box.Children.Count == 1 ? null : Child(box, 1);
                Begin(word ? "rad" : index == null ? "msqrt" : "mroot");
                if (word)
                {
                    if (index == null) { Begin("radPr"); Property("degHide", "1"); End(); }
                    Argument("deg", index, depth);
                }
                Argument("e", Child(box, 0), depth);
                if (!word && index != null) Argument("deg", index, depth);
                End();
                return;
            }
            var scripts = box as MathScripts;
            if (scripts != null)
            {
                Begin(word ? scripts.Lower == null ? "sSup" : scripts.Upper == null ? "sSub" : "sSubSup"
                           : scripts.Lower == null ? "msup" : scripts.Upper == null ? "msub" : "msubsup");
                Argument("e", Child(box, 0), depth);
                if (scripts.Lower != null) Argument("sub", scripts.Lower, depth);
                if (scripts.Upper != null) Argument("sup", scripts.Upper, depth);
                End();
                return;
            }
            if (box is MathCentered) { WriteBox(Child(box, 0), depth + 1); return; }
            var delimiter = box as MathDelimiter;
            if (delimiter != null) { if (delimiter.Kind != ".") Token("mo", delimiter.Kind, "p"); return; }
            if (box is MathDelimited) { Delimited(box, depth); return; }
            var table = box as MathTable;
            if (table != null) { Table(table, depth); return; }
            var stack = box as MathUnderOver;
            if (stack != null) { Limits(Child(stack, 0), null, stack.Lower, stack.Upper, depth); return; }
            var arrow = box as MathArrow;
            if (arrow != null) { Limits(null, ArrowSymbol(arrow.Kind), arrow.Lower, arrow.Upper, depth); return; }
            var accent = box as MathAccent;
            if (accent != null) { Accent(accent, depth); return; }
            var enclosure = box as MathEnclosure;
            if (enclosure != null)
            {
                if (enclosure.Kind == "box")
                {
                    Begin(word ? "borderBox" : "menclose");
                    if (!word) xml.WriteAttributeString("notation", "box");
                    Argument("e", Child(enclosure, 0), depth);
                    End();
                    return;
                }
                switch (enclosure.Kind)
                {
                    case "phantom": case "hphantom": case "vphantom": throw Unsupported("含透明占位");
                    case "cancel": case "cancelto": case "bcancel": case "xcancel": case "sout": case "not":
                        throw Unsupported("含划消或叠加符号");
                    case "colorbox": case "fcolorbox": throw Unsupported("含彩色底框");
                    default: throw Unsupported("含重叠或位移排版");
                }
            }
            throw Unsupported();
        }

        private static MathBox Child(MathBox parent, int index) { return (MathBox)parent.Children[index]; }

        private static bool IsPrescriptBase(MathBox box)
        {
            // \mathrm{C} is itself a row. A charged ion may also carry its own
            // right-hand scripts. Never bind a leading script to an operator.
            while (box is MathScripts || (box is MathRow && box.Children.Count == 1)) box = Child(box, 0);
            var glyph = box as MathGlyph;
            return glyph != null && glyph.Text.Length != 0 && Char.IsLetter(glyph.Text, 0);
        }

        private static NotSupportedException Unsupported(string reason = "含无法可靠转换的排版结构")
        {
            return new NotSupportedException("此公式" + reason + "，可导出 SVG 或高清 PNG 保留外观。");
        }

        private void PreScripts(MathBox element, MathScripts scripts, int depth)
        {
            Begin(word ? "sPre" : "mmultiscripts");
            if (!word) { WriteBox(element, depth + 1); Begin("mprescripts"); End(); }
            if (word || scripts.Lower != null) Argument("sub", scripts.Lower, depth);
            else { Begin("none"); End(); }
            if (word || scripts.Upper != null) Argument("sup", scripts.Upper, depth);
            else { Begin("none"); End(); }
            if (word) Argument("e", element, depth);
            End();
        }

        private static string Delimiter(MathBox box, int index)
        {
            string value = ((MathDelimiter)box.Children[index]).Kind;
            return value == "." ? "" : value;
        }

        private void Delimited(MathBox box, int depth)
        {
            int last = box.Children.Count - 1;
            Begin(word ? "d" : "mrow");
            if (word)
            {
                Begin("dPr");
                Property("begChr", Delimiter(box, 0));
                if (last > 2)
                {
                    string middle = Delimiter(box, 2);
                    for (int i = 4; i < last; i += 2)
                        if (Delimiter(box, i) != middle) throw Unsupported("含不同的中间分隔符");
                    Property("sepChr", middle);
                }
                Property("endChr", Delimiter(box, last));
                End();
            }
            for (int i = 0; i <= last; i++)
                if ((i & 1) != 0) Argument("e", Child(box, i), depth);
                else if (!word) Token("mo", Delimiter(box, i), "p");
            End();
        }

        private void Table(MathTable table, int depth)
        {
            if (table.RowCount == 0 || table.HasLines) throw Unsupported("含矩阵分隔线或空表");
            // An equation tag is a visible final column in alignment environments.
            // Do not change the dimensions of a mathematical matrix to hold a tag.
            bool tagged = table.RowTags != null;
            if (tagged && table.Kind != "aligned" && table.Kind != "gathered" &&
                table.Kind != "multline" && table.Kind != "eqnarray") throw Unsupported("含矩阵行内编号");
            int ordinary = 0;
            for (int i = 0; i < table.RowCount; i++) ordinary = Math.Max(ordinary, table.Cells(i).Count);
            int columns = ordinary + (tagged ? 1 : 0);
            if (ordinary == 0 || (word && columns > 64)) throw Unsupported("的矩阵列数超过限制");
            if ((long)columns * table.RowCount > 8000) throw Unsupported("的表格过大");
            Begin(word ? "m" : "mtable");
            var alignment = new StringBuilder();
            if (word) { Begin("mPr"); Property("plcHide", "1"); Begin("mcs"); }
            for (int col = 0; col < columns; col++)
            {
                char code = col == ordinary ? 'r' : table.ColumnAlignment(col);
                string value = code == 'l' ? "left" : code == 'r' ? "right" : "center";
                if (word)
                {
                    Begin("mc"); Begin("mcPr");
                    Property("count", "1"); Property("mcJc", value);
                    End(); End();
                }
                else { if (col != 0) alignment.Append(' '); alignment.Append(value); }
            }
            if (word) { End(); End(); }
            else xml.WriteAttributeString("columnalign", alignment.ToString());
            for (int i = 0; i < table.RowCount; i++)
            {
                Begin(word ? "mr" : "mtr");
                var cells = table.Cells(i);
                for (int col = 0; col < columns; col++)
                {
                    MathBox cell = col == ordinary ? table.RowTags[i] : col < cells.Count ? cells[col] : null;
                    Begin(word ? "e" : "mtd");
                    if (cell != null) WriteBox(cell, depth + 1);
                    End();
                }
                End();
            }
            End();
        }

        private static string ArrowSymbol(string kind)
        {
            switch (kind)
            {
                case "right": return "→";
                case "left": return "←";
                case "leftright": return "↔";
                case "Right": return "⇒";
                case "Left": return "⇐";
                case "LeftRight": return "⇔";
                case "equal": return "=";
                case "mapsto": return "↦";
                case "eq": return "⇌";
                case "arrows": return "⇄";
                default: throw Unsupported("含长短不对称的平衡箭头");
            }
        }

        private void Limits(MathBox body, string arrow, MathBox lower, MathBox upper, int depth)
        {
            if (word)
            {
                if (upper != null) { Begin("limUpp"); Begin("e"); }
                if (lower != null) { Begin("limLow"); Begin("e"); }
            }
            else if (lower != null || upper != null)
                Begin(lower == null ? "mover" : upper == null ? "munder" : "munderover");
            if (body != null) WriteBox(body, depth + 1);
            else Token("mo", arrow, "p");
            if (lower != null) { if (word) End(); Argument("lim", lower, depth); if (word) End(); }
            if (upper != null) { if (word) End(); Argument("lim", upper, depth); if (word) End(); }
            if (!word && (lower != null || upper != null)) End();
        }

        private void Accent(MathAccent accent, int depth)
        {
            string mark;
            bool line = false, bottom = false, group = false;
            switch (accent.Kind)
            {
                case "hat": case "widehat": mark = "\u0302"; break;
                case "tilde": case "widetilde": mark = "\u0303"; break;
                case "vec": case "overrightarrow": mark = "\u20d7"; break;
                case "overleftarrow": mark = "\u20d6"; break;
                case "overleftrightarrow": mark = "\u20e1"; break;
                case "dot": mark = "\u0307"; break;
                case "ddot": mark = "\u0308"; break;
                case "dddot": mark = "\u20db"; break;
                case "ddddot": mark = "\u20dc"; break;
                case "bar": mark = "\u0304"; break;
                case "mathring": mark = "\u030a"; break;
                case "check": case "widecheck": mark = "\u030c"; break;
                case "breve": mark = "\u0306"; break;
                case "grave": mark = "\u0300"; break;
                case "acute": mark = "\u0301"; break;
                case "overline": mark = "¯"; line = true; break;
                case "underline": mark = "_"; line = bottom = true; break;
                case "overbrace": mark = "\u23DE"; group = true; break;
                case "underbrace": mark = "\u23DF"; group = bottom = true; break;
                case "underleftarrow": mark = "←"; group = bottom = true; break;
                case "underrightarrow": mark = "→"; group = bottom = true; break;
                case "underleftrightarrow": mark = "↔"; group = bottom = true; break;
                case "utilde": mark = "∼"; group = bottom = true; break;
                default: throw Unsupported();
            }
            if (word)
            {
                string name = line ? "bar" : group ? "groupChr" : "acc";
                Begin(name);
                Begin(name + "Pr");
                if (!line) Property("chr", mark);
                if (line || group) Property("pos", bottom ? "bot" : "top");
                if (group) Property("vertJc", bottom ? "top" : "bot");
                End();
                Argument("e", Child(accent, 0), depth);
            }
            else
            {
                Begin(bottom ? "munder" : "mover");
                xml.WriteAttributeString(bottom ? "accentunder" : "accent", "true");
                WriteBox(Child(accent, 0), depth + 1);
                Begin("mo");
                if (group || line || accent.Kind.StartsWith("wide", StringComparison.Ordinal) ||
                    accent.Kind.StartsWith("over", StringComparison.Ordinal)) xml.WriteAttributeString("stretchy", "true");
                xml.WriteString(mark);
                End();
            }
            End();
        }
    }
}
