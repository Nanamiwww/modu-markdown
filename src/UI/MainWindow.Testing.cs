using System.Windows;
using System.Windows.Controls;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    /// <summary>Hooks used only by the built-in self-test (Tests/SelfTest.cs) to drive a window without showing it.</summary>
    public sealed partial class MainWindow
    {
        internal void DeferPreviewReflowForTest() { DeferPreviewReflow(); }
        internal int HistoryCountForTest { get { return history.BackCount; } }
        internal bool IndentForTest(bool back) { return IndentSelection(back); }
        internal bool ListForTest() { return ContinueList(); }
        internal void ReplaceForTest(string query, string value, bool regex, bool word)
        {
            OpenReplace();
            wholeWord.IsChecked = word;
            regexMode.IsChecked = regex;
            findBox.Text = query;
            replacement.Text = value;
            RecomputeFind(true);
            AwaitSearchForTest();
            ReplaceSource(true);
            AwaitSearchForTest();
        }

        private void AwaitSearchForTest()
        {
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while (searching && timeout.ElapsedMilliseconds < 4000)
            {
                Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new System.Action(delegate { }));
                System.Threading.Thread.Sleep(2);
            }
            if (searching) throw new System.TimeoutException("查找结果未返回");
        }
        internal TextBox SourceBoxForTest { get { return source; } }
        internal Grid SourcePanelForTest { get { return sourcePanel; } }
        internal ListBox OutlineListForTest { get { return outlineList; } }
        internal bool InfoBarVisibleForTest { get { return infoBar.Visibility == Visibility.Visible; } }
        internal string DraftPathForTest { get { return draftSession.DraftPath; } }
        internal bool IsDirtyForTest { get { return IsDirty; } }
        internal System.Windows.Threading.DispatcherTimer DraftDeadlineForTest { get { return draftDeadlineTimer; } }

        internal bool LoadFileForTest(string path) { return LoadFile(path, 0, null, null); }
        internal bool SaveForTest() { return SaveDocument(false); }
        internal void NewDocumentForTest() { NewDocument(); }
        internal void OpenAfterConfirmForTest(string path) { NavigateToFile(path, null, true); }
        internal void SaveDraftForTest() { SaveDraftIfDirty(); }
        internal void RestoreDraftForTest(DraftInfo draft) { RestoreDraft(draft); }
        internal void CheckDiskStateForTest() { CheckDiskState(); }
        internal void RenderForTest() { RenderNow(false); }
        internal void ShowFindForTest(string query) { OpenFindBar(); findBox.Text = query; }
        internal void SetFindTextForTest(string query) { findBox.Text = query; }
        internal void StepFindForTest(int direction) { StepFind(direction); }
        internal void CloseFindForTest() { CloseFindBar(); }
        internal string FindCountForTest { get { return findCount.Text; } }
        internal System.Windows.Documents.FlowDocument PreviewDocumentForTest { get { return preview.Document; } }
        internal System.Windows.Media.DrawingGroup FindHighlightDrawingForTest()
        {
            System.Windows.Media.DrawingGroup highlights = new System.Windows.Media.DrawingGroup();
            using (System.Windows.Media.DrawingContext drawing = highlights.Open()) PaintFindMatches(drawing);
            return highlights;
        }
        internal TextFormat FormatForTest { get { return format; } }
        internal void ReopenWithEncodingForTest(int codePage) { ReopenWithEncoding(codePage); }
        internal void ReloadForTest() { ReloadFromDisk(); }
        internal void SetSaveEncodingForTest(int codePage, bool bom) { SetSaveEncoding(codePage, bom); }
        internal void SetLineEndingForTest(LineEnding ending) { SetLineEnding(ending); }
    }
}
