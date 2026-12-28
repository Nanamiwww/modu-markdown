using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    // Keep a document, its paginator and all rasterization on a single dedicated WPF thread.
    internal sealed class PublicationWorker : IDisposable
    {
        private Dispatcher background;
        private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        private volatile bool disposed;

        internal PublicationWorker()
        {
            using (var ready = new ManualResetEventSlim())
            {
                var thread = new Thread(new ThreadStart(delegate
                {
                    background = Dispatcher.CurrentDispatcher;
                    ready.Set();
                    Dispatcher.Run();
                })) { IsBackground = true, Name = "墨读 · 导出" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                ready.Wait();
            }
        }

        internal void Post<T>(Func<T> work, Action<T,Exception> done)
        {
            if (disposed) throw new ObjectDisposedException("PublicationWorker");
            background.BeginInvoke(new Action(delegate
            {
                T result = default(T);
                Exception error = null;
                try { result = work(); }
                catch (Exception ex) { error = ex; }
                if (!disposed) ui.BeginInvoke(new Action(delegate { if (!disposed) done(result, error); }));
            }));
        }

        internal T Run<T>(Window owner, string title, Func<ExportProgress,T> work)
        {
            var dialog = new Window { Owner = owner, Title = title, Width = 415, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Foreground = ReaderApp.Palette["Text"], Background = ReaderApp.Palette["Surface"] };
            var panel = new StackPanel { Margin = new Thickness(22) };
            var status = new TextBlock { Text = "正在准备…", TextWrapping = TextWrapping.Wrap };
            var bar = new ProgressBar { IsIndeterminate = true, Height = 8, Margin = new Thickness(0,14,0,18) };
            var cancel = new Button { Content = "取消", MinWidth = 84, HorizontalAlignment = HorizontalAlignment.Right };
            panel.Children.Add(status);
            panel.Children.Add(bar);
            panel.Children.Add(cancel);
            dialog.Content = panel;
            var progress = new ExportProgress();
            bool finished = false;
            Action stop = delegate
            {
                cancel.IsEnabled = false;
                status.Text = progress.Cancel() ? "正在取消并清理临时文件…" : "正在完成最后的写入…";
            };
            cancel.Click += delegate { stop(); };
            dialog.PreviewKeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; stop(); }
            };
            dialog.Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (!finished) { e.Cancel = true; stop(); }
            };
            progress.Changed = delegate(double value, string text)
            {
                ui.BeginInvoke(new Action(delegate
                {
                    if (finished || !cancel.IsEnabled) return;
                    bar.IsIndeterminate = false;
                    bar.Value = value;
                    status.Text = text + "  " + value + "%";
                }));
            };
            T result = default(T);
            Exception error = null;
            dialog.Loaded += delegate
            {
                Post(delegate { return work(progress); }, delegate(T value, Exception ex)
                {
                    result = value;
                    error = ex;
                    finished = true;
                    dialog.Close();
                });
            };
            dialog.ShowDialog();
            if (!finished) { progress.Cancel(); throw new OperationCanceledException(); }
            if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
            return result;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            background.BeginInvokeShutdown(DispatcherPriority.Send);
        }
    }
}
