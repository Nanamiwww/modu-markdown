using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace CodexMarkdownReader.UI
{
    // Only the last request may replace the visible rows. Small lists and clears
    // update immediately. Workers receive immutable snapshots, never WPF controls.
    internal sealed class ResearchFilter : IDisposable
    {
        private readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
        private CancellationTokenSource current;
        internal bool Pending { get { return current!=null; } }

        internal void Run<T>(bool deferred,Func<CancellationToken,T> search,Action<T> ready,Action<string> failed)
        {
            Cancel();
            if (!deferred) { ready(search(CancellationToken.None));return; }
            var request=current=new CancellationTokenSource();
            var token=request.Token;
            Task.Run(async delegate
            {
                T result=default(T);
                string error=null;
                try
                {
                    await Task.Delay(105,token).ConfigureAwait(false);
                    result=search(token);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { error=ex.Message; }
                await dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate
                {
                    request.Dispose();
                    if (request!=current) return;
                    current=null;
                    if (error==null) ready(result);
                    else failed(error);
                }));
            });
        }

        private void Cancel()
        {
            if (current!=null) current.Cancel();
            current=null;
        }
        public void Dispose() { Cancel(); }
    }
}
