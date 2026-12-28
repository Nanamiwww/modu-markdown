using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Library320(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, "library-320")).FullName;
            string sub = Directory.CreateDirectory(Path.Combine(folder, "实验")).FullName;
            string notes = Directory.CreateDirectory(Path.Combine(folder, "笔记")).FullName;
            string source = "---\ntags: [X-ray, 研究, \"分组,甲\"]\n状态: \"待复核\" # 说明\n团队:\n  - 甲组\n  - 乙组\n---\n" +
                "# 成像记录\n\n样品量 SAMPLE #样品/水 \x60#示例\x60\n\n[[实验/H2O#红光 信号|水样数据]]\n\n" +
                "[引用](实验/H2O.md#%E7%BA%A2%E5%85%89-%E4%BF%A1%E5%8F%B7)\n\n" +
                "[[重复]]\n\n[[新文献]]\n\n[[实验/H2O#不存在]]\n\n[错误标题](#错误标题)\n\n" +
                "[外部](https://example.invalid/a.md) [附件](photo.png) [外层](../outside.md)\n\n" +
                "~~~\n#代码标签 [[假目标]]\n~~~\n\n<!-- #注释 -->\n";
            string home = WriteText(folder, "成像.md", source);
            string water = WriteText(sub, "H2O.md", "---\n标签:\n  - 光谱\n状态: 完成\n---\n# 红光 信号\n\n计数 sample 617 nm\n\n[[../成像]]");
            string isolated = WriteText(sub, "未连接.md", "# 单独一篇\n\n[返回](#单独一篇)\n\n## 计数索引");
            File.SetLastWriteTimeUtc(water, DateTime.UtcNow.AddHours(1));
            WriteText(sub, "重复.md", "甲");
            WriteText(notes, "重复.md", "乙");
            for (int n = 0; n < 4; n++) WriteText(notes, "引用" + n + ".md", "[[../成像]]");
            string partial = Path.Combine(folder, "大型.md");
            using (var output = File.Create(partial)) output.SetLength(LibraryFiles.MaxBytes + 1);
            var token = CancellationToken.None;
            var index = LibraryIndex.Build(folder, token);
            var doc = index.ByPath[home];
            Check("标签合并 YAML 列表和正文层级标签，排除代码与注释",
                doc.Tags.SetEquals(new[] { "X-ray", "研究", "分组,甲", "样品/水" }) && index.AllTags.Contains("光谱"));
            Check("顶层属性支持中文键、带引号的值、注释与多行列表",
                doc.Properties["状态"].Single() == "待复核" && doc.Properties["团队"].SequenceEqual(new[] { "甲组", "乙组" }));
            Check("最近优先时新文档正文排在旧文档标题之前",
                index.Search("计数", LibraryScope.All, true, token, new LibraryFilter()).First().Document.FullPath == water);
            Check("同时按正文、相对路径、属性及标签筛选，保留命中原行",
                index.Search("sample", LibraryScope.Body, false, token,
                    new LibraryFilter { Relative = "实验/", Tag = "光谱", Property = "状态=完成" }).Single().Line == 7);
            Check("属性键、大小写和收藏可分别限制跨文件结果",
                index.Search("sample", LibraryScope.Body, false, token,
                    new LibraryFilter { Property = "状态", CaseSensitive = true }).Single().Document.FullPath == water &&
                index.Search("", LibraryScope.All, false, token,
                    new LibraryFilter { Favorites = new HashSet<string> { home }, Property = "团队=乙组" }).Single().Document == doc);
            var links = index.Search("", LibraryScope.All, false, token,
                new LibraryFilter { Kind = LibrarySelection.Problems });
            Check("按来源行报告同名、未收录、外文档标题和本文标题，不探测网络、附件或库外路径",
                links.Count == 4 && links.All(h => h.Document.FullPath == home) &&
                links.Count(h => h.Kind == "标题未找到") == 2 && links.Any(h => h.Kind == "同名歧义") &&
                links.Any(h => h.Kind == "库中未找到" && h.Context == "新文献") &&
                links.All(h => source.Split('\n')[h.Line].Contains(h.Context)));
            Check("关系索引区分入链和出链，孤立集合忽略自指及未读取的超大文件",
                index.Incoming[home].Count == 5 && index.Outgoing[home].All(hit => hit.Document.FullPath == water) &&
                new HashSet<string>(index.Search("", LibraryScope.All, false, token, new LibraryFilter { Kind = LibrarySelection.Isolated })
                    .Select(hit => hit.Document.FullPath)).SetEquals(new[] { isolated, Path.Combine(sub, "重复.md"),
                        Path.Combine(notes, "重复.md") }));
            WriteText(folder, "新文献.md", "# 新增文献");
            var updated = LibraryIndex.Build(folder, token, index);
            Check("仅新增目标文档即可修复旧链接，保留原索引及未修改文档",
                Object.ReferenceEquals(updated.ByPath[home], doc) && updated.Problems[home].Count == 3 &&
                index.Problems[home].Count == 4 && updated.Outgoing[home].Any(h => h.Document.Name == "新文献.md"));
            Check("高级检索响应取消", LibraryCancelled(() => index.Search("", LibraryScope.All, false,
                new CancellationToken(true), new LibraryFilter { Kind = LibrarySelection.Incoming })));
            var prior = ReaderApp.Settings;
            bool privateSession = AppSettings.PrivateSession;
            MainWindow window = null;
            try
            {
                AppSettings.PrivateSession = true;
                ReaderApp.InitializeForTests(new AppSettings { View = ViewMode.Source });
                window = new MainWindow(home, null, false);
                window.ExerciseLibrary320(folder, home, water, Check);
            }
            finally
            {
                CloseQuietly(window);
                AppSettings.PrivateSession = privateSession;
                ReaderApp.InitializeForTests(prior);
            }
        }
    }
}

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal void ExerciseLibrary320(string folder, string home, string water, Action<string,bool> check)
        {
            chooseLibraryFolder = () => folder;
            libraryOpen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitLibraryForTest(() => Library.Scan == null);
            check("资料库面板与菜单提供关系图入口",
                LibraryMenu().Items.OfType<MenuItem>().Any(m => (string)m.Header == "检索与关系图…") &&
                ((StackPanel)libraryControls).Children.OfType<Button>().Any(b =>
                    AutomationProperties.GetAutomationId(b) == "LibraryExplorer"));
            var surface = new DockPanel();
            int line = -1;
            using (var panel = new LibraryExplorer(this, Library.Index, surface, delegate(LibraryDocument file, int at)
            {
                line = at;
                OpenLibraryDocument(file.FullPath, null, at);
            }))
            {
                WaitLibraryForTest(() => !panel.Pending);
                Size size = new Size(1024, 620);
                surface.Measure(size);
                surface.Arrange(new Rect(size));
                surface.UpdateLayout();
                check("关系图默认定位当前文件，按相邻文档去重并分组显示",
                    panel.Center.FullPath == home && panel.NextGroup.IsEnabled &&
                    panel.Graph.Children.OfType<Button>().Count() == 6 &&
                    panel.Graph.Children.OfType<System.Windows.Shapes.Polygon>().Count() == 6);
                panel.NextGroup.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check("相邻文档超过每侧三篇时可以翻到尾组", !panel.NextGroup.IsEnabled &&
                    panel.Graph.Children.OfType<Button>().Count() == 2);
                panel.Results.SelectedIndex = -1;
                panel.Results.SelectedItem = panel.Results.Items.Cast<LibraryRow>().Single(row => row.Document.FullPath == home);
                var node = panel.Graph.Children.OfType<Button>().Single(button => ((LibraryDocument)button.Tag).FullPath == water);
                node.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                bool navigated = panel.Center.FullPath == water && panel.Back.IsEnabled;
                panel.Back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check("点击关系图可循链接查看另一文档并返回原节点", navigated && panel.Center.FullPath == home);
                panel.Kind.SelectedIndex = (int)LibrarySelection.Problems;
                panel.Query.Text = "重复";
                WaitLibraryForTest(() => !panel.Pending);
                check("失效链接筛选锁定唯一来源行", panel.Results.Items.Count == 1 && panel.SourceLine == 15);
                var obsolete = (LibraryRow)panel.Results.SelectedItem;
                panel.Kind.SelectedIndex = (int)LibrarySelection.All;
                panel.Query.Text = "不存在";
                panel.Query.Text = "sample";
                panel.Tag.SelectedItem = "光谱";
                panel.Property.Text = "状态=完成";
                bool guarded = !panel.Jump.IsEnabled && panel.Results.Items.Count == 0;
                WaitLibraryForTest(() => !panel.Pending);
                panel.OpenResult(obsolete);
                guarded &= line == -1;
                panel.Jump.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                check("连续组合筛选先清旧命中，再通过打开按钮调用标签页和原行定位入口",
                    guarded && panel.Results.Items.Count == 1 && line == 7 && activeTab != this && activeTab.currentPath == water);
            }
        }
    }
}
