using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;
using Microsoft.Win32;
using MarkdownParser = CodexMarkdownReader.Markdown.MarkdownParser;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private Bibliography CurrentBibliography { get; set; }
        private FormulaInfo locatedFormula;
        private DispatcherTimer formulaMarkerTimer;

        private void ScienceDocumentReset(string path)
        {
            // Keep explicit imports across F5 and automatic refresh. Save As keeps this
            // document in place, while a new untitled document must never inherit data.
            if (String.IsNullOrEmpty(path) || !String.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase))
                CurrentBibliography = RememberedBibliography(path);
        }

        private MenuItem ScienceMenu()
        {
            var menu = Item("科研", null, null);
            bool available = startPage.Visibility != Visibility.Visible;
            var formulas = Item("公式目录与诊断…", null, delegate { ScienceDialog(BrowseFormulas); });
            formulas.IsEnabled = available;
            menu.Items.Add(formulas);
            var search = Item("查找正文与公式", "Ctrl+F", delegate
            {
                if (viewMode == ViewMode.Source) SetViewMode(ViewMode.Split);
                lastFocusWasPreview = true;
                OpenFindBar();
                if (!findInPreview) { findInPreview = true; UpdateFindScope(); RecomputeFind(true); }
            });
            search.IsEnabled = available;
            menu.Items.Add(search);
            menu.Items.Add(new Separator());
            Bibliography library = CurrentBibliography;
            var import = Item(library == null ? "载入本地 BibTeX / Zotero 导出…" : "更换或重新载入 BibTeX…",
                null, delegate { ScienceDialog(delegate { LoadBibliography(false); }); });
            import.IsEnabled = available;
            import.ToolTip = "可同时选择多个本地 .bib 或 .bibtex 文件，包括 Zotero 的 BibTeX / BibLaTeX 导出";
            menu.Items.Add(import);
            if (library != null)
            {
                menu.Items.Add(Item("追加文献库…", null, delegate { ScienceDialog(delegate { LoadBibliography(true); }); }));
                var refresh = Item("刷新全部文献库", null, delegate { ScienceDialog(delegate { ImportBibliographies(library.Paths(), false); }); });
                refresh.ToolTip = "按原顺序重读已选文件，适用于更新后的 Zotero 导出";
                menu.Items.Add(refresh);
                string name = library.FileName.Length > 36 ? library.FileName.Substring(0, 35) + "…" : library.FileName;
                var meta = Item(name.Replace("_", "__") + " · " + library.Entries.Count + " 条", null, null);
                meta.IsEnabled = false;
                meta.ToolTip = String.Join("\n", library.Paths());
                ToolTipService.SetShowOnDisabled(meta, true);
                menu.Items.Add(meta);
                menu.Items.Add(Item("查阅与插入引用…", null, delegate { ScienceDialog(delegate { BrowseReferences(false); }); }));
                var formats = Item("参考文献格式", null, null);
                foreach (CitationStyle choice in Enum.GetValues(typeof(CitationStyle)))
                {
                    CitationStyle style = choice;
                    formats.Items.Add(CheckItem(CitationFormatter.Name(style), null, library.Style == style,
                        delegate { SetCitationStyle(style); }));
                }
                menu.Items.Add(formats);
            }
            AddBibliographyCommands(menu, available, library);
            if (library != null)
            {
                menu.Items.Add(Item("从本文移除文献库", null, delegate
                {
                    CurrentBibliography = null;
                    RenderNow(true);
                    SetStatus("已移除本次载入的文献库，源码和 .bib 文件均保留", true);
                }));
            }
            var diagnostics = Item("引用诊断…", null, delegate { ScienceDialog(delegate { BrowseReferences(true); }); });
            diagnostics.IsEnabled = available;
            diagnostics.ToolTip = "检查缺失、重复、冲突、同 DOI 异键和未引用的文献";
            menu.Items.Add(diagnostics);
            string doi = SelectedDoi();
            var open = Item("打开选中的 DOI", null, delegate { OpenDoi(doi); });
            open.IsEnabled = doi != null && available;
            open.ToolTip = doi == null ? "选择一个 DOI，或直接单击预览中的 DOI 链接" : DoiReference.Url(doi);
            menu.Items.Add(open);
            return menu;
        }

        private void SetCitationStyle(CitationStyle style)
        {
            if (CurrentBibliography == null || CurrentBibliography.Style == style) return;
            CurrentBibliography = CurrentBibliography.WithStyle(style);
            RenderNow(true);
            SetStatus("本文预览与导出使用 " + CitationFormatter.Name(style) + "，源码保持不变", true);
        }

        private string SelectedDoi()
        {
            string selected = null;
            if (viewMode != ViewMode.Source && preview.Selection != null && !preview.Selection.IsEmpty)
            {
                if (preview.Selection.Start.GetOffsetToPosition(preview.Selection.End) < 1024)
                    selected = preview.Selection.Text;
            }
            if (String.IsNullOrWhiteSpace(selected) && viewMode != ViewMode.Preview && source.SelectionLength < 1024)
                selected = source.SelectedText;
            return DoiReference.FromField(selected) ?? DoiReference.InText(selected);
        }

        private void OpenDoi(string doi)
        {
            if (doi != null) HandleLink(LinkPolicy.Resolve(DoiReference.Url(doi), null), false);
        }

        private void ScienceDialog(Action show)
        {
            reviewModalDepth++;
            try { show(); }
            finally { reviewModalDepth--; ResumeExternalCheck(); }
        }

        private int ChooseBibliographyEncoding(string name, DecodedText proposed)
        {
            string sample = proposed.Text.Length > 260 ? proposed.Text.Substring(0, 260) + "…" : proposed.Text;
            var labels = new List<string>();
            var pages = new List<int>();
            if (!proposed.Format.LossyDecode && proposed.Format.CodePage != 936 && proposed.Format.CodePage != 1252)
            {
                labels.Add(proposed.Format.EncodingLabel);
                pages.Add(proposed.Format.CodePage);
            }
            labels.Add("简体中文 (936)"); pages.Add(936);
            labels.Add("西欧 (1252)"); pages.Add(1252);
            labels.Add("取消");
            int selected = ThemedDialog.Show(Host, "选择文献库编码",
                name + " 未能按 UTF-8 读取。以下内容用 " + proposed.Format.EncodingLabel + " 预览，可能出现乱码。\n"
                + "请选择文件原始编码。不能确定时请取消，并将文献库另存为 UTF-8 后重试。",
                sample, DialogIcon.Warning, labels.ToArray(), labels.Count - 1, labels.Count - 1);
            return selected >= 0 && selected < pages.Count ? pages[selected] : 0;
        }

        private void LoadBibliography(bool append)
        {
            var chooser = new OpenFileDialog {
                Title = (append ? "追加" : "载入") + "本地文献库或 Zotero 导出（可多选）",
                Filter = "BibTeX / BibLaTeX (*.bib;*.bibtex)|*.bib;*.bibtex",
                CheckFileExists = true, Multiselect = true
            };
            int generation = documentGeneration;
            if (chooser.ShowDialog(Host) != true || generation != documentGeneration) return;
            ImportBibliographies(chooser.FileNames, append);
        }

        private int ImportBibliography(string path)
        {
            return ImportBibliographies(new[] { path }, false);
        }

        private int ImportBibliographies(string[] paths, bool append)
        {
            return ImportWithStyle(paths, append, null);
        }

        private int ImportWithStyle(string[] paths, bool append, CitationStyle? style)
        {
            int generation = documentGeneration;
            Bibliography previous = CurrentBibliography;
            try
            {
                var library = Bibliography.LoadFiles(paths, append ? previous : null, ChooseBibliographyEncoding);
                if (library == null || generation != documentGeneration || CurrentBibliography != previous) return -1;
                if (style.HasValue) library = library.WithStyle(style.Value);
                else if (previous != null) library = library.WithStyle(previous.Style);
                CurrentBibliography = library;
                RenderNow(true);
                var snapshot = ScienceSnapshot();
                if (snapshot == null || snapshot.Citations == null) throw new InvalidOperationException("未能完成当前文档的引用检查。");
                int missing = snapshot.Citations.Missing.Count;
                string message = "已载入 " + library.Entries.Count + " 条文献（" + library.EncodingLabel + "）";
                if (library.Ignored > 0) message += "，跳过 " + library.Ignored + " 条重复或格式异常的记录";
                if (library.DuplicateCount > 0) message += "，重复键 " + library.DuplicateCount + " 个，其中 " + library.ConflictCount + " 个字段冲突";
                if (library.RepeatedDoiCount > 0) message += "，" + library.RepeatedDoiCount + " 个 DOI 对应多个键";
                if (library.Incomplete > 0) message += "，" + library.Incomplete + " 条记录含过长字段";
                if (missing > 0) message += "，有 " + missing + " 个引用键未找到";
                SetStatus(message, true);
                if (missing > 0 || library.Ignored > 0 || library.Incomplete > 0 || library.RepeatedDoiCount > 0)
                {
                    if (library.ProblemKeys.Count > 0) message += "。\n受影响的键包括 " + String.Join("、", library.ProblemKeys);
                    ThemedDialog.Inform(Host, "请检查文献库", message + "。\n同键采用首条有效记录。可通过“科研 → 引用诊断”核对。", DialogIcon.Warning);
                }
                return missing;
            }
            catch (Exception ex)
            {
                if (generation == documentGeneration && CurrentBibliography != previous)
                {
                    CurrentBibliography = previous;
                    RenderNow(true);
                }
                ThemedDialog.Inform(Host, "无法载入文献库", ex.Message + (previous == null ? "" : "\n原文献库仍保留。"), DialogIcon.Warning);
                return -1;
            }
        }

        // In source-only mode there is no live formula layout. Build a temporary preview with
        // the same library but no image loader, so inspecting the list does not change views.
        private RenderResult ScienceSnapshot()
        {
            if (viewMode != ViewMode.Source)
            {
                if (previewStale || lastMarkdownText != source.Text || lastRender == null) RenderNow(true);
                if (lastRender != null && !previewStale && lastMarkdownText == source.Text) return lastRender;
            }
            try
            {
                var options = new PreviewRenderOptions {
                    Palette = ReaderApp.Palette, Bibliography = CurrentBibliography,
                    BaseDirectory = currentPath == null ? null : Path.GetDirectoryName(currentPath)
                };
                return new FlowDocumentRenderer(options).Render(MarkdownParser.Parse(source.Text));
            }
            catch (Exception ex)
            {
                ThemedDialog.Inform(Host, "无法检查文档", ex.Message, DialogIcon.Warning);
                return null;
            }
        }

        private void BrowseFormulas()
        {
            RenderResult snapshot = ScienceSnapshot();
            if (snapshot == null) return;
            if (snapshot.Formulas.Count == 0)
            {
                SetStatus("本文没有可识别的公式。可用 $…$ 或 $$…$$ 标记公式。", true);
                return;
            }
            int problems = 0, displayed = 0;
            foreach (var item in snapshot.Formulas)
            {
                if (!String.IsNullOrEmpty(item.Diagnosis)) problems++;
                if (item.Display) displayed++;
            }
            string summary = "行内 " + (snapshot.Formulas.Count - displayed) + "   ·   块级 " + displayed + "   ·   需要检查 " + problems;
            int generation = documentGeneration;
            string original = source.Text;
            string previous = null, folded = "", compact = "";
            var sections = new FormulaSections(snapshot);
            var dialog = new ScienceListDialog<FormulaInfo>(Host, "公式目录与诊断", summary + "   ·   输入 #1 精确查编号", "按公式、标签、#编号或诊断筛选", "只看问题",
                "定位公式", "查看源码", snapshot.Formulas,
                sections.Describe,
                delegate(FormulaInfo item, string query, bool onlyProblems)
                {
                    if (onlyProblems && item.Diagnosis == null) return false;
                    if (query.Length == 0) return true;
                    if (query[0] == '#') return sections.NumberMatches(item, query);
                    if (previous != query)
                    {
                        previous = query;
                        folded = FormulaSearch.Fold(query);
                        compact = FormulaSearch.Compact(query);
                    }
                    return FormulaSearch.Matches(item, folded, compact, StringComparison.OrdinalIgnoreCase)
                        || (item.Diagnosis ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                });
            if (sections.Names.Count > 1) dialog.SetScope("按章节筛选", sections.Names, sections.Includes);
            dialog.SetAdditional("放大与导出…", item => !item.Fallback,
                item => FormulaDialog.Open(dialog, item, ReaderApp.Palette["Text"]));
            if (dialog.ShowBrowser() != true || dialog.Selected == null) return;
            if (generation != documentGeneration || source.Text != original)
            {
                SetStatus("文档已变化，请重新打开公式目录", true);
                return;
            }
            LocateFormula(snapshot.Formulas.IndexOf(dialog.Selected), dialog.UsedSecondary);
        }

        private void LocateFormula(int ordinal, bool revealSource)
        {
            if ((revealSource && viewMode == ViewMode.Preview) || (!revealSource && viewMode == ViewMode.Source))
                SetViewMode(ViewMode.Split);
            RenderResult snapshot = ScienceSnapshot();
            if (snapshot == null || ordinal < 0 || ordinal >= snapshot.Formulas.Count) return;
            FormulaInfo info = snapshot.Formulas[ordinal];
            PushHistory();
            suppressScrollSync = true;
            try
            {
                if (viewMode != ViewMode.Source && snapshot.Document == preview.Document)
                {
                    ScrollPreviewToElement(info.Container);
                    MarkFormulaTarget(info);
                    if (!revealSource) preview.Focus();
                }
                if (viewMode != ViewMode.Preview)
                {
                    ScrollSourceToLine(info.Line, revealSource);
                    SelectFormulaSource(info);
                }
                SetStatus("第 " + (info.Line + 1) + " 行 · " + (info.Diagnosis ?? "公式已排版"), true);
            }
            finally
            {
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate { suppressScrollSync = false; }));
            }
        }

        // Briefly outline the actual object, including when several formulas occupy one line.
        // Drawing above the preview also keeps the outline out of copied images and SVG.
        private void MarkFormulaTarget(FormulaInfo info)
        {
            if (formulaMarkerTimer == null)
            {
                formulaMarkerTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.8) };
                formulaMarkerTimer.Tick += delegate { ClearFormulaTarget(); };
            }
            formulaMarkerTimer.Stop();
            locatedFormula = info;
            formulaMarkerTimer.Start();
            findOverlay.InvalidateVisual();
        }

        private void ClearFormulaTarget()
        {
            if (formulaMarkerTimer != null) formulaMarkerTimer.Stop();
            if (locatedFormula == null) return;
            locatedFormula = null;
            findOverlay.InvalidateVisual();
        }

        private void SelectFormulaSource(FormulaInfo info)
        {
            string value = source.Text;
            int start = LogicalLineStart(info.Line);
            if (start < 0) return;
            int end = LogicalLineStart(info.EndLine + 1);
            if (end < 0) end = value.Length;
            while (end > start && (value[end - 1] == '\r' || value[end - 1] == '\n')) end--;
            if (!info.Display)
            {
                if (info.Offset >= 0 && info.RawBlock != null &&
                    info.SourceLength > 0 && info.SourceLength <= info.RawBlock.Length - info.Offset)
                {
                    int delimiter = info.RawBlock[info.Offset] == '$' ? 1 : 2;
                    int body = info.SourceLength < 2 * delimiter ? -1 : info.RawBlock.IndexOf(info.Source, info.Offset + delimiter,
                        info.SourceLength - 2 * delimiter, StringComparison.Ordinal);
                    if (body >= 0)
                    {
                        int line = info.Line;
                        for (int i = info.Offset; i < body; i++) if (info.RawBlock[i] == '\n') line++;
                        int left = SourceFormulaColumn(value, info.RawBlock, body, line);
                        for (int i = body; i < body + info.Source.Length; i++) if (info.RawBlock[i] == '\n') line++;
                        int right = SourceFormulaColumn(value, info.RawBlock, body + info.Source.Length, line);
                        if (left >= start && right > left && right <= end) { source.Select(left, right - left); return; }
                    }
                }
                else if (info.Offset >= 0 && info.RawCells != null && info.Column < info.RawCells.Count)
                {
                    // A table cell stores \| as |. Match cells in order and restore
                    // both endpoints to the actual TextBox, including the escapes.
                    string row = value.Substring(start, end - start);
                    List<int> escapes;
                    string parsed = MarkdownParser.TableSourceText(row, out escapes);
                    int cursor = 0;
                    for (int cell = 0; cell <= info.Column; cell++)
                    {
                        string raw = info.RawCells[cell];
                        if (raw.Length == 0) continue;
                        int position = parsed.IndexOf(raw, cursor, StringComparison.Ordinal);
                        if (position < 0) break;
                        if (cell == info.Column && info.Offset + info.SourceLength <= raw.Length)
                        {
                            int delimiter = raw[info.Offset] == '$' ? 1 : 2;
                            int body = raw.IndexOf(info.Source, info.Offset + delimiter, info.SourceLength - 2 * delimiter, StringComparison.Ordinal);
                            if (body >= 0)
                            {
                                int left = TableSourceColumn(escapes, position + body);
                                int right = TableSourceColumn(escapes, position + body + info.Source.Length);
                                source.Select(start + left, right - left);
                                return;
                            }
                        }
                        cursor = position + raw.Length;
                    }
                }
                source.Select(start, 0);
                return;
            }
            source.Select(start, end - start);
        }

        private int SourceFormulaColumn(string value, string raw, int offset, int line)
        {
            int row = LogicalLineStart(line);
            if (row < 0) return -1;
            int end = LogicalLineStart(line + 1);
            if (end < 0) end = value.Length;
            int first = raw.LastIndexOf('\n', offset - 1) + 1;
            int last = raw.IndexOf('\n', offset);
            if (last < 0) last = raw.Length;
            int origin = value.IndexOf(raw.Substring(first, last - first), row, end - row, StringComparison.Ordinal);
            return origin < 0 ? -1 : origin + offset - first;
        }

        private static int TableSourceColumn(List<int> escapes, int offset)
        {
            foreach (int slash in escapes)
            {
                if (slash >= offset) break;
                offset++;
            }
            return offset;
        }

        private ScienceListDialog<ReferenceRow> ReferenceDialog(CitationIndex citations, bool diagnostics)
        {
            Bibliography library = CurrentBibliography;
            int missing = citations.Missing.Count, used = citations.Used.Count;
            int unused = library == null ? 0 : library.Entries.Count - used;
            int duplicates = library == null ? 0 : library.DuplicateCount;
            int conflicts = library == null ? 0 : library.ConflictCount;
            int repeatedDoi = library == null ? 0 : library.RepeatedDoiCount;
            string summary = library == null ? "本文未载入文献库   ·   待核对 " + missing + " 个键" :
                "已引用 " + used + "   ·   未引用 " + unused + "   ·   缺失 " + missing + "   ·   重复键 " + duplicates
                + "（冲突 " + conflicts + "）   ·   同 DOI " + repeatedDoi + " 组";
            var rows = ReferenceRow.Create(library, citations);
            var dialog = new ScienceListDialog<ReferenceRow>(Host, diagnostics ? "引用诊断" : "查阅与插入引用", summary,
                "按作者、题名、年份、DOI、来源文件或引用键筛选", null,
                diagnostics ? "定位首处" : "插入引用", diagnostics ? "插入引用" : "定位首处", rows,
                row => row.Details(), (row, query, unusedToggle) => row.Matches(query));
            int initial = !diagnostics ? 0 : missing > 0 ? 1 : conflicts > 0 ? 3 : duplicates > 0 ? 2 : repeatedDoi > 0 ? 4 : unused > 0 ? 5 : 0;
            dialog.SetScope("按引用状态筛选", new[] { "全部条目", "缺失的键", "重复键（含冲突）", "同键冲突", "同 DOI 异键", "未引用", "只看已引用" },
                (row, index) => row.InScope(index), initial);
            Func<ReferenceRow, bool> canInsert = row => row.Entry != null && !source.IsReadOnly;
            Func<ReferenceRow, bool> canLocate = row => row.Origin != null;
            dialog.PrimaryEnabled = diagnostics ? canLocate : canInsert;
            dialog.SecondaryEnabled = diagnostics ? canInsert : canLocate;
            dialog.SetAdditional("打开 DOI", row => row.Entry != null && row.Entry.Doi != null, null);
            dialog.SetChoiceMenu("复制引文", row => row.Entry != null, row => ReferenceCopyMenu(dialog, row.Entry));
            return dialog;
        }

        private void BrowseReferences(bool diagnostics)
        {
            Bibliography library = CurrentBibliography;
            RenderResult snapshot = ScienceSnapshot();
            if (snapshot == null || snapshot.Citations == null) return;
            if (library == null && snapshot.Citations.Missing.Count == 0)
            {
                SetStatus("本文未找到 [@key] 格式的引用。可先载入本地 BibTeX 文献库。", true);
                return;
            }
            int generation = documentGeneration;
            string original = source.Text;
            int insert = source.SelectionStart + source.SelectionLength;
            var dialog = ReferenceDialog(snapshot.Citations, diagnostics);
            if (dialog.ShowBrowser() != true || dialog.Selected == null) return;
            if (generation != documentGeneration || source.Text != original || library != CurrentBibliography)
            {
                SetStatus("文档或文献库已变化，请重新打开引用列表", true);
                return;
            }
            var entry = dialog.Selected.Entry;
            if (dialog.UsedAdditional) { if (entry != null) OpenDoi(entry.Doi); return; }
            if (diagnostics != dialog.UsedSecondary)
            {
                LocateReference(dialog.Selected.Origin);
                return;
            }
            if (entry == null || source.IsReadOnly) { SetStatus("未找到条目或文档只读，本次未插入引用", true); return; }
            if (viewMode == ViewMode.Preview) SetViewMode(ViewMode.Split);
            ChangeRange(insert, 0, entry.Citation, false);
            source.Focus();
            RenderNow(true);
            SetStatus("已插入 " + entry.Citation + "，可按 Ctrl+Z 撤销", true);
        }

        private void LocateReference(string origin)
        {
            if (origin == null) return;
            if (viewMode == ViewMode.Source) SetViewMode(ViewMode.Split);
            PushHistory();
            if (!ScrollToAnchor(origin)) return;
            var element = FindAnchor(origin);
            if (element != null && preview.Selection != null)
                preview.Selection.Select(element.ContentStart, element.ContentEnd);
            preview.Focus();
        }
    }
}
