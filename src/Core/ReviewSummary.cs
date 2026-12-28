using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CodexMarkdownReader.Core
{
    internal enum ReviewFilter { All, Highlight, Underline, Note, Paragraph, Bookmark, Missing }

    internal sealed class ReviewEntry
    {
        internal readonly ReviewMark Mark;
        internal readonly string Snippet;
        internal static readonly string[] Hues = { "金黄", "绿色", "蓝色", "紫色", "红色" };
        internal static readonly string[] Filters = { "全部类型", "高亮", "下划线", "含批注", "段落标记", "书签", "待定位" };

        internal ReviewEntry(ReviewMark mark, string snippet) { Mark = mark; Snippet = snippet; }

        internal static string Describe(ReviewMark mark)
        {
            if (mark.Bookmark) return "书签";
            return Hues[(int)mark.Hue] + (mark.Underline ? "下划线" : "高亮") +
                (mark.Quote.Length == 0 ? " · 段落" : "") + (String.IsNullOrWhiteSpace(mark.Note) ? "" : " · 批注");
        }

        internal string Heading
        {
            get { return (Mark.Line < 0 ? "待定位" : "第 " + (Mark.Line + 1) + " 行") + " · " + Describe(Mark); }
        }

        internal bool Matches(ReviewFilter kind, ReviewHue? hue, string query)
        {
            if (hue.HasValue && (Mark.Bookmark || Mark.Hue != hue.Value)) return false;
            switch (kind)
            {
                case ReviewFilter.Highlight: if (Mark.Bookmark || Mark.Underline) return false; break;
                case ReviewFilter.Underline: if (Mark.Bookmark || !Mark.Underline) return false; break;
                case ReviewFilter.Note: if (Mark.Bookmark || String.IsNullOrWhiteSpace(Mark.Note)) return false; break;
                case ReviewFilter.Paragraph: if (Mark.Bookmark || Mark.Quote.Length != 0) return false; break;
                case ReviewFilter.Bookmark: if (!Mark.Bookmark) return false; break;
                case ReviewFilter.Missing: if (Mark.Line >= 0) return false; break;
            }
            return String.IsNullOrEmpty(query) || Mark.Note.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                Snippet.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || Heading.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    internal sealed class ReviewSummary
    {
        private readonly StringBuilder text = new StringBuilder();
        private int documents, count;

        // Quotes, names, and notes are literal text. A nested fence, image, HTML,
        // Wiki link, etc. from an untrusted document must not become active content.
        private void Literal(string label, string value)
        {
            int longest = 2, run = 0;
            foreach (char ch in value)
            {
                run = ch == '~' ? run + 1 : 0;
                if (run > longest) longest = run;
            }
            string fence = new string('~', longest + 1);
            text.AppendLine(label).AppendLine().AppendLine(fence + "text")
                .AppendLine(value.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", Environment.NewLine))
                .AppendLine(fence).AppendLine();
        }

        internal void Append(string filename, IEnumerable<ReviewEntry> entries, bool names, bool quotes)
        {
            bool first = true;
            foreach (ReviewEntry entry in entries)
            {
                if (first)
                {
                    text.Append("## 文档 ").Append(++documents).AppendLine().AppendLine();
                    if (names) Literal("文件名", Path.GetFileName(filename ?? "未命名文档"));
                    first = false;
                }
                text.Append("### ").Append(++count).Append(". ").AppendLine(entry.Heading).AppendLine();
                if (quotes && (entry.Mark.Line >= 0 || !String.IsNullOrEmpty(entry.Mark.Quote)))
                    Literal(entry.Mark.Quote.Length == 0 ? "段落摘要" : "摘录", entry.Snippet);
                if (!String.IsNullOrWhiteSpace(entry.Mark.Note))
                    Literal(entry.Mark.Bookmark ? "书签名称" : "批注", entry.Mark.Note);
                if (text.Length > TextFileCodec.MaxDocumentBytes) throw new IOException("批注汇总过大，请分批导出。");
            }
        }

        internal string Markdown()
        {
            if (count == 0) throw new InvalidOperationException("所选文档没有符合条件的标记。");
            string markdown = "# 批注汇总" + Environment.NewLine + Environment.NewLine + documents + " 篇文档 · " +
                count + " 条标记" + Environment.NewLine + Environment.NewLine + text;
            CheckSize(markdown);
            return markdown;
        }

        private static void CheckSize(string markdown)
        {
            if (new UTF8Encoding(false, true).GetByteCount(markdown) > TextFileCodec.MaxDocumentBytes)
                throw new IOException("批注汇总超过文档大小上限，请分批导出。");
        }

        internal static ExportTarget NewTarget(string path, IEnumerable<string> opened)
        {
            path = Path.GetFullPath(path);
            if (!String.Equals(Path.GetExtension(path), ".md", StringComparison.OrdinalIgnoreCase) ||
                path.IndexOf(':', Path.GetPathRoot(path).Length) >= 0)
                throw new IOException("请选择一个新的 .md 文件。");
            foreach (string source in opened)
                if (!String.IsNullOrEmpty(source) && String.Equals(Path.GetFullPath(source), path, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("不能覆盖已打开的文档，请另选文件名。");
            // Reject existing files before ExportTarget would read/hash their contents.
            return ExportTarget.NewFile(path);
        }

        internal static void Save(ExportTarget target, string markdown)
        {
            CheckSize(markdown);
            TextFileCodec.WriteAtomic(target.Destination, new UTF8Encoding(false, true).GetBytes(markdown),
                false, new ExportProgress { Target = target });
        }
    }
}
