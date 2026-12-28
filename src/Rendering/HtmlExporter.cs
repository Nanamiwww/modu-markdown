using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using CodexMarkdownReader.Markdown;

namespace CodexMarkdownReader.Rendering
{
    public sealed class MathImage
    {
        public string DataUri;
        internal string VisibleText;
        public double Width;    // CSS pixels
        public double Height;
        /// <summary>Distance from the formula's baseline to the bottom of the image (aligns inline formulas with the text).</summary>
        public double Depth;
        /// <summary>The equation tag of a displayed formula, e.g. "(1)"; null if none.</summary>
        public string Tag;
    }

    /// <summary>
    /// Exports a parsed document as a single self-contained HTML file: styles are inline,
    /// local images are embedded as data URIs and formulas are embedded as rendered PNGs.
    /// Raw HTML from the Markdown source is escaped, exactly like the preview.
    /// </summary>
    public sealed partial class HtmlExporter
    {
        internal string WrittenHash;
        private readonly string baseDirectory;
        private readonly Func<string, bool, MathImage> mathImage;
        private StringBuilder html;
        private bool documentMayDefineMacros;
        private ResearchNumbers researchNumbers;
        private List<HeadingInfo> headings;
        private int embeddedImages, remoteImages, missingImages;
        internal Func<string, bool> ApproveImage;
        internal Func<string, bool> VerifyImage;
        internal Func<LinkTarget,string> BundleLink;
        internal Func<string, string, string> StoreImage;
        internal bool CompactPhotos;
        internal bool AllowWeb=true;
        internal bool English;
        private readonly Dictionary<string, string> imageSources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, MathImage> formulaImages = new Dictionary<string, MathImage>(StringComparer.Ordinal);
        private long imageChars, cacheChars;
        internal string ResourceDirectory;
        internal int SavedResources { get; private set; }
        private string exportDirectory;
        private readonly SortedSet<string> attachments = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> attachmentPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> portableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string portableDirectory;
        public int AttachmentCount { get { return attachments.Count; } }
        public IEnumerable<string> Attachments { get { return attachments; } }

        /// <summary>Local images written into the file as data URIs.</summary>
        public int EmbeddedImageCount { get { return embeddedImages; } }
        /// <summary>Remote images are kept as plain links (never loaded automatically), like the preview.</summary>
        public int RemoteImageCount { get { return remoteImages; } }
        /// <summary>Images that could not be found or embedded.</summary>
        public int MissingImageCount { get { return missingImages; } }

        /// <param name="mathImage">Returns a rendered image for (latex, isBlock), or null to fall back to the source text.</param>
        public HtmlExporter(string baseDirectory, Func<string, bool, MathImage> mathImage)
        {
            this.baseDirectory = baseDirectory;
            this.mathImage = mathImage;
        }

        public string Export(MarkdownDocument document, string title)
        {
            return Export(document, title, baseDirectory);
        }

        public string Export(MarkdownDocument document, string title, string outputDirectory)
        {
            html = new StringBuilder();
            researchNumbers = new ResearchNumbers();
            documentMayDefineMacros = document.MayDefineMathMacros;
            headings = document.Headings;
            exportDirectory = outputDirectory;
            attachments.Clear();
            attachmentPaths.Clear();
            portableNames.Clear();
            portableDirectory = null;
            embeddedImages = 0; remoteImages = 0; missingImages = 0;
            imageChars = cacheChars = SavedResources = 0;
            imageSources.Clear();
            formulaImages.Clear();
            ResetScience();
            html.Append("<!DOCTYPE html>\n<html lang=\"").Append(English ? "en" : "zh-CN").Append("\">\n<head>\n<meta charset=\"utf-8\">\n");
            html.Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src data: 'self'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'\">\n");
            html.Append("<meta name=\"referrer\" content=\"no-referrer\">\n");
            html.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
            html.Append("<meta name=\"generator\" content=\"墨读 Markdown\">\n");
            html.Append("<title>").Append(TextUtil.HtmlEncode(String.IsNullOrWhiteSpace(title) ? "Markdown 文档" : title)).Append("</title>\n");
            html.Append("<style>\n").Append(Css).Append("\n</style>\n</head>\n<body>\n<main class=\"markdown-body\">\n");
            using (MathContext.Use(MathContext.ForDocument(document)))
            {
                WriteBlocks(document.Blocks, 0);
                if (document.UsedFootnotes.Count > 0)
                {
                    html.Append("<section class=\"footnotes\">\n<hr>\n<ol>\n");
                    foreach (FootnoteDefinition footnote in document.UsedFootnotes)
                    {
                        html.Append("<li id=\"").Append(footnote.Anchor).Append("\">\n");
                        WriteBlocks(footnote.Blocks, 1);
                        for (int i = 1; i <= footnote.ReferenceCount; i++)
                        {
                            html.Append(" <a href=\"#").Append(footnote.ReferenceAnchor(i))
                                .Append("\" class=\"footnote-back\" aria-label=\"返回正文第 ").Append(i).Append(" 处引用\">")
                                .Append(footnote.ReturnLabel(i)).Append("</a>");
                        }
                        html.Append("\n</li>\n");
                    }
                    html.Append("</ol>\n</section>\n");
                }
            }
            WriteBibliography();
            html.Append("</main>\n</body>\n</html>\n");
            return html.ToString();
        }

