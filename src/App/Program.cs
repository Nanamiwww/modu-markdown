using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;
using Microsoft.Win32;

[assembly: AssemblyTitle("墨读 Markdown")]
[assembly: AssemblyDescription("面向科研阅读与写作的离线 Windows Markdown 编辑器")]
[assembly: AssemblyCompany("墨读 Markdown")]
[assembly: AssemblyProduct("墨读 Markdown")]
[assembly: AssemblyCopyright("Copyright © 2026")]
[assembly: AssemblyVersion("3.2.0.2")]
[assembly: AssemblyFileVersion("3.2.0.2")]
[assembly: AssemblyInformationalVersion(CodexMarkdownReader.ReaderApp.ProductVersion)]
[assembly: ComVisible(false)]

namespace CodexMarkdownReader
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            args = args ?? new string[0];
            bool probe = args.Length > 1 && String.Equals(args[0], "--render-probe", StringComparison.OrdinalIgnoreCase);
            bool selfTest = args.Length > 0 && String.Equals(args[0], "--self-test", StringComparison.OrdinalIgnoreCase);
            try
            {
                // Used by the self-test: renders one document in a separate process, so input that could crash cannot stop the test run.
                if (probe) return Tests.SelfTest.RenderProbe(args[1], args.Length > 2 ? args[2] : null);
                if (selfTest) return Tests.SelfTest.Run(args.Length > 1 ? args[1] : null);

                List<string> files = new List<string>();
                List<string> missing = new List<string>();
                bool positional = false, portable = false, ephemeral = false, skipUpdates = false;
                string directory = null;
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (String.IsNullOrWhiteSpace(arg)) continue;
                    if (!positional && arg == "--") { positional = true; continue; }
                    if (!positional && arg == "--private") { ephemeral = true; continue; }
                    if (!positional && arg == "--no-update") { skipUpdates = true; continue; }
                    if (!positional && arg == "--portable") { portable = true; continue; }
                    if (!positional && arg == "--data-dir")
                    {
                        if (++i >= args.Length || String.IsNullOrWhiteSpace(args[i])) throw new ArgumentException("请在 --data-dir 后指定可写入的文件夹。");
                        directory = args[i];
                        continue;
                    }
                    string full;
                    try { full = Path.GetFullPath(arg); }
                    catch { missing.Add(arg); continue; }
                    if (File.Exists(full)) files.Add(full); else missing.Add(arg);
                }

                if (!SelectStorage(directory, portable, ephemeral)) return 1;
                AppSettings.BackgroundWrites = true;
                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnLastWindowClose;
                app.DispatcherUnhandledException += OnUnhandledException;
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs fatal)
                { WriteCrashLog(fatal.ExceptionObject as Exception); };
                System.Threading.Tasks.TaskScheduler.UnobservedTaskException += delegate(object sender, System.Threading.Tasks.UnobservedTaskExceptionEventArgs problem)
                { WriteCrashLog(problem.Exception); problem.SetObserved(); };
                DesktopLayout.Register();
                ReaderApp.Initialize(app);
                ReaderApp.Settings.WriteFailed = delegate
                {
                    if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        foreach (MainWindow w in ReaderApp.MainWindows) w.ReportSettingsFailure();
                    }));
                };
                bool endingSession=false;
                app.SessionEnding += delegate { endingSession=true; };
                app.Exit += delegate
                {
                    while (!ReaderApp.Settings.FinishWrites() && !endingSession)
                    {
                        if (MessageBox.Show("设置或最近记录尚未写入，清除的历史也可能仍在磁盘上。请检查目录权限或解除文件占用后重试。\n\n是否重试？选择“否”将退出。",
                            "墨读 · 未能保存设置", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.Yes)!=MessageBoxResult.Yes) break;
                    }
                };

                MainWindow first = new MainWindow(files.Count > 0 ? files[0] : null, null, true);
                first.PendingStartupMessage = missing.Count > 0 ? "找不到以下文件：\n" + String.Join("\n", missing.ToArray()) : null;
                first.Show();
                if (!skipUpdates) ReleaseChannel.Start(app);
                for (int i = 1; i < files.Count; i++) first.OpenStartupTab(files[i]);
                return app.Run();
            }
            catch (Exception ex)
            {
                if (probe || selfTest) return 2;
                WriteCrashLog(ex);
                MessageBox.Show(ex.Message, "墨读 Markdown", MessageBoxButton.OK, MessageBoxImage.Error);
                return 2;
            }
        }

        private static bool SelectStorage(string directory, bool portable, bool ephemeral)
        {
            for (;;)
            {
                try { AppSettings.ConfigureStorage(directory, portable, ephemeral); return true; }
                catch (Exception ex)
                {
                    MessageBoxResult choice = MessageBox.Show(
                        "无法写入当前数据目录。\n" + ex.Message +
                        "\n\n选择“是”改用一个可写目录（仅本次，不移动旧数据）。\n" +
                        "选择“否”以临时会话打开，不保存设置、批注或自动草稿。\n选择“取消”退出。",
                        "墨读 · 选择数据目录", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
                    if (choice == MessageBoxResult.Cancel) return false;
                    if (choice == MessageBoxResult.No) { AppSettings.ConfigureStorage(null, false, true); return true; }
                }
                using (var dialog = new System.Windows.Forms.FolderBrowserDialog {
                    Description = "选择本次会话存放历史、设置、批注和草稿的可写文件夹" })
                {
                    if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return false;
                    directory = dialog.SelectedPath;
                }
            }
        }

        private static bool handlingError;
        private static DateTime previousError;
        private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            if (handlingError) return;
            handlingError = true;
            try
            {
                WriteCrashLog(e.Exception);
                foreach (MainWindow w in ReaderApp.MainWindows) w.EmergencySaveDraft();
                bool repeat = DateTime.UtcNow - previousError < TimeSpan.FromSeconds(8);
                previousError = DateTime.UtcNow;
                if (repeat || e.Exception is OutOfMemoryException) return;
                ThemedDialog.Inform(null, "出现了意外错误", AppSettings.PrivateSession ?
                    "临时会话没有自动草稿，请立即另存未保存的内容。" :
                    "已尝试保留草稿。请尽快另存未保存的内容。技术摘要保存在本机。\n" + CrashLogPath, DialogIcon.Warning);
                e.Handled = true;
            }
            finally { handlingError = false; }
        }

        public static string CrashLogPath { get { return Path.Combine(AppSettings.DataDirectory, "diagnostics.log"); } }

        internal static string DiagnosticSummary(Exception error)
        {
            StringBuilder summary = new StringBuilder();
            for (int level = 0; error != null && level < 4; level++, error = error.InnerException)
            {
                summary.AppendLine(error.GetType().FullName);
                var frames = new System.Diagnostics.StackTrace(error, false).GetFrames();
                if (frames == null) continue;
                for (int i = 0; i < Math.Min(frames.Length, 30); i++)
                {
                    MethodBase method = frames[i].GetMethod();
                    if (method != null && method.DeclaringType != null)
                        summary.Append("  ").Append(method.DeclaringType.FullName).Append('.').AppendLine(method.Name);
                }
            }
            return summary.ToString();
        }

        private static void WriteCrashLog(Exception ex)
        {
            try
            {
                if (AppSettings.PrivateSession || ex == null) return;
                Directory.CreateDirectory(AppSettings.DataDirectory);
                if (File.Exists(CrashLogPath) && new FileInfo(CrashLogPath).Length > 1024 * 1024)
                {
                    File.Copy(CrashLogPath, CrashLogPath + ".old", true);
                    File.WriteAllText(CrashLogPath, "", Encoding.UTF8);
                }
                File.AppendAllText(CrashLogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  v" + ReaderApp.Version + "\r\n" + DiagnosticSummary(ex) + "\r\n", Encoding.UTF8);
            }
            catch { }
        }
    }

    /// <summary>Process-wide state shared by all windows: settings, theme and the image cache.</summary>
    public static class ReaderApp
    {
        public static AppSettings Settings { get; private set; }
        public static Palette Palette { get; private set; }
        public static ImageCache Images { get; private set; }
        internal const string ProductVersion = "3.2.0";
        public static string Version { get { return ProductVersion; } }

        public static void Initialize(Application app)
        {
            Settings = AppSettings.Load();
            Images = new ImageCache();
            app.Resources.MergedDictionaries.Add(StyleResources.Load());
            ApplyTheme();
            // Windows is shutting down: keep unsaved work as drafts instead of blocking the logoff.
            app.SessionEnding += delegate
            {
                foreach (MainWindow window in MainWindows) window.PrepareForSessionEnd();
            };
            SystemEvents.UserPreferenceChanged += delegate(object sender, UserPreferenceChangedEventArgs e)
            {
                if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color && e.Category != UserPreferenceCategory.Accessibility) return;
                Application current = Application.Current;
                if (current == null) return;
                current.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { RefreshSystemTheme(); }));
            };
        }

        /// <summary>Only for the self-test: styles and palette without a running Application.</summary>
        internal static void InitializeForTests(AppSettings settings)
        {
            Settings = settings;
            Images = new ImageCache();
            Palette = Palette.Create(false);
        }

        public static void RefreshSystemTheme()
        {
            Palette next = ThemeManager.Resolve(Settings.Theme);
            if (Palette != null && next.IsDark == Palette.IsDark && next.IsHighContrast == Palette.IsHighContrast) return;
            ApplyTheme();
        }

        public static void SetTheme(ThemeMode mode)
        {
            Settings.Theme = mode;
            Settings.Save();
            ApplyTheme();
        }

        public static void ApplyTheme()
        {
            Palette = ThemeManager.Resolve(Settings.Theme);
            Application app = Application.Current;
            if (app == null) return;
            ThemeManager.ApplyTo(app.Resources, Palette);
            foreach (Window window in app.Windows)
            {
                MainWindow main = window as MainWindow;
                if (main != null) main.OnThemeChanged();
            }
        }

        public static IEnumerable<MainWindow> MainWindows
        {
            get
            {
                List<MainWindow> list = new List<MainWindow>();
                if (Application.Current == null) return list;
                foreach (Window window in Application.Current.Windows)
                {
                    MainWindow main = window as MainWindow;
                    if (main != null) list.Add(main);
                }
                return list;
            }
        }

        public static void OpenInNewWindow(string path, DraftInfo draft)
        {
            OpenInNewWindow(path, draft, null);
        }

        internal static void OpenInNewWindow(string path, DraftInfo draft, string fragment)
        {
            MainWindow window;
            try { window = new MainWindow(path, draft, false, fragment); }
            catch (Exception ex)
            {
                ThemedDialog.Inform(null, "无法打开新窗口", ex.Message, DialogIcon.Warning);
                return;
            }
            window.Show();
            window.Activate();
        }

        /// <summary>Applies the app-wide view preferences (sidebar, zoom, reading width) to every other window.</summary>
        public static void ApplySharedSettings(MainWindow origin)
        {
            foreach (MainWindow window in MainWindows) if (window != origin) window.ApplySharedSettings();
        }

        public static void NotifyRecentChanged()
        {
            foreach (MainWindow window in MainWindows) window.RefreshRecentLists();
        }
    }
}
