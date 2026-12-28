using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private Bibliography RememberedBibliography(string path)
        {
            if (String.IsNullOrEmpty(path) || AppSettings.PrivateSession) return null;
            try
            {
                var link = BibliographyLink.Read(path);
                return link == null ? null : link.Restore(path);
            }
            catch (Exception)
            {
                // A failed association must never prevent opening the paper, load
                // part of a group, or display an encoding prompt during startup.
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    if (!windowClosed && currentPath == path && CurrentBibliography == null && !AppSettings.PrivateSession)
                        SetStatus("未恢复文献库。请在“科研”中检查已记住的关联。", true);
                }));
                return null;
            }
        }

        private void AddBibliographyCommands(MenuItem menu, bool available, Bibliography library)
        {
            if (!available || AppSettings.PrivateSession) return;
            string path = currentPath;
            int generation = documentGeneration;
            BibliographyLink stored = null;
            bool permitted = BibliographyLink.CanRemember(path);
            string issue = null;
            if (permitted)
            {
                try { stored = BibliographyLink.Read(path); }
                catch (Exception ex) { issue = ex.Message; }
            }
            Action verify = delegate
            {
                if (windowClosed || generation != documentGeneration || path != currentPath ||
                    CurrentBibliography != library || AppSettings.PrivateSession)
                    throw new IOException("文档或文献库已更改，请重新打开科研菜单。");
            };
            Action<Action> run = action => ScienceDialog(delegate
            {
                try { verify(); action(); }
                catch (Exception ex) { ThemedDialog.Inform(Host, "文献库关联", ex.Message, DialogIcon.Warning); }
            });
            if (library != null || issue != null)
            {
                var remember = Item(stored == null ? "记住当前文档关联…" : "更新当前文档关联…", null, delegate
                {
                    run(delegate
                    {
                        if (ThemedDialog.Show(Host, "记住当前文档的文献库？",
                            "再次打开此路径时会自动读取下列本地文献库，使用" + CitationFormatter.Name(library.Style) +
                            "。路径、顺序、格式和编码校验信息保存在本机数据目录，未加密。更换文件或格式后可手动更新关联。",
                            String.Join(Environment.NewLine, library.Paths()), DialogIcon.Question,
                            new[] { "记住关联", "取消" }, 1, 1) != 0) return;
                        verify();
                        BibliographyLink.Save(path, library, stored);
                        SetStatus("已记住 " + library.LibraryCount + " 个文献库和当前引用格式", true);
                    });
                });
                remember.IsEnabled = permitted && issue == null && library != null;
                remember.ToolTip = issue ?? (!permitted ? "请先将文档保存到普通本地路径。" : "可选。仅记住当前这一组路径、顺序和格式。");
                ToolTipService.SetShowOnDisabled(remember, true);
                menu.Items.Add(remember);
            }
            if (stored == null) return;
            var restore = Item("恢复已记住的关联", null, delegate
            {
                run(delegate { ImportWithStyle(stored.Paths, false, stored.Style); });
            });
            restore.ToolTip = CitationFormatter.Name(stored.Style) + Environment.NewLine + String.Join(Environment.NewLine, stored.Paths);
            menu.Items.Add(restore);
            menu.Items.Add(Item("清除当前文档关联…", null, delegate
            {
                run(delegate
                {
                    if (ThemedDialog.Show(Host, "清除已记住的文献库关联？",
                        "再次打开此文档将不再自动载入这些文件。当前标签已载入的文献、原文和文献库文件均保留。",
                        String.Join(Environment.NewLine, stored.Paths), DialogIcon.Question,
                        new[] { "清除关联", "取消" }, 1, 1) != 0) return;
                    verify();
                    stored.Forget(path);
                    SetStatus("已清除文献库关联，原文和文献库文件均保留", true);
                });
            }));
        }

        internal Action<string> ReferenceTransferForTest;

        private ContextMenu ReferenceCopyMenu(Window owner, BibEntry entry)
        {
            var menu = new ContextMenu();
            foreach (CitationStyle format in new[] { CitationStyle.Gb, CitationStyle.Apa, CitationStyle.Acs, CitationStyle.Original })
            {
                CitationStyle choice = format;
                var item = Item(CitationFormatter.Name(choice), null, delegate
                {
                    try
                    {
                        string text = CitationFormatter.CopyText(entry, choice);
                        if (ReferenceTransferForTest == null) Clipboard.SetText(text);
                        else ReferenceTransferForTest(text);
                        SetStatus("已复制一条参考文献 · " + CitationFormatter.Name(choice), true);
                    }
                    catch (Exception) { ThemedDialog.Inform(owner, "无法复制引文", "请检查剪贴板并稍后重试。", DialogIcon.Warning); }
                });
                AutomationProperties.SetAutomationId(item, "CopyReference" + choice);
                item.ToolTip = CitationFormatter.Shorten(CitationFormatter.CopyText(entry, choice), 320);
                menu.Items.Add(item);
            }
            return menu;
        }
    }
}