        internal CodexMarkdownReader.Core.ExportProgress Progress;
        private void WriteBlocks(List<Block> blocks, int depth)
        {
            for (int i=0;i<blocks.Count;i++)
            {
                if (Progress!=null)
                {
                    if (depth==0) Progress.Report(.72*i/blocks.Count,"正在生成网页");
                    else Progress.Check();
                }
                WriteBlock(blocks[i],depth);
            }
        }

        private void WriteBlock(Block block, int depth)
        {
            string anchor=researchNumbers.Next(block);
            if (anchor!=null) html.Append("<div id=\"").Append(anchor).Append("\"></div>");
            switch (block.Kind)
            {
                case BlockKind.Paragraph:
                    if (String.Equals(block.RawText, "[TOC]", StringComparison.OrdinalIgnoreCase) && headings.Count > 0)
                    {
                        html.Append("<nav aria-label=\"目录\">");
                        foreach (var h in headings)
                            html.Append("<div style=\"margin-left:").Append(h.Level - 1).Append("em\"><a href=\"#")
                                .Append(TextUtil.HtmlEncode(h.Id)).Append("\">").Append(TextUtil.HtmlEncode(h.Text)).Append("</a></div>");
                        html.Append("</nav>");
                        break;
                    }
                    html.Append("<p>");
                    WriteInlines(block.Inlines);
                    html.Append("</p>\n");
                    break;
                case BlockKind.Heading:
                    {
                        string tag = "h" + Math.Max(1, Math.Min(6, block.Level)).ToString(CultureInfo.InvariantCulture);
                        html.Append('<').Append(tag);
                        if (!String.IsNullOrEmpty(block.Id)) html.Append(" id=\"").Append(TextUtil.HtmlEncode(block.Id)).Append('"');
                        html.Append('>');
                        WriteInlines(block.Inlines);
                        html.Append("</").Append(tag).Append(">\n");
                        break;
                    }
                case BlockKind.CodeBlock:
                    {
                        string language = (block.Info ?? "").Trim();
                        if (String.Equals(language, "mermaid", StringComparison.OrdinalIgnoreCase))
                        {
                            string graph=LocalDiagram.TryImage(block.RawText);
                            if (graph!=null)
                            {
                                AccountImage(graph);
                                html.Append("<figure style=\"text-align:center;margin:1em 0\"><img alt=\"Mermaid 图表\" style=\"max-width:100%;height:auto\" src=\"")
                                    .Append(graph).Append("\"></figure>\n");
                                break;
                            }
                        }
                        int space = language.IndexOfAny(new char[] { ' ', '\t', '{' });
                        if (space > 0) language = language.Substring(0, space);
                        html.Append("<pre><code");
                        if (language.Length > 0) html.Append(" class=\"language-").Append(TextUtil.HtmlEncode(language)).Append('"');
                        html.Append('>').Append(TextUtil.HtmlEncode(block.RawText)).Append("</code></pre>\n");
                        break;
                    }
                case BlockKind.MathBlock:
                    WriteMathBlock(block.RawText);
                    break;
                case BlockKind.ThematicBreak:
                    html.Append("<hr>\n");
                    break;
                case BlockKind.Quote:
                    if (block.AlertKind != null)
                    {
                        string kind = block.AlertKind.ToLowerInvariant();
                        string label = block.AlertKind == "NOTE" ? "说明" : block.AlertKind == "TIP" ? "提示" : block.AlertKind == "IMPORTANT" ? "重要" : block.AlertKind == "WARNING" ? "警告" : "注意";
                        html.Append("<div class=\"alert alert-").Append(TextUtil.HtmlEncode(kind)).Append("\"><p class=\"alert-title\">").Append(label).Append("</p>\n");
                        WriteBlocks(block.Children, depth);
                        html.Append("</div>\n");
                    }
                    else
                    {
                        html.Append("<blockquote>\n");
                        WriteBlocks(block.Children, depth);
                        html.Append("</blockquote>\n");
                    }
                    break;
                case BlockKind.List:
                    {
                        bool anyTask = false;
                        foreach (Block item in block.Children) if (item.IsTask) { anyTask = true; break; }
                        string tag = block.Ordered ? "ol" : "ul";
                        html.Append('<').Append(tag);
                        if (block.Ordered && block.Start != 1) html.Append(" start=\"").Append(block.Start.ToString(CultureInfo.InvariantCulture)).Append('"');
                        if (anyTask) html.Append(" class=\"task-list\"");
                        html.Append(">\n");
                        foreach (Block item in block.Children)
                        {
                            html.Append("<li>");
                            if (item.IsTask) html.Append("<input type=\"checkbox\" disabled").Append(item.TaskChecked ? " checked" : "").Append("> ");
                            if (block.Tight && item.Children.Count > 0 && item.Children[0].Kind == BlockKind.Paragraph)
                            {
                                WriteInlines(item.Children[0].Inlines);
                                if (item.Children.Count > 1) html.Append('\n');
                                for (int c = 1; c < item.Children.Count; c++)
                                {
                                    if (item.Children[c].Kind == BlockKind.Paragraph) { WriteInlines(item.Children[c].Inlines); html.Append('\n'); }
                                    else WriteBlock(item.Children[c], depth + 1);
                                }
                            }
                            else WriteBlocks(item.Children, depth + 1);
                            html.Append("</li>\n");
                        }
                        html.Append("</").Append(tag).Append(">\n");
                        break;
                    }
                case BlockKind.Table:
                    {
                        html.Append("<div class=\"table-wrap\"><table>\n<thead><tr>");
                        for (int c = 0; c < block.Aligns.Count; c++)
                        {
                            html.Append("<th").Append(AlignAttribute(block.Aligns[c])).Append('>');
                            if (c < block.HeaderCells.Count) WriteInlines(block.HeaderCells[c]);
                            html.Append("</th>");
                        }
                        html.Append("</tr></thead>\n<tbody>\n");
                        foreach (List<List<Inline>> row in block.Rows)
                        {
                            html.Append("<tr>");
                            for (int c = 0; c < block.Aligns.Count; c++)
                            {
                                html.Append("<td").Append(AlignAttribute(block.Aligns[c])).Append('>');
                                if (c < row.Count) WriteInlines(row[c]);
                                html.Append("</td>");
                            }
                            html.Append("</tr>\n");
                        }
                        html.Append("</tbody>\n</table></div>\n");
                        break;
                    }
            }
        }

