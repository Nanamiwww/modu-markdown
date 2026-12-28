using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    internal static class ReleaseChannel
    {
        internal static event Action Changed;
        internal static string Status = "尚未检查更新";
        internal static bool Busy, Updated;
        internal static ReleaseUpdate Candidate;
        private static CancellationTokenSource pending;
        private static bool automatic;
        internal static readonly string Manager = ReleaseUpdate.PackageManager(typeof(ReleaseChannel).Assembly.Location);
        private static string Preference { get { return Path.Combine(AppSettings.DataDirectory,"stable-updates.enabled"); } }
        internal static bool Enabled
        {
            get
            {
                if (AppSettings.PrivateSession || Manager != null) return false;
                try { return File.Exists(Preference) && new FileInfo(Preference).Length == 6 && File.ReadAllText(Preference) == "stable"; }
                catch { return false; }
            }
        }
        internal static void SetEnabled(bool enabled)
        {
            if (AppSettings.PrivateSession || Manager != null) return;
            try
            {
                if (enabled && !Enabled)
                {
                    Directory.CreateDirectory(AppSettings.DataDirectory);
                    using (var file = new FileStream(Preference, FileMode.CreateNew, FileAccess.Write))
                    using (var writer = new StreamWriter(file)) writer.Write("stable");
                }
                else if (!enabled && Enabled)
                {
                    File.Delete(Preference);
                    if (automatic) Cancel();
                }
                if (!Busy && !Updated) Status = enabled ? "已开启，下次启动时将检查正式版。" : "自动升级已关闭。";
            }
            catch (Exception) { Status = "无法更改设置，请检查数据目录的写入权限。"; }
            Notify();
        }
        private static void Notify() { if (Changed != null) Changed(); }
        internal static void Start(Application app)
        {
            if (!Enabled || Path.GetFileName(typeof(ReleaseChannel).Assembly.Location) != "ModuMarkdown.exe") return;
            var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(7) };
            timer.Tick += delegate
            {
                timer.Stop();
                if (!Busy && !Updated && Enabled && Candidate == null) Run(true, false);
            };
            app.Exit += delegate { timer.Stop(); Cancel(); };
            timer.Start();
        }
        internal static void Cancel() { if (pending != null) pending.Cancel(); }

        internal static async void Run(bool auto, bool install)
        {
            if (Busy || Updated || AppSettings.PrivateSession || (auto && !Enabled) || (install && Manager != null)) return;
            Busy = true;
            automatic = auto;
            pending = new CancellationTokenSource(TimeSpan.FromSeconds(80));
            CancellationToken token = pending.Token;
            try
            {
                if (!install)
                {
                    Candidate = null;
                    Status = "正在检查 GitHub 正式版…";
                    Notify();
                    Candidate = await Task.Run(() => ReleaseUpdate.Check(token));
                    token.ThrowIfCancellationRequested();
                }
                var item = Candidate;
                if (item == null) return;
                if (!item.IsNewer(ReaderApp.Version))
                    Status = "没有可用更新。最新正式版为 " + item.Version + "。";
                else if (Manager != null)
                    Status = "发现正式版 " + item.Version + "，请通过 " + Manager + " 升级。";
                else if (!item.Complete)
                    Status = "已发现 " + item.Version + "，发布信息不完整，请前往发布页核对。";
                else if (!auto && !install)
                    Status = String.Format("发现正式版 {0}  ·  {1:0.0} MB",item.Version,item.ZipSize/1048576.0);
                else
                {
                    Status = "正在下载并校验 " + item.Version + "…";
                    Notify();
                    byte[] program = await Task.Run(() => item.Download(token));
                    token.ThrowIfCancellationRequested();
                    if (auto && !Enabled) throw new OperationCanceledException();
                    Status = "正在保留旧版本并替换主程序…";
                    Notify();
                    // The final local operation is short and atomic. Do not allow shutdown
                    // or another UI action between consent and committing the replacement.
                    string backup = item.Install(typeof(ReleaseChannel).Assembly.Location, ReaderApp.Version, program, token);
                    Updated = true;
                    Status = "已安装 " + item.Version + "，下次打开生效。旧版保存在同一目录的 " + Path.GetFileName(backup);
                    foreach (MainWindow w in ReaderApp.MainWindows) w.NotifyInstalled(item.Version);
                }
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested || e is OperationCanceledException) Status = "已取消或连接超时，未安装更新。";
                else if (e is InvalidDataException || e is InvalidOperationException) Status = e.Message;
                else if (e is IOException || e is UnauthorizedAccessException)
                    Status = "未能安装更新，请检查文件占用、磁盘空间和目录写入权限。也可前往发布页手动下载。";
                else Status = "检查或下载失败。请检查网络连接或稍后重试。";
            }
            finally
            {
                pending.Dispose(); pending = null; Busy = false; automatic = false;
                Notify();
            }
        }
    }

    internal sealed class UpdateWindow : Window
    {
        readonly Button check = new Button(), install = new Button();
        readonly CheckBox auto = new CheckBox();
        readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 15, Margin = new Thickness(0,18,0,16) };
        internal UpdateWindow()
        {
            Title = "墨读 · 检查更新与自动升级";
            Width = 480; MaxHeight = Math.Max(300,SystemParameters.WorkArea.Height-48);
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty,"Surface");
            SetResourceReference(ForegroundProperty,"Text");
            var panel = new StackPanel { Margin = new Thickness(25,22,25,20) };
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var brand = new StackPanel { Orientation = Orientation.Horizontal };
            brand.Children.Add(BrandIcon.Create(46));
            var head = new StackPanel { Margin = new Thickness(14,0,0,0) };
            head.Children.Add(new TextBlock { Text="墨读 Markdown",FontSize=19,FontWeight=FontWeights.SemiBold });
            head.Children.Add(new TextBlock { Text="当前版本  " + ReaderApp.Version,Margin=new Thickness(0,3,0,0) });
            brand.Children.Add(head); panel.Children.Add(brand);
            status.SetResourceReference(ForegroundProperty,"Accent");
            panel.Children.Add(status);
            auto.Content = "启动后自动检查并升级到最新正式版";
            auto.SetResourceReference(ForegroundProperty,"Text");
            auto.Click += delegate { ReleaseChannel.SetEnabled(auto.IsChecked == true); };
            panel.Children.Add(auto);
            var info = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(0,10,0,14),
                Text = "仅连接 GitHub 查询公开版本和下载更新，不发送笔记或文件路径。校验后只替换主程序，原程序留作备份。当前窗口和文档保持打开，下次启动生效。" };
            if (ReleaseChannel.Manager != null)
                info.Text = "此副本由 " + ReleaseChannel.Manager + " 管理。可手动连接 GitHub 查询版本，不发送笔记或文件路径。请通过包管理器升级。";
            info.SetResourceReference(ForegroundProperty,"Muted"); panel.Children.Add(info);
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            var page = new Button { Content = "发布页 ↗",IsEnabled = !AppSettings.PrivateSession };
            page.Click += delegate
            {
                try { Process.Start(new ProcessStartInfo(ReleaseUpdate.Releases) { UseShellExecute=true }); }
                catch { status.Text = "无法打开浏览器。请访问 " + ReleaseUpdate.Releases; }
            };
            check.Click += delegate { if (ReleaseChannel.Busy) ReleaseChannel.Cancel(); else ReleaseChannel.Run(false,false); };
            install.Content = "下载并安装";
            install.Click += delegate { ReleaseChannel.Run(false,true); };
            var close = new Button { Content="关闭",IsCancel=true };
            close.Click += delegate { Close(); };
            foreach (Button button in new[]{ page,close,check,install })
            {
                button.Margin=new Thickness(5,4,0,0);
                button.SetResourceReference(StyleProperty,button==install || button==check ? "PrimaryButton" : "TextButton");
                actions.Children.Add(button);
            }
            panel.Children.Add(actions);
            Loaded += delegate { ReleaseChannel.Changed += Refresh; Refresh(); };
            Closed += delegate { ReleaseChannel.Changed -= Refresh; };
            Refresh();
        }
        private void Refresh()
        {
            bool offline = AppSettings.PrivateSession;
            status.Text = offline ? "临时会话已停用更新与联网检查。" : ReleaseChannel.Status;
            auto.IsEnabled = !offline && ReleaseChannel.Manager == null; auto.IsChecked = ReleaseChannel.Enabled;
            check.Content = ReleaseChannel.Busy ? "取消" : "检查更新";
            check.IsEnabled = !offline && !ReleaseChannel.Updated;
            var item = ReleaseChannel.Candidate;
            install.Visibility = !offline && ReleaseChannel.Manager == null && !ReleaseChannel.Busy && !ReleaseChannel.Updated && item != null && item.Complete &&
                item.IsNewer(ReaderApp.Version) ? Visibility.Visible : Visibility.Collapsed;
        }
    }
    public sealed partial class MainWindow
    {
        internal void NotifyInstalled(string version) { SetStatus("墨读 " + version + " 已安装，下次启动生效",true); }
    }
}
