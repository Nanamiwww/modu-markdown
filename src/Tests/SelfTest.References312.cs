using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void References312(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, "references312")).FullName;
            string profile = AppSettings.TestDataDirectory;
            var settings = ReaderApp.Settings;
            var responder = ThemedDialog.TestResponder;
            var browser = ScienceListDialog<ReferenceRow>.TestResponder;
            bool ephemeral = AppSettings.PrivateSession, background = AppSettings.BackgroundWrites;
            try
            {
                AppSettings.TestDataDirectory = Directory.CreateDirectory(Path.Combine(folder, "data")).FullName;
                AppSettings.PrivateSession = AppSettings.BackgroundWrites = false;
                ReaderApp.InitializeForTests(new AppSettings { View = ViewMode.Split, ReopenTabs = false, SuppressDefaultAppReminder = true });
                ThemedDialog.TestResponder = AuditResponder;
                ReferenceLinks312(folder);
                ReferenceChecks312(folder);
                ReferenceFormatting312();
            }
            finally
            {
                AppSettings.TestDataDirectory = profile;
                AppSettings.PrivateSession = ephemeral;
                AppSettings.BackgroundWrites = background;
                ThemedDialog.TestResponder = responder;
                ScienceListDialog<ReferenceRow>.TestResponder = browser;
                ReaderApp.InitializeForTests(settings);
            }
        }

        private static void ReferenceLinks312(string folder)
        {
            const string first = "@article{a,author={Lee, Wen},title={First Paper},date={2025-02-07},journaltitle={Light},doi={10.1234/xyz},note={SECRET_NOTE},file={SECRET_FILE}}";
            const string second = "@book{b,author={王明},title={Second Book},year=2026,publisher={Science}}";
            const string source = "[@a] and [@b]";
            string paper = WriteText(folder, "untouched-paper.md", source);
            string other = WriteText(folder, "other.md", source);
            string a = WriteText(folder, "zotero-experiment.bib", first);
            string b = WriteText(folder, "team.bibtex", second);
            var paths = new[] { a, b };
            MainWindow page = null;
            try
            {
                page = new MainWindow(paper, null, false);
                LayoutReadingWindow(page);
                string root = Path.Combine(AppSettings.DataDirectory, "bibliographies");
                Check("多库载入默认不记住，不创建持久化目录",
                    page.ImportGroupForTest(paths, false) == 0 && BibliographyLink.Read(paper) == null && !Directory.Exists(root));
                page.ScienceCommandForTest("参考文献格式").Items.OfType<MenuItem>().Single(x => x.Header.ToString().StartsWith("APA", StringComparison.Ordinal))
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                ThemedDialog.TestResponder = ignored => 1;
                page.ScienceCommandForTest("记住当前文档关联").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                ThemedDialog.TestResponder = AuditResponder;
                Check("取消记住不会在数据目录留下路径", !Directory.Exists(root));
                page.ScienceCommandForTest("记住当前文档关联").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var record = BibliographyLink.Read(paper);
                string metadata = File.ReadAllText(Directory.GetFiles(root, "*.mbl").Single());
                Check("显式记住关联只保存文档摘要、路径、格式、顺序及编码校验信息",
                    record.Paths.SequenceEqual(paths) && record.Style == CitationStyle.Apa && !metadata.Contains("untouched-paper") &&
                    !metadata.Contains("SECRET") && !metadata.Contains("First Paper") && !metadata.Contains("10.1234") &&
                    !page.IsDirtyForTest && File.ReadAllText(paper) == source && BibliographyLink.Read(other) == null);
                CloseQuietly(page);
                DateTime timestamp = File.GetLastWriteTimeUtc(a);
                File.WriteAllText(a, first.Replace("First", "Later"), new UTF8Encoding(false));
                File.SetLastWriteTimeUtc(a, timestamp);
                page = new MainWindow(paper, null, false);
                LayoutReadingWindow(page);
                Check("重开恢复两份本地库，等长且同时间的 Zotero 新导出及原样式均生效",
                    page.BibForTest.Paths().SequenceEqual(paths) && page.BibForTest.Style == CitationStyle.Apa &&
                    page.BibForTest.Find("a").Title == "Later Paper" && page.ScienceForTest.Citations.Used[0].CitationText == "(Lee, 2025)" &&
                    !page.IsDirtyForTest && page.SourceBoxForTest.Text == source);
                bool copied = false;
                string buffer = null;
                page.ReferenceTransferForTest = text => buffer = text;
                ScienceListDialog<ReferenceRow>.TestResponder = delegate(ScienceListDialog<ReferenceRow> dialog)
                {
                    var button = OfficeButton((DependencyObject)dialog.Content, "ScienceChoiceMenu");
                    if (!button.IsEnabled || dialog.Selected.Key != "a") return false;
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var formats = button.ContextMenu.Items.OfType<MenuItem>().ToList();
                    if (formats.Count != 4) return false;
                    foreach (var item in formats)
                    {
                        buffer = null;
                        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        if (buffer == null || !buffer.Contains("Later Paper") || !buffer.Contains("https://doi.org/10.1234/xyz") ||
                            buffer.Contains("SECRET") || buffer.Contains("zotero-experiment") || buffer.Contains("Second Book")) return false;
                    }
                    copied = true;
                    return false;
                };
                page.ScienceCommandForTest("查阅与插入引用").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                ScienceListDialog<ReferenceRow>.TestResponder = null;
                Check("查阅窗口四种快捷引文只复制选中条目的出版信息及 DOI，保留当前样式和原文",
                    copied && page.BibForTest.Style == CitationStyle.Apa && page.SourceBoxForTest.Text == source && !page.IsDirtyForTest);
                string html = new HtmlExporter(folder, null) { Bibliography = page.BibForTest }.Export(MarkdownParser.Parse(source), "Article");
                Check("重开文档的导出不附带本地关联和私有备注", html.Contains("Later Paper") && !html.Contains("zotero-experiment") && !html.Contains("SECRET"));
                CloseQuietly(page);
                using (File.Open(a, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
                {
                    page = new MainWindow(paper, null, false);
                    LayoutReadingWindow(page);
                    Check("写句柄未关闭时自动恢复不会读入半份库，用户仍可主动读取共享文件",
                        page.BibForTest == null && page.ScienceCommandForTest("恢复已记住的关联") != null && Bibliography.Load(a).Find("a") != null);
                }
                page.ScienceCommandForTest("恢复已记住的关联").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var before = page.BibForTest;
                File.WriteAllText(b, "invalid");
                page.ScienceCommandForTest("恢复已记住的关联").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check("关联恢复可重试，单库损坏不替换当前文献快照或丢失持久关联",
                    before != null && page.BibForTest == before && BibliographyLink.Read(paper).Paths.SequenceEqual(paths));
                CloseQuietly(page);
                page = new MainWindow(paper, null, false);
                Check("重开遇到损坏文献库时仍可阅读原文，不半载入", page.BibForTest == null && page.SourceBoxForTest.Text == source);
                File.WriteAllText(b, second, new UTF8Encoding(false));
                page.ScienceCommandForTest("恢复已记住的关联").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                page.ScienceCommandForTest("参考文献格式").Items.OfType<MenuItem>().Single(x => x.Header.ToString().StartsWith("ACS", StringComparison.Ordinal))
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                bool explicitOnly = BibliographyLink.Read(paper).Style == CitationStyle.Apa;
                page.ScienceCommandForTest("更新当前文档关联").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                bool raced = false;
                try { record.Forget(paper); } catch (IOException) { raced = true; }
                Check("更改样式后可主动更新关联，过期窗口不会删除新版记录",
                    explicitOnly && raced && BibliographyLink.Read(paper).Style == CitationStyle.Acs);
                CloseQuietly(page);
                AppSettings.PrivateSession = true;
                try
                {
                    page = new MainWindow(paper, null, false);
                    Check("临时会话不读取或显示持久关联", page.BibForTest == null && BibliographyLink.Read(paper) == null &&
                        page.ScienceCommandForTest("恢复已记住的关联") == null && page.ScienceCommandForTest("记住当前文档关联") == null);
                    CloseQuietly(page);
                }
                finally { AppSettings.PrivateSession = false; }
                page = new MainWindow(paper, null, false);
                page.ScienceCommandForTest("清除当前文档关联").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check("清除仅移除记忆，保留本次载入、原文与文献库", page.BibForTest.Style == CitationStyle.Acs &&
                    BibliographyLink.Read(paper) == null && File.ReadAllText(b) == second && File.ReadAllText(paper) == source);
                CloseQuietly(page);
                page = new MainWindow(paper, null, false);
                Check("清除后重开保持字面引用", page.BibForTest == null && page.SourceBoxForTest.Text == source);
            }
            finally { CloseQuietly(page); }
        }

        private static void ReferenceChecks312(string folder)
        {
            string paper = WriteText(folder, "old-encoding.md", "[@k]");
            string path = Path.Combine(folder, "legacy.bib");
            var encoding = Encoding.GetEncoding(1252);
            File.WriteAllText(path, "@book{k,title={Caféine et théine}}", encoding);
            var library = Bibliography.LoadChecked(path, ignored => 1252);
            BibliographyLink.Save(paper, library, null);
            var association = BibliographyLink.Read(paper);
            bool original = association.Restore(paper).Find("k").Title == "Caféine et théine";
            File.WriteAllText(path, "@book{k,title={Caféine et Théine}}", encoding);
            bool blocked = false;
            try { association.Restore(paper); } catch (IOException) { blocked = true; }
            Check("仅字节未变的旧编码文献库复用用户选择，改写后需重新确认", original && blocked);
            string file = Directory.GetFiles(Path.Combine(AppSettings.DataDirectory, "bibliographies"), "*.mbl").Single();
            string valid = File.ReadAllText(file);
            Check("拒绝篡改、UNC、设备、相对路径、备用数据流及非 BibTeX 关联", delegate
            {
                foreach (string bad in new[] { @"\\server\share\private.bib", @"\\?\C:\private.bib", @"..\private.bib", @"C:\x:private.bib", @"C:\private.sqlite" })
                {
                    string body = valid.Substring(0, valid.LastIndexOf('\n')).Replace(path, bad);
                    File.WriteAllText(file, body + "\n" + TextFileCodec.Hash(Encoding.UTF8.GetBytes(body)), new UTF8Encoding(false));
                    try { BibliographyLink.Read(paper); return false; } catch (IOException) { }
                }
                File.WriteAllText(file, valid + "x", new UTF8Encoding(false));
                try { BibliographyLink.Save(paper, library, null); return false; } catch (InvalidDataException) { }
                return File.ReadAllText(file) == valid + "x" && !BibliographyLink.CanRemember(@"\\server\share\paper.md");
            });
        }

        private static void ReferenceFormatting312()
        {
            var entries = Bibliography.Parse("@incollection{c,title={Radiation},subtitle={Spectra},author={Chen, Hao}," +
                "booktitle={Proceedings},editor={Lee, Wen and Smith, A},edition=2,pages={21--28},publisher={Press},year=2026}\n" +
                "@article{a,title={Imaging},journaltitle={Test},articlenumber={e231},date={2024-10},volume=20}\n" +
                "@book{b,title={Guide},edition=11,editor={Adams, Li},year=2025}");
            Check("独立引文保留章节、编辑、版次、文章编号及日期中的年份",
                CitationFormatter.CopyText(entries.Find("c"), CitationStyle.Apa).Contains("Proceedings (2nd ed., pp. 21–28)") &&
                CitationFormatter.CopyText(entries.Find("c"), CitationStyle.Acs).Contains("Lee, W.; Smith, A., Eds.") &&
                CitationFormatter.CopyText(entries.Find("c"), CitationStyle.Gb).Contains("2 版") &&
                CitationFormatter.CopyText(entries.Find("a"), CitationStyle.Gb).Contains("2024, 20: e231") &&
                CitationFormatter.CopyText(entries.Find("b"), CitationStyle.Apa).Contains("Guide (11th ed.)"));
            var many = Bibliography.Parse("@article{m,title={T},author={" + String.Join(" and ",
                Enumerable.Range(1, 21).Select(i => "Family" + i + ", A")) + "}}").Find("m");
            string list = CitationFormatter.CopyText(many, CitationStyle.Apa);
            Check("APA 近似样式超过二十人列前十九人、省略号与末位作者",
                list.Contains("Family19") && list.Contains("… Family21") && !list.Contains("Family20"));
        }
    }
}
