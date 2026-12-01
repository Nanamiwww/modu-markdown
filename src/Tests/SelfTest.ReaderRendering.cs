using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Controls;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void ReaderRenderingChecks(string temp)
        {
            string source = Path.Combine(temp, "manuscript");
            string assets = Path.Combine(source, "assets");
            string output = Path.Combine(temp, "exports");
            Directory.CreateDirectory(assets);
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(assets, "data #%.csv"), "time,value\n0,123");
            WritePng(Path.Combine(assets, "plot.png"), 16, 8);
            string markdown;
            using (StreamReader reader = new StreamReader(typeof(SelfTest).Assembly.GetManifestResourceStream("ReaderRendering.md"), Encoding.UTF8))
                markdown = reader.ReadToEnd();

            MarkdownDocument document = MarkdownParser.Parse(markdown);
            RenderResult preview = new FlowDocumentRenderer(Options(source)).Render(document);
            List<string> values = new List<string>();
            foreach (System.Windows.Documents.Block block in preview.Document.Blocks)
            {
                MathBox number = FindLogical<MathBox>(block);
                if (number != null) values.Add(LatexMathLayout.Describe(number, false));
            }
            Check("预览行内和块级公式分别排成 123 和 456", String.Join(",", values.ToArray()) == "123,456");

            string[] code = { "all:\n\t@echo ok", "nested:\n\t@echo nested" };
            bool copied = preview.CodeBoxes.Count == code.Length;
            for (int i = 0; copied && i < code.Length; i++)
            {
                TextBox box = preview.CodeBoxes[i];
                Button copy = FindLogical<Button>(box.Parent);
                copied = box.Text.Replace("\r\n", "\n") == code[i] && copy != null && (string)copy.CommandParameter == code[i];
            }
            Check("顶层与嵌套引用列表中的 Makefile：预览和复制按钮保留行首 Tab", copied);
            Check("预览为每次脚注引用注册独立返回位置", preview.Anchors.ContainsKey("fnref-1") && preview.Anchors.ContainsKey("fnref-1-2"));

            HtmlExporter exporter = new HtmlExporter(source, MathImageRenderer.Render);
            string html = exporter.Export(document, "round trip", output);
            MathImage expected = MathImageRenderer.Render(@"\num{123}", false);
            MathImage displayed = MathImageRenderer.Render(@"\num{456}", true);
            Check("完整文档导出的行内和块级公式图片分别与 123 和 456 相同",
                expected != null && displayed != null && html.Contains(expected.DataUri) && html.Contains(displayed.DataUri));
            Check("导出的 Makefile 保留两段代码的原始 Tab", html.Contains(code[0]) && html.Contains(code[1]));
            Check("HTML 脚注引用 id 唯一并分别提供返回链接",
                html.Contains("id=\"fnref-1\"") && html.Contains("id=\"fnref-1-2\"") &&
                html.Contains("href=\"#fnref-1\"") && html.Contains("href=\"#fnref-1-2\""));
            string relative = "../manuscript/assets/data%20%23%25.csv";
            Check("附件链接基于 HTML 所在目录，并保留空格、百分号、井号和片段",
                html.Contains("href=\"" + relative + "#row%202\"") && !html.Contains("file:///"));
            Check("附件清单去重并排除已内嵌图片，导出提示说明需一起发送",
                exporter.EmbeddedImageCount == 1 && exporter.AttachmentCount == 1 &&
                new List<string>(exporter.Attachments).Contains("../manuscript/assets/data #%.csv") &&
                MainWindow.ExportSummary("report.html", exporter).Contains("1 个本地附件"));
            string otherDrive = Path.GetPathRoot(source).StartsWith("Z:", StringComparison.OrdinalIgnoreCase) ? @"Y:\exports" : @"Z:\exports";
            html = exporter.Export(document, "cross drive", otherDrive);
            Check("导出到其他卷时给出可复制的相对附件布局", html.Contains("href=\"assets/data%20%23%25.csv#row%202\"") &&
                !html.Contains("file:///") && String.Join("", new List<string>(exporter.Attachments).ToArray()).Contains("请从"));
            html = exporter.Export(MarkdownParser.Parse("[网络共享](file://server/share/a.pdf)"), "links", output);
            Check("拒绝的共享路径不会出现在导出链接或附件清单中", !html.Contains("server/share") && exporter.AttachmentCount == 0);
            Check("围栏移除缩进时只展开被部分占用的 Tab", Blocks("  ```\n\t\tvalue\n  ```")[0].RawText == "  \tvalue");
            Check("列表内混合缩进的围栏按源列识别，保留代码 Tab", delegate {
                Block block = Blocks("- outer\n\n  \t```make\n  \t\tok\n  \t```")[0].Children[0].Children[1];
                return block.Kind == BlockKind.CodeBlock && block.Info == "make" && block.RawText == "\tok";
            });
            Check("两级列表的混合缩进保留列表层级及围栏语言", delegate {
                Block inner = Blocks("- outer\n\n  \t- inner\n\n  \t  ```make\n  \t  \tok\n  \t  ```")[0].Children[0].Children[1];
                Block codeBlock = inner.Children[0].Children[1];
                return inner.Kind == BlockKind.List && codeBlock.Info == "make" && codeBlock.RawText == "\tok";
            });
            Check("引用后混用空格和 Tab 时围栏与部分占用的 Tab 均正确", delegate {
                Block block = Blocks("> \t```make\n> \t\tok\n>\t```")[0].Children[0];
                return block.Kind == BlockKind.CodeBlock && block.Info == "make" && block.RawText == "\tok";
            });
            Check("列表标记后的 Tab 可作为围栏的结构缩进", delegate {
                Block block = Blocks("-\t```make\n\t\tok\n\t```")[0].Children[0].Children[0];
                return block.Info == "make" && block.RawText == "\tok";
            });
            Check("缩进代码块内的纯 Tab 行保留原字节", Blocks("    a\n    \t\n    b")[0].RawText == "a\n\t\nb");
            Check("TeX 注释里的行内结束符在两种分隔符中均被忽略", delegate {
                string dollar = Blocks("$\\num{1% ignored$...\n23}$")[0].Inlines[0].Text;
                string paren = Blocks("\\(\\num{1% ignored\\)...\n23}\\)")[0].Inlines[0].Text;
                return Shape(dollar) == "123" && Shape(paren) == "123";
            });
            Check("原样百分号、科学单位、合法转义与货币继续按原规则识别", delegate {
                string[] latex = { @"\ce{98% H2SO4}", @"\pu{5 %}", @"\SI{98}{%}", @"\SI2{%}", @"\SIrange{1}{2}{%}",
                    @"\url{https://example.invalid/a%20b}", @"x\%+y", "\\qty{1% close$\n23}{%}" };
                foreach (string formula in latex)
                {
                    Inline node = Blocks("$" + formula + "$")[0].Inlines[0];
                    if (node.Kind != InlineKind.Math || node.Text != formula) return false;
                }
                return CountInlinesDeep(Blocks("$19.99$，便宜 2%"), InlineKind.Math) == 0;
            });
            Check("同名标题和重复脚注在预览与导出中各自指向正确位置", delegate {
                string collision = "# fnref-1-2\n\nA[^x] B[^x]\n\n[^x]: note";
                RenderResult view = Render(collision, null);
                string markup = exporter.Export(MarkdownParser.Parse(collision), "notes");
                var reference = view.Anchors["footnote:fnref-1-2"] as System.Windows.Documents.Hyperlink;
                return view.Anchors["fnref-1-2"] is System.Windows.Documents.Paragraph && reference != null &&
                    ((LinkTarget)reference.Tag).Fragment == "footnote:fn-1" && view.Anchors.ContainsKey("footnote:fn-1") &&
                    markup.Contains("<h1 id=\"fnref-1-2\">") && markup.Contains("id=\"footnote:fnref-1-2\" href=\"#footnote:fn-1\"") &&
                    markup.Contains("href=\"#footnote:fnref-1-2\"") &&
                    markup.IndexOf("id=\"fnref-1-2\"", StringComparison.Ordinal) == markup.LastIndexOf("id=\"fnref-1-2\"", StringComparison.Ordinal);
            });
        }
    }
}