        private static string AlignAttribute(TableAlign align)
        {
            switch (align)
            {
                case TableAlign.Center: return " style=\"text-align:center\"";
                case TableAlign.Right: return " style=\"text-align:right\"";
                case TableAlign.Left: return " style=\"text-align:left\"";
            }
            return "";
        }

        private void WriteInlines(List<Inline> inlines)
        {
            if (inlines == null) return;
            foreach (Inline inline in inlines) WriteInline(inline);
        }

        private void WriteWrapped(string tag, Inline inline)
        {
            html.Append('<').Append(tag).Append('>');
            WriteInlines(inline.Children);
            html.Append("</").Append(tag).Append('>');
        }

        private void WriteInline(Inline inline)
        {
            string anchor=researchNumbers.Next(inline);
            if (anchor!=null) html.Append("<span id=\"").Append(anchor).Append("\"></span>");
            switch (inline.Kind)
            {
                case InlineKind.Text: WriteScienceText(inline.Text); break;
                case InlineKind.SoftBreak: html.Append('\n'); break;
                case InlineKind.HardBreak: html.Append("<br>\n"); break;
                case InlineKind.Code: html.Append("<code>").Append(TextUtil.HtmlEncode(inline.Text)).Append("</code>"); break;
                case InlineKind.Emphasis: WriteWrapped("em", inline); break;
                case InlineKind.Strong: WriteWrapped("strong", inline); break;
                case InlineKind.Strikethrough: WriteWrapped("del", inline); break;
                case InlineKind.Subscript: WriteWrapped("sub", inline); break;
                case InlineKind.Superscript: WriteWrapped("sup", inline); break;
                case InlineKind.Keyboard:
                    literalDepth++;
                    try { WriteWrapped("kbd", inline); }
                    finally { literalDepth--; }
                    break;
                case InlineKind.Mark: WriteWrapped("mark", inline); break;
                case InlineKind.Math: WriteMath(inline.Text, false); break;
                case InlineKind.FootnoteRef:
                    {
                        string number = inline.FootnoteNumber.ToString(CultureInfo.InvariantCulture);
                        if (literalDepth > 0)
                        {
                            html.Append("<sup class=\"footnote-ref\" id=\"").Append(inline.Footnote.ReferenceAnchor(inline.FootnoteOccurrence))
                                .Append("\">[").Append(number).Append("]</sup>");
                            break;
                        }
                        html.Append("<sup class=\"footnote-ref\"><a id=\"").Append(inline.Footnote.ReferenceAnchor(inline.FootnoteOccurrence))
                            .Append("\" href=\"#").Append(inline.Footnote.Anchor).Append("\">[").Append(number).Append("]</a></sup>");
                        break;
                    }
                case InlineKind.Link:
                    {
                        string href = literalDepth > 0 ? null : ExportHref(inline.Href);
                        if (href == null) { WriteLinkBody(inline); break; }
                        html.Append("<a href=\"").Append(TextUtil.HtmlEncode(href)).Append('"');
                        if (href.StartsWith("http", StringComparison.OrdinalIgnoreCase)) html.Append(" rel=\"noopener noreferrer\"");
                        if (!String.IsNullOrEmpty(inline.Title)) html.Append(" title=\"").Append(TextUtil.HtmlEncode(inline.Title)).Append('"');
                        html.Append('>');
                        WriteLinkBody(inline);
                        html.Append("</a>");
                        break;
                    }
                case InlineKind.Image:
                    WriteImage(inline);
                    break;
            }
        }

