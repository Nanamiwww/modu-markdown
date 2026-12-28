using System;
using System.Threading;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.UI
{
    /// <summary>One worker per window. Only the newest pending edit needs parsing.</summary>
    internal sealed class PreviewQueue
    {
        private readonly object gate = new object();
        private volatile int generation;
        private Action pending;
        private bool active;

        public void Cancel()
        {
            lock (gate)
            {
                generation++;
                pending = null;
            }
        }

        public void Enqueue(string text, string root, ImageCache images, Dispatcher dispatcher, Action<MarkdownDocument> apply)
        {
            lock (gate)
            {
                int version = ++generation;
                pending = delegate
                {
                    if (generation != version) return;
                    MarkdownDocument document = null;
                    try
                    {
                        document = MarkdownParser.Parse(text);
                        if (images != null && text.IndexOf("![", StringComparison.Ordinal) >= 0)
                        {
                            foreach (var image in DocumentImages.Collect(document, root))
                            {
                                if (generation != version) return;
                                if (!LinkPolicy.IsImagePath(image.Path)) continue;
                                BitmapSource bitmap;
                                int w, h;
                                images.TryGet(image.Path, out bitmap, out w, out h);
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // RenderNow handles a failed parse, including the user-facing error.
                    }
                    if (generation != version || dispatcher.HasShutdownStarted) return;
                    dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                    {
                        if (generation == version) apply(document);
                    }));
                };
                StartWorker();
            }
        }

        // Always called under gate. A new edit may arrive after Drain observes
        // an empty queue but before it retires, so recheck pending in finally.
        private void StartWorker()
        {
            if (!active && pending != null) active = ThreadPool.QueueUserWorkItem(Drain);
        }

        private void Drain(object state)
        {
            try
            {
                while (true)
                {
                    Action next;
                    lock (gate)
                    {
                        next = pending;
                        pending = null;
                    }
                    if (next == null) return;
                    try { next(); }
                    catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
                }
            }
            finally
            {
                lock (gate)
                {
                    active = false;
                    StartWorker();
                }
            }
        }
    }
}
