using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;
using LinkTarget = CodexMarkdownReader.Rendering.LinkTarget;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal int ImportGroupForTest(string[] files, bool append)
        {
            int missing = -1;
            ScienceDialog(delegate { missing = ImportBibliographies(files, append); });
            return missing;
        }

        internal MenuItem ScienceCommandForTest(string header)
        {
            foreach (var raw in ScienceMenu().Items)
            {
                var item = raw as MenuItem;
                if (item != null && item.Header.ToString().StartsWith(header, StringComparison.Ordinal)) return item;
            }
            return null;
        }
    }
}

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private const string RefA = @"@article{photo, author={Lee, Wen and May Bell}, title={UV <lab> ""probe""},
  journaltitle={Science Test}, date={2025-08-10}, volume={12}, number={3}, pages={5--8},
  doi={https://doi.org/10.1234/X}, file={PRIVATE_attachment}, note={PRIVATE_note}}
@book{guide,author={Adams, Li}, title={Reading},location={Oxford},publisher={Press},year=2020}
@book{guide,author={Adams, Li}, title={Reading},location={Oxford},publisher={Press},year=2020}";
        private const string RefB = @"@article{photo,title={CONFLICT_private},doi={10.1234/conflict}}
@inproceedings{talk,author={陈一 and 王二 and 赵三 and 周四},title={材料},booktitle={材料会议},year=2022,pages={9--11}}
@misc{dup,title={PRIVATE_alias},doi={10.1234/x}}
@book{Photo,title={PRIVATE_unused},author={{Research and Development Center}},year={2020}}";
        private const string RefPaper = "First [@photo] and **[@guide]**. Again [@photo]. [@lost] [@lost]\r\n\r\n"
            + "| Result |\r\n| --- |\r\n| [@photo] |\r\n\r\n" + @"\[@Photo] [[@talk]](https://example.invalid/)";
        private static void References310(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, "references310")).FullName;
            string a = WriteText(folder, "zotero.bib", RefA), b = WriteText(folder, "team.bibtex", RefB);
            var single = Bibliography.Load(a);
            var library = Bibliography.LoadFiles(new[] { b }, single, null);
            Check("多库追加保留旧快照，按选择顺序取首条有效记录，键区分大小写",
                single.LibraryCount == 1 && single.Entries.Count == 2 && single.ConflictCount == 0 &&
                library.Paths().SequenceEqual(new[] { a, b }) && library.Entries.Count == 5 && library.Ignored == 2
                && library.Find("photo").Title.Contains("UV") && library.Find("Photo").Title == "PRIVATE_unused");
            Check("同键同内容、字段冲突、DOI 异键分开诊断，并保留具体来源",
                library.DuplicateCount == 2 && library.ConflictCount == 1 && library.IsConflict("photo")
                && !library.IsConflict("guide") && library.RepeatedDoiCount == 1 && library.SameDoi(library.Find("photo")).Count == 2
                && library.Duplicates("photo").Single().SourceName.Contains("team.bibtex"));
            Check("多行私有字段中的 BibTeX 示例不会冒充记录或遮蔽真实引用", delegate
            {
                foreach (string field in new[] { "note", "abstract", "file", "annote", "keywords" })
                    foreach (string left in new[] { "{", "\"" })
                    {
                        string value = left + "Preface\n@book{key,title={PRIVATE_SHADOW}}\nEnd" + (left == "{" ? "}" : left);
                        var parsed = Bibliography.Parse("@article{pub,title={Regular}," + field + "=" + value
                            + "}\n@book{key,title={Accurate}}");
                        string html = new HtmlExporter(folder, null) { Bibliography = parsed }
                            .Export(MarkdownParser.Parse("[@pub] [@key]"), "test");
                        if (parsed.Entries.Count != 2 || parsed.Ignored != 0 || parsed.ConflictCount != 0
                            || !html.Contains("Regular") || !html.Contains("Accurate") || html.Contains("PRIVATE_SHADOW")) return false;
                    }
                return true;
            });
            Check("未闭合字段恢复后保留下一条完整记录，密集损坏的文献库受总扫描预算约束", delegate
            {
                var parsed = Bibliography.Parse("@book{bad,title={broken\n@book{ok,title={Public},note={Text\n@book{fake,title={Secret}}\nEnd}}");
                if (parsed.Entries.Count != 1 || parsed.Ignored != 1 || parsed.Find("ok") == null || parsed.Find("fake") != null) return false;
                try { Bibliography.Parse(String.Concat(Enumerable.Repeat("@book{bad,title={unfinished\n", 4096))); }
                catch (FormatException ex) { return ex.Message.Contains("未闭合"); }
                return false;
            });
            Check("机构名与个人混排时只按顶层 and 分隔，作者与编辑的保护括号均有效", delegate
            {
                var names = Bibliography.Parse("@article{a,title={Paper},author={{Research and Development Group} and Doe, John},year=2025}\n"
                    + "@book{b,title={Book},editor={Doe, John AND {Light and {X-ray} Lab}}}");
                return CitationFormatter.AuthorDate(names.Find("a")) == "(Research and Development Group & Doe, 2025)"
                    && names.Find("a").Description.StartsWith("Research and Development Group, Doe, John.", StringComparison.Ordinal)
                    && CitationFormatter.Description(names.Find("b"), CitationStyle.Acs).Contains("Doe, J.; Light and X-ray Lab.");
            });
            Check("同路径重复选择、非 BibTeX、超过 16 库均拒绝", delegate
            {
                int rejected = 0;
                foreach (var files in new[] { new[] { a, a }, new[] { WriteText(folder, "private.sqlite", RefA) },
                    Enumerable.Repeat(a, 17).ToArray() })
                    try { Bibliography.LoadFiles(files, null, null); }
                    catch (IOException) { rejected++; }
                return rejected == 3;
            });
            Check("多文件编码确认可取消，载入期间较早选中的文件被等长改写并恢复时间戳也能识别", delegate
            {
                string old = WriteText(folder, "a.bib", "@book{a,title={AAAA}}");
                string latin = Path.Combine(folder, "legacy.bib");
                File.WriteAllText(latin, "@book{b,title={Caféine et théine}}", Encoding.GetEncoding(1252));
                var stamp = File.GetLastWriteTimeUtc(old);
                string[] files = { old, latin };
                if (Bibliography.LoadFiles(files, library, delegate { return 0; }) != null) return false;
                bool called = false;
                try
                {
                    Bibliography.LoadFiles(files, null, delegate(string name, DecodedText guess)
                    {
                        called = name == "legacy.bib";
                        File.WriteAllText(old, "@book{a,title={BBBB}}", new UTF8Encoding(false));
                        File.SetLastWriteTimeUtc(old, stamp);
                        return 1252;
                    });
                }
                catch (IOException) { return called && library.LibraryCount == 2; }
                return false;
            });
            Check("GB/T 7714 近似样式区分期刊、图书、会议及多人作者", delegate
            {
                string article = CitationFormatter.Description(library.Find("photo"), CitationStyle.Gb);
                string book = CitationFormatter.Description(library.Find("guide"), CitationStyle.Gb);
                string conf = CitationFormatter.Description(library.Find("talk"), CitationStyle.Gb);
                return article.Contains("LEE W, BELL M.") && article.Contains("[J]. Science Test, 2025, 12(3): 5–8.")
                    && book.Contains("Reading[M]. Oxford: Press, 2020.") && conf.Contains("陈一, 王二, 赵三, 等. 材料[C]//材料会议.");
            });
            Check("APA 近似样式保留机构名、作者年份、卷期和页码",
                CitationFormatter.Description(library.Find("photo"), CitationStyle.Apa).Contains("Lee, W., & Bell, M. (2025).")
                && CitationFormatter.Description(library.Find("photo"), CitationStyle.Apa).Contains("Science Test, 12(3), 5–8.")
                && CitationFormatter.AuthorDate(library.Find("Photo")) == "(Research and Development Center, 2020)");
            Check("ACS 近似样式区分作者与卷期，切换不改原快照",
                CitationFormatter.Description(library.Find("photo"), CitationStyle.Acs).Contains("Lee, W.; Bell, M.")
                && CitationFormatter.Description(library.Find("photo"), CitationStyle.Acs).Contains("Science Test 2025, 12(3), 5–8.")
                && library.WithStyle(CitationStyle.Acs).Style == CitationStyle.Acs && library.Style == CitationStyle.Original);
            Check("目录按实际排版精确匹配多行编号，不依赖标签或注释中的 tag", delegate
            {
                var snapshot = Render("$$\n\\begin{align}x&=1\\tag{A}\\\\y&=2\\tag{B}\\end{align} % \\tag{C}\n$$", folder);
                var list = new FormulaSections(snapshot);
                var formula = snapshot.Formulas.Single();
                return list.NumberMatches(formula, "#A") && list.NumberMatches(formula, "#(B)") && !list.NumberMatches(formula, "#C");
            });
            Group("3.1 引用预览和发布", delegate { ReferencePublication310(folder, library); });
            Group("3.1 科研菜单和目录", delegate { ReferenceCommands310(folder, a, b); });
        }

        private static void ReferencePublication310(string folder, Bibliography library)
        {
            var markdown = MarkdownParser.Parse(RefPaper);
            var options = Options(folder);
            options.Bibliography = library;
            var rendered = new FlowDocumentRenderer(options).Render(markdown);
            var citations = rendered.Citations;
            var rows = ReferenceRow.Create(library, citations);
            Check("文献列表按缺失、重复、冲突、同 DOI 异键、未引用与已引用精确筛选",
                Enumerable.Range(1, 6).Select(i => rows.Count(row => row.InScope(i))).SequenceEqual(new[] { 1, 2, 1, 2, 3, 2 })
                && rows.Single(row => row.Key == "photo").Details().Contains("CONFLICT_private")
                && rows.Single(row => row.Key == "photo").Matches("team.bibtex") && rows.Single(row => row.Key == "lost").Origin != null);
            var second = (Hyperlink)rendered.Anchors["cite:1:2"];
            var third = (Hyperlink)rendered.Anchors["cite:1:3"];
            var entry = (Paragraph)rendered.Anchors["bib:1"];
            var arrows = entry.Inlines.OfType<Hyperlink>().Select(link => ((LinkTarget)link.Tag).Fragment).ToArray();
            Check("各处引用可单独跳转，悬停显示标题与 DOI，文末逐处回链覆盖表格",
                citations.Used[0].Occurrences == 3 && ((LinkTarget)third.Tag).Fragment == "bib:1"
                && second.ToolTip.ToString().Contains("UV <lab>") && second.ToolTip.ToString().Contains("10.1234/X")
                && arrows.Contains("cite:1") && arrows.Contains("cite:1:2") && arrows.Contains("cite:1:3"));
            var apa = library.WithStyle(CitationStyle.Apa);
            var html = new HtmlExporter(folder, null) { Bibliography = apa }.Export(markdown, "paper");
            Check("HTML 作者与年份和悬停字段编码，逐处回链，不导出冲突、附件、未用条目或库路径",
                html.Contains("(Lee &amp; Bell, 2025)") && html.Contains("UV &lt;lab&gt; &quot;probe&quot;")
                && html.Contains("title=\"Lee, W.") && html.Contains("id=\"cite:1:3\"") && html.Contains("href=\"#cite:1:3\"")
                && !html.Contains("PRIVATE_") && !html.Contains("CONFLICT_private") && !html.Contains("zotero.bib"));
            Check("APA 文末按作者排序，超链接仍对应原引用",
                html.IndexOf("id=\"bib:2\"", StringComparison.Ordinal) >= 0 && html.IndexOf("id=\"bib:2\"", StringComparison.Ordinal)
                    < html.IndexOf("id=\"bib:1\"", StringComparison.Ordinal) && html.Contains("href=\"#bib:1\""));
            options.Bibliography = apa;
            options.PrintMode = true;
            var printed = new FlowDocumentRenderer(options).Render(markdown);
            string paper = new TextRange(printed.Document.ContentStart, printed.Document.ContentEnd).Text;
            Check("打印与 HTML 使用同一样式，不输出逐处回链和私有字段",
                paper.Contains("(Lee & Bell, 2025)") && paper.Contains("Science Test, 12(3), 5–8.")
                && paper.Contains("https://doi.org/10.1234/X") && !paper.Contains("↩") && !paper.Contains("PRIVATE_"));
            var empty = Render("未载入 [@lost] [@lost]", folder);
            Check("无库时缺失键也可定位，保留字面文本",
                empty.Citations.Missing.Count == 1 && empty.Anchors.ContainsKey(empty.Citations.MissingOrigin("lost"))
                && new TextRange(empty.Document.ContentStart, empty.Document.ContentEnd).Text.Contains("[@lost] [@lost]"));
        }

        private static void ReferenceCommands310(string folder, string a, string b)
        {
            var prior = ReaderApp.Settings;
            var responder = ThemedDialog.TestResponder;
            MainWindow window = null;
            try
            {
                ReaderApp.InitializeForTests(new AppSettings { View = ViewMode.Split, ReopenTabs = false });
                ThemedDialog.TestResponder = AuditResponder;
                string path = WriteText(folder, "paper.md", RefPaper + "\r\n\r\n# 光谱\r\n\r\n$$x=1\\tag{1}$$\r\n\r\n## 校正\r\n\r\n$$y=2\\tag{10}$$");
                window = new MainWindow(path, null, false);
                var preview = LayoutReadingWindow(window);
                string original = window.SourceBoxForTest.Text;
                Check("科研菜单开放 Zotero 本地导出和无库引用诊断", window.ScienceCommandForTest("载入本地 BibTeX").Header.ToString().Contains("Zotero")
                    && window.ScienceCommandForTest("引用诊断").IsEnabled);
                Check("实际载入与追加命令共享文献库，保持 Markdown 不变",
                    window.ImportGroupForTest(new[] { a }, false) == 1 && window.ImportGroupForTest(new[] { b }, true) == 1
                    && window.BibForTest.LibraryCount == 2 && window.SourceBoxForTest.Text == original && !window.IsDirtyForTest);
                var menu = window.ScienceCommandForTest("参考文献格式");
                menu.Items.OfType<MenuItem>().Single(item => item.Header.ToString().StartsWith("APA", StringComparison.Ordinal))
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check("从科研菜单切换 APA 仅改变当前排版与导出样式",
                    window.BibForTest.Style == CitationStyle.Apa && window.ScienceForTest.Citations.Used[0].CitationText == "(Lee & Bell, 2025)"
                    && window.SourceBoxForTest.Text == original && !window.IsDirtyForTest);
                bool filtered = false;
                ScienceListDialog<ReferenceRow>.TestResponder = delegate(ScienceListDialog<ReferenceRow> dialog)
                {
                    var categories = FindLogical<ComboBox>(dialog.Content as DependencyObject);
                    bool initial = categories.SelectedIndex == 1 && dialog.Selected.Key == "lost";
                    categories.SelectedIndex = 3;
                    bool conflicts = dialog.Selected.Key == "photo" && dialog.Selected.Conflict;
                    categories.SelectedIndex = 1;
                    filtered = initial && conflicts;
                    return true;
                };
                window.ScienceCommandForTest("引用诊断").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                LayoutReadingWindow(window);
                Check("引用诊断窗口可切换冲突和缺失分类，定位首处原文", filtered && preview.Selection.Text == "[@lost]");
                window.SourceBoxForTest.Select(0, 5);
                ScienceListDialog<ReferenceRow>.TestResponder = delegate(ScienceListDialog<ReferenceRow> dialog)
                {
                    FindLogical<TextBox>(dialog.Content as DependencyObject).Text = "材料会议";
                    return dialog.Selected != null && dialog.Selected.Key == "talk";
                };
                window.ScienceCommandForTest("查阅与插入引用").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check("从查阅列表按题名筛选并插入，保留原选区文字且支持撤销",
                    window.SourceBoxForTest.Text.StartsWith("First[@talk] ", StringComparison.Ordinal) && window.SourceBoxForTest.Undo()
                    && window.SourceBoxForTest.Text == original);
                bool bySection = false;
                ScienceListDialog<FormulaInfo>.TestResponder = delegate(ScienceListDialog<FormulaInfo> dialog)
                {
                    var section = FindLogical<ComboBox>(dialog.Content as DependencyObject);
                    var search = FindLogical<TextBox>(dialog.Content as DependencyObject);
                    var list = FindLogical<ListBox>(dialog.Content as DependencyObject);
                    section.SelectedIndex = 2;
                    bool second = list.Items.Count == 1 && dialog.Selected.Tag == "(10)" && section.SelectedItem.ToString().Contains("校正");
                    section.SelectedIndex = 0;
                    search.Text = "#1";
                    bySection = second && list.Items.Count == 1 && dialog.Selected.Tag == "(1)";
                    return false;
                };
                window.ScienceCommandForTest("公式目录").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check("公式目录按实际章节分组，#1 精确查号排除 (10)", bySection);
                string before = File.ReadAllText(a);
                File.WriteAllText(a, before.Replace("Science Test", "Journal Test"), new UTF8Encoding(false));
                window.ScienceCommandForTest("刷新全部文献库").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var refreshed = window.BibForTest;
                Check("刷新全部重读 Zotero 导出，保留样式与其他库",
                    refreshed.Find("photo").Journal == "Journal Test" && refreshed.Style == CitationStyle.Apa && refreshed.Find("talk") != null);
                File.WriteAllText(a, before, new UTF8Encoding(false));
                File.WriteAllText(b, "invalid", new UTF8Encoding(false));
                window.ScienceCommandForTest("刷新全部文献库").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check("一库无效时全部回滚，旧快照、样式和源稿保留",
                    window.BibForTest == refreshed && refreshed.Find("photo").Journal == "Journal Test" && !window.IsDirtyForTest);
                window.ScienceCommandForTest("从本文移除文献库").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check("菜单移除文献库仅恢复字面引用，未写 Markdown 或 BibTeX",
                    window.BibForTest == null && window.ScienceForTest.Citations.Missing.Count == 3
                    && window.SourceBoxForTest.Text == original && File.ReadAllText(a) == before && File.ReadAllText(b) == "invalid");
            }
            finally
            {
                ScienceListDialog<ReferenceRow>.TestResponder = null;
                ScienceListDialog<FormulaInfo>.TestResponder = null;
                CloseQuietly(window);
                ThemedDialog.TestResponder = responder;
                ReaderApp.InitializeForTests(prior);
            }
        }
    }
}