        private string ExportHref(string raw)
        {
            LinkTarget target = LinkPolicy.Resolve(raw, baseDirectory);
            switch (target.Kind)
            {
                case LinkKind.Web:
                case LinkKind.Mail: return AllowWeb?target.Uri.AbsoluteUri:null;
                case LinkKind.Anchor: return "#" + Uri.EscapeDataString(target.Fragment ?? "");
                case LinkKind.MarkdownFile:
                case LinkKind.LocalFile:
                case LinkKind.LocalDirectory:
                    if (BundleLink != null)
                    {
                        string local=BundleLink(target);
                        return local==null ? null : local + (String.IsNullOrEmpty(target.Fragment) ? "" : "#" + Uri.EscapeDataString(target.Fragment));
                    }
                    string relative;
                    string source = target.Path.TrimEnd('\\', '/');
                    if (!attachmentPaths.TryGetValue(source, out relative))
                    {
                        string authored = AuthoredPathSuffix(raw);
                        relative = DirectAttachmentPath(source, authored) ?? PortableAttachmentPath(target, authored);
                        if (target.Kind == LinkKind.LocalDirectory) relative += "/";
                        attachmentPaths.Add(source, relative);
                        attachments.Add(relative + "    ←    " + target.Path);
                    }
                    string href = String.Join("/", Array.ConvertAll(relative.Split('/'), Uri.EscapeDataString));
                    return href + (String.IsNullOrEmpty(target.Fragment) ? "" : "#" + Uri.EscapeDataString(target.Fragment));
            }
            return null;
        }

        // Keep only the relative suffix explicitly present in this link. In particular "." and
        // ".." reveal nothing about the actual names of the author's working and parent directories.
        private static string AuthoredPathSuffix(string raw)
        {
            string path = raw.Trim().Trim('<', '>');
            int suffix = path.IndexOfAny(new char[] { '#', '?' });
            if (suffix >= 0) path = path.Substring(0, suffix);
            path = Uri.UnescapeDataString(path).Replace('\\', '/');
            bool rooted = path.StartsWith("/", StringComparison.Ordinal) || path.IndexOf(':') >= 0;
            List<string> parts = new List<string>();
            foreach (string part in path.Split('/'))
            {
                if (part.Length == 0 || part == ".") continue;
                if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
                else parts.Add(part);
            }
            if (parts.Count == 0) return "";
            return rooted ? parts[parts.Count - 1] : String.Join("/", parts.ToArray());
        }

