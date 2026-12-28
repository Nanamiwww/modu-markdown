using System;
using System.Diagnostics;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private int flowTicket;
        private bool longFlowPending;
        private Action onFlowReady;

        private void WhenFlowReady(Action action)
        {
            if (longFlowPending) onFlowReady += action;
            else Dispatcher.BeginInvoke(DispatcherPriority.Loaded, action);
        }

        private void CancelLongFlow()
        {
            if (!longFlowPending) return;
            flowTicket++;
            longFlowPending = false;
            onFlowReady = null;
            locationPending = false;
            deferredPosition = null;
            deferredEnd = false;
        }

        private void StartLongFlow(MarkdownDocument markdown, string text, PreviewRenderOptions options, string priorFailure)
        {
            ClearPreview();
            ResetReviewOwner();
            int ticket = ++flowTicket;
            longFlowPending = true;
            var watch = Stopwatch.StartNew();
            int generation = documentGeneration;
            // No provisional block enters the search/annotation maps. The first page
            // has no active links or tasks until the matching full layout is committed.
            var first = new PreviewRenderOptions { Palette = options.Palette, BaseDirectory = options.BaseDirectory,
                Images = options.Images, Bibliography = options.Bibliography, ReadingFont = options.ReadingFont,
                FontSize = options.FontSize, LineSpacing = options.LineSpacing, ParagraphGap = options.ParagraphGap };
            preview.Document = new FlowDocumentRenderer(first).FirstPage(markdown);
            UpdatePreviewPadding();
            var builder = new FlowDocumentRenderer(options);
            RenderResult whole = null;
            Action advance = null;
            advance = delegate
            {
                if (windowClosed || ticket != flowTicket || generation != documentGeneration) return;
                try
                {
                    if (whole == null) whole = builder.BeginFlow(markdown);
                    if (!builder.ContinueFlow(11))
                    {
                        Dispatcher.BeginInvoke(DispatcherPriority.Background, advance);
                        return;
                    }
                    if (source.Text != text) { CancelLongFlow(); ScheduleRender(); return; }
                    var ready = onFlowReady;
                    longFlowPending = false;
                    onFlowReady = null;
                    double offset = previewScroll == null ? 0 : previewScroll.VerticalOffset;
                    CommitFlow(whole,text,options,offset,priorFailure);
                    SetRenderDelay(watch);
                    if (ready != null) WhenFlowReady(ready);
                    SetStatus("全文已就绪",true);
                }
                catch (Exception)
                {
                    // The normal path also supplies the complete user-facing error and
                    // falls back to source mode if a particular block cannot be rendered.
                    CancelLongFlow();
                    RenderNow(true,markdown);
                }
            };
            Dispatcher.BeginInvoke(DispatcherPriority.Background, advance);
        }
    }
}