        private string DirectAttachmentPath(string source, string authored)
        {
            if (LinkPolicy.IsDevicePath(exportDirectory) || authored.Length == 0) return null;
            string folder = Path.GetFullPath(exportDirectory).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            if (!source.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) return null;
            string relative = source.Substring(folder.Length).Replace('\\', '/');
            return ("/" + authored).EndsWith("/" + relative, StringComparison.OrdinalIgnoreCase) ? relative : null;
        }

        private string PortableAttachmentPath(LinkTarget target, string authored)
        {
            if (portableDirectory == null)
            {
                // Reserve an unused directory in the export tree, avoiding collisions with existing
                // files or directories and with any direct attachment that already lives there.
                portableDirectory = "attachments";
                for (int suffix = 2; !LinkPolicy.IsDevicePath(exportDirectory); suffix++)
                {
                    string path = Path.Combine(exportDirectory, portableDirectory);
                    if (!Directory.Exists(path) && !File.Exists(path)) break;
                    portableDirectory = "attachments-" + suffix.ToString(CultureInfo.InvariantCulture);
                }
            }
            bool folder = target.Kind == LinkKind.LocalDirectory;
            string name = Path.GetFileName(target.Path.TrimEnd('\\', '/'));
            if (String.IsNullOrEmpty(name) || !("/" + authored).EndsWith("/" + name, StringComparison.OrdinalIgnoreCase))
                name = folder ? "folder" : "file";
            string extension = folder ? "" : Path.GetExtension(name);
            string stem = name.Substring(0, name.Length - extension.Length);
            string candidate = name;
            int index = 2;
            while (!portableNames.Add(candidate))
                candidate = stem + "-" + (index++).ToString(CultureInfo.InvariantCulture) + extension;
            return portableDirectory + "/" + candidate;
        }

        private void WriteImage(Inline inline)
        {
            string alt = TextUtil.HtmlEncode(inline.Text ?? "");
            LinkTarget target = LinkPolicy.Resolve(inline.Href, baseDirectory);
            if (target.Kind == LinkKind.Web)
            {
                // Same rule as the preview: remote images are never fetched automatically. Keep a plain link instead.
                remoteImages++;
                if (literalDepth > 0 || !AllowWeb)
                {
                    html.Append("<span class=\"missing-image\">[远程图片（未内嵌）：").Append(alt.Length > 0 ? alt : "图片").Append("]</span>");
                    return;
                }
                html.Append("<span class=\"missing-image\">[远程图片（未内嵌）：<a href=\"").Append(TextUtil.HtmlEncode(target.Uri.AbsoluteUri))
                    .Append("\" rel=\"noopener noreferrer\">").Append(alt.Length > 0 ? alt : "图片").Append("</a>]</span>");
                return;
            }
            string source = null;
            if (target.Kind == LinkKind.LocalFile && (ApproveImage == null ? InsideDocumentFolder(target.Path) : ApproveImage(target.Path)))
            {
                if (!imageSources.TryGetValue(target.Path, out source))
                {
                    source = ExportImage.ReadChecked(target.Path, CompactPhotos, VerifyImage);
                    if (source!=null && ApproveImage!=null && !ApproveImage(target.Path)) source=null;
                    if (source != null && StoreImage != null)
                    {
                        source = StoreImage(target.Path, source);
                        SavedResources++;
                    }
                    imageSources[target.Path] = source;
                }
            }
            if (source == null)
            {
                missingImages++;
                html.Append("<span class=\"missing-image\">[图片未内嵌：").Append(alt)
                    .Append(target.Kind == LinkKind.LocalFile ? "（无法在清除附带信息后导出）" : "（文件不可用）").Append("]</span>");
                return;
            }
            AccountImage(source);
            if (StoreImage == null) embeddedImages++;
            html.Append("<img src=\"").Append(TextUtil.HtmlEncode(source)).Append("\" alt=\"").Append(alt).Append('"');
            if (!String.IsNullOrEmpty(inline.Title)) html.Append(" title=\"").Append(TextUtil.HtmlEncode(inline.Title)).Append('"');
            html.Append(" loading=\"lazy\">");
        }

        private bool InsideDocumentFolder(string path)
        {
            return !String.IsNullOrEmpty(baseDirectory) && path.StartsWith(Path.GetFullPath(baseDirectory).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private void AccountImage(string data)
        {
            imageChars += data.Length;
            if (imageChars > 96L * 1024 * 1024) throw new InvalidOperationException("内嵌图片和公式已超过 96 MiB，请改用独立图片文件夹或精简文档。");
        }

        private MathImage RenderMath(string source, bool block)
        {
            if (mathImage == null) return null;
            try
            {
                bool reusable = !documentMayDefineMacros && source.IndexOf("\\label", StringComparison.Ordinal) < 0;
                string key = (block ? "D" : "I") + source;
                MathImage image;
                if (reusable && formulaImages.TryGetValue(key, out image)) return image;
                image = mathImage(source, block);
                if (image != null && !String.IsNullOrEmpty(image.DataUri) && reusable && formulaImages.Count < 256 && cacheChars < 8 * 1024 * 1024)
                {
                    formulaImages[key] = image;
                    cacheChars += image.DataUri.Length;
                }
                return image;
            }
            catch { return null; }
        }

        private void WriteMathBlock(string source)
        {
            MathImage image = RenderMath(source, true);
            bool tagged = image != null && !String.IsNullOrEmpty(image.DataUri) && !String.IsNullOrEmpty(image.Tag);
            html.Append(tagged ? "<div class=\"math-block math-tagged\">" : "<div class=\"math-block\">");
            WriteMathImage(source, true, image);
            if (tagged) html.Append("<span class=\"math-tag\">").Append(TextUtil.HtmlEncode(image.Tag)).Append("</span>");
            html.Append("</div>\n");
        }

        private void WriteMath(string source, bool block)
        {
            WriteMathImage(source, block, RenderMath(source, block));
        }

        private void WriteMathImage(string source, bool block, MathImage image)
        {
            string shared = image != null && image.VisibleText != null ? image.VisibleText : TexSource.ForSharing(source, documentMayDefineMacros);
            CountFormula(image, shared);
            string alt = TextUtil.HtmlEncode(shared ?? "公式");
            if (image == null || String.IsNullOrEmpty(image.DataUri))
            {
                if (shared == null)
                {
                    html.Append("<span class=\"math-source\">公式无法排版，已省略可能含注释的源码。</span>");
                    return;
                }
                html.Append(block ? "<code class=\"math-source\">$$ " : "<code class=\"math-source\">$").Append(alt).Append(block ? " $$</code>" : "$</code>");
                return;
            }
            AccountImage(image.DataUri);
            html.Append("<img class=\"").Append(block ? "math math-display" : "math math-inline").Append("\" src=\"").Append(TextUtil.HtmlEncode(image.DataUri))
                .Append("\" width=\"").Append(Math.Ceiling(image.Width).ToString(CultureInfo.InvariantCulture))
                .Append("\" height=\"").Append(Math.Ceiling(image.Height).ToString(CultureInfo.InvariantCulture)).Append('"');
            if (!block) html.Append(" style=\"vertical-align:-").Append(Math.Round(image.Depth, 1).ToString(CultureInfo.InvariantCulture)).Append("px\"");
            html.Append(" alt=\"").Append(alt).Append("\" title=\"").Append(alt).Append("\">");
        }

        // Export the two built-in palettes. Personal font names and colors stay in the reader profile.
        private const string Css = @":root { color-scheme: light dark; --text:#272a2f; --muted:#565d65; --border:#e1e2e1; --code:#f6f6f5; --inline:#edeeee; --accent:#394b5d; --link:#425d77; --quote:#f7f7f6; --bar:#b8c0c6; --bg:#ffffff; --table-heading:#f3f4f4; --stripe:#fafbfb; }
@media screen and (prefers-color-scheme: dark) { :root { --text:#e4e5e7; --muted:#adb1b6; --border:#34373a; --code:#222529; --inline:#303337; --accent:#c1cdd8; --link:#adc3d9; --quote:#222427; --bar:#4b555e; --bg:#1a1c1f; --table-heading:#2a2d31; --stripe:#202326; } img.math { filter: invert(1) hue-rotate(180deg); } }
* { box-sizing: border-box; }
body { margin: 0; background: var(--bg); color: var(--text); font: 16px/1.75 ""Segoe UI"", ""Microsoft YaHei"", ""PingFang SC"", ""Noto Sans CJK SC"", sans-serif; }
.markdown-body { max-width: 860px; margin: 0 auto; padding: 40px 28px 80px; }
h1, h2, h3, h4, h5, h6 { line-height: 1.35; margin: 1.6em 0 0.6em; font-weight: 600; }
h1 { font-size: 1.8em; } h2 { font-size: 1.45em; } h3 { font-size: 1.22em; } h4 { font-size: 1.08em; } h5 { font-size: 1em; } h6 { font-size: .95em; color: var(--muted); }
h1, h2 { padding-bottom: .3em; border-bottom: 1px solid var(--border); }
.markdown-body > :first-child { margin-top: 0; }
p, ul, ol, blockquote, pre, table, .alert { margin: 0 0 1em; }
a { color: var(--link); text-decoration: none; } a:hover { text-decoration: underline; }
a:focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
code, kbd, pre { font-family: ""Cascadia Mono"", Consolas, ""Microsoft YaHei"", monospace; }
code { background: var(--inline); padding: .1em .35em; border-radius: 4px; font-size: .9em; }
pre { background: var(--code); border: 1px solid var(--border); border-radius: 8px; padding: 14px 16px; overflow: auto; line-height: 1.55; }
pre code { background: none; padding: 0; font-size: .88em; }
kbd { border: 1px solid var(--border); border-bottom-width: 2px; border-radius: 4px; padding: 0 .35em; font-size: .85em; }
mark { background: #fff0a0; color: #30280b; }
blockquote { margin-left: 0; padding: .6em 1em; border-left: 3px solid var(--bar); background: var(--quote); color: var(--muted); }
blockquote > :last-child, .alert > :last-child { margin-bottom: 0; }
.alert { padding: .6em 1em; border-left: 3px solid; background: var(--quote); }
.alert-title { font-weight: 600; margin-bottom: .3em; }
.alert-note { border-color: #0969da; } .alert-note .alert-title { color: #0969da; }
.alert-tip { border-color: #1a7f37; } .alert-tip .alert-title { color: #1a7f37; }
.alert-important { border-color: #8250df; } .alert-important .alert-title { color: #8250df; }
.alert-warning { border-color: #9a6700; } .alert-warning .alert-title { color: #9a6700; }
.alert-caution { border-color: #cf222e; } .alert-caution .alert-title { color: #cf222e; }
ul, ol { padding-left: 1.8em; } li + li { margin-top: .2em; } li > p { margin: .3em 0; }
ul.task-list { list-style: none; padding-left: .4em; } ul.task-list input { margin-right: .5em; accent-color: var(--accent); }
.table-wrap { overflow-x: auto; margin-bottom: 1em; } table { border-collapse: collapse; margin: 0; }
th, td { border: 1px solid var(--border); padding: 7px 12px; } th { background: var(--table-heading); font-weight: 600; }
tbody tr:nth-child(even) { background: var(--stripe); }
hr { border: 0; border-top: 1px solid var(--border); margin: 1.8em 0; }
img { max-width: 100%; height: auto; }
img.math { max-width: none; }
.math-block { text-align: center; overflow-x: auto; margin: 0 0 1em; }
.math-tagged { position: relative; padding: 0 4.5em; } .math-tag { position: absolute; right: 0; top: 50%; transform: translateY(-50%); }
code.math-source { white-space: pre-wrap; }
.footnotes { color: var(--muted); font-size: .92em; } .footnote-ref a { font-size: .8em; }
.bibliography { font-size: .94em; overflow-wrap: anywhere; } .bibliography p { margin-bottom: .55em; }
.citation-missing { color: var(--muted); text-decoration: underline dotted; }
.missing-image { color: var(--muted); font-style: italic; }
@media screen and (prefers-color-scheme: dark) { .alert .alert-title { color: var(--text); } }
@media print { :root { color-scheme: light; } img.math { filter: none; max-width: 100%; } .math-block { overflow: visible; } body { background: #fff; color: #000; } .markdown-body { max-width: none; padding: 0; } pre { white-space: pre-wrap; } }";
    }
}
