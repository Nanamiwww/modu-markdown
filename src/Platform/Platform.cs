using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace CodexMarkdownReader.Platform
{
internal enum DefaultAssociationState { Default, NotDefault, Unknown }

internal static class DefaultAppIntegration
{
    private const string ProgId = "Codex.MarkdownReader.Markdown.1";
    private const string RegisteredAppName = "墨读 Markdown";
    private const string CapabilitiesPath = "Software\\Codex\\MarkdownReader\\Capabilities";
    private const int AssocStrExecutable = 2;
    private const int AssocFNotruncate = 0x20;
    private const int AssocFVerify = 0x40;
    private const int AssocENoAssociation = unchecked((int)0x80070483);
    private const int ApplicationNotFound = unchecked((int)0x800401F5);
    private const int FileNotFound = unchecked((int)0x80070002);
    private const int PathNotFound = unchecked((int)0x80070003);
    private const uint ShcneAssocChanged = 0x08000000;
    private static readonly string[] MarkdownExtensions = { ".md", ".markdown" };

    [DllImport("Shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int AssocQueryStringW(int flags, int str, string association, string extra, StringBuilder output, ref uint outputLength);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);

    public static DefaultAssociationState GetMarkdownDefaultState()
    {
        try
        {
            uint length = 0;
            int result = AssocQueryStringW(AssocFNotruncate | AssocFVerify, AssocStrExecutable, ".md", null, null, ref length);
            if (length == 0 || length > 32768) return ClassifyAssociation(result, null, null);
            var buffer = new StringBuilder((int)length);
            result = AssocQueryStringW(AssocFNotruncate | AssocFVerify, AssocStrExecutable, ".md", null, buffer, ref length);
            return ClassifyAssociation(result, buffer.ToString().Trim(), CurrentExecutablePath());
        }
        catch { return DefaultAssociationState.Unknown; }
    }

    internal static DefaultAssociationState ClassifyAssociation(int result, string executable, string current)
    {
        // Windows can remember a previous portable executable after it has moved.
        // The length probe and the actual query can both report a missing handler.
        if (result == AssocENoAssociation || result == ApplicationNotFound || result == FileNotFound || result == PathNotFound)
            return DefaultAssociationState.NotDefault;
        if (result != 0 || String.IsNullOrWhiteSpace(executable) || String.IsNullOrWhiteSpace(current))
            return DefaultAssociationState.Unknown;
        return SamePath(executable, current) ? DefaultAssociationState.Default : DefaultAssociationState.NotDefault;
    }

    internal static bool IsTemporaryInstallation()
        {
            try
            {
                string path = CurrentExecutablePath();
                return path.StartsWith(Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)
                    || new DriveInfo(Path.GetPathRoot(path)).DriveType != DriveType.Fixed;
            }
            catch { return true; }
        }

        // Only undo registrations still pointing at this copy. Windows owns the user's default-app choice.
        internal static bool Unregister(out string message)
        {
            string prog = @"Software\Classes\" + ProgId;
            try
            {
                string quoted = "\"" + CurrentExecutablePath() + "\"";
                using (var command = Registry.CurrentUser.OpenSubKey(prog + @"\shell\open\command"))
                {
                    if (command == null || !String.Equals(command.GetValue("") as string, quoted + " \"%1\"", StringComparison.OrdinalIgnoreCase))
                    { message = "未找到指向当前程序的注册信息。"; return false; }
                }
                foreach (string extension in MarkdownExtensions)
                    using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + extension + @"\OpenWithProgids", true))
                        if (key != null) key.DeleteValue(ProgId, false);
                using (var cap = Registry.CurrentUser.OpenSubKey(CapabilitiesPath, true))
                    if (cap != null && String.Equals(cap.GetValue("ApplicationIcon") as string, quoted + ",0", StringComparison.OrdinalIgnoreCase))
                    {
                        using (var registered = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true))
                            if (registered != null && (registered.GetValue(RegisteredAppName) as string) == CapabilitiesPath) registered.DeleteValue(RegisteredAppName, false);
                        using (var assoc = cap.OpenSubKey("FileAssociations", true))
                            if (assoc != null) foreach (string ext in MarkdownExtensions)
                                if ((assoc.GetValue(ext) as string) == ProgId) assoc.DeleteValue(ext, false);
                        foreach (string name in new string[] { "ApplicationIcon", "ApplicationName", "ApplicationDescription" }) cap.DeleteValue(name, false);
                    }
                foreach (string key in new string[] { prog + @"\shell\open\command", prog + @"\shell\open", prog + @"\shell", prog + @"\DefaultIcon", prog, CapabilitiesPath + @"\FileAssociations", CapabilitiesPath })
                {
                    using (var entry = Registry.CurrentUser.OpenSubKey(key, true))
                    {
                        if (entry == null) continue;
                        string data = entry.GetValue("") as string;
                        if (String.Equals(data, quoted + " \"%1\"", StringComparison.OrdinalIgnoreCase) || String.Equals(data, quoted + ",0", StringComparison.OrdinalIgnoreCase) || data == "open" || data == "Markdown 文档") entry.DeleteValue("", false);
                        if (entry.ValueCount != 0 || entry.SubKeyCount != 0) continue;
                    }
                    Registry.CurrentUser.DeleteSubKey(key, false);
                }
                SHChangeNotify(ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
                message = "当前程序已取消注册。可在 Windows 设置中选择新的默认应用。";
                return true;
            }
            catch (Exception ex) { message = ex.Message; return false; }
        }

        public static bool RegisterAndOpenSettings(out string error)
    {
        error = "";
        string executable = CurrentExecutablePath();
        if (String.IsNullOrWhiteSpace(executable) || !File.Exists(executable))
        {
            error = "无法确定当前程序位置。请把程序放到稳定文件夹后重试。";
            return false;
        }

        try
        {
            string quotedExecutable = "\"" + executable + "\"";
            using (RegistryKey progId = Registry.CurrentUser.CreateSubKey("Software\\Classes\\" + ProgId))
            {
                if (progId == null) throw new InvalidOperationException();
                progId.SetValue("", "Markdown 文档", RegistryValueKind.String);
                // FriendlyTypeName must be an indirect resource string. This portable
                // single-file build has no native string resource, so the ProgID's
                // default value is the correct display-name source.
                progId.DeleteValue("FriendlyTypeName", false);
            }
            using (RegistryKey icon = Registry.CurrentUser.CreateSubKey("Software\\Classes\\" + ProgId + "\\DefaultIcon"))
            {
                if (icon == null) throw new InvalidOperationException();
                icon.SetValue("", quotedExecutable + ",0", RegistryValueKind.String);
            }
            using (RegistryKey shell = Registry.CurrentUser.CreateSubKey("Software\\Classes\\" + ProgId + "\\shell"))
            {
                if (shell == null) throw new InvalidOperationException();
                shell.SetValue("", "open", RegistryValueKind.String);
            }
            using (RegistryKey command = Registry.CurrentUser.CreateSubKey("Software\\Classes\\" + ProgId + "\\shell\\open\\command"))
            {
                if (command == null) throw new InvalidOperationException();
                command.SetValue("", quotedExecutable + " \"%1\"", RegistryValueKind.String);
            }
            foreach (string extension in MarkdownExtensions)
            {
                using (RegistryKey openWith = Registry.CurrentUser.CreateSubKey("Software\\Classes\\" + extension + "\\OpenWithProgids"))
                {
                    if (openWith == null) throw new InvalidOperationException();
                    openWith.SetValue(ProgId, "", RegistryValueKind.String);
                }
            }
            using (RegistryKey capabilities = Registry.CurrentUser.CreateSubKey(CapabilitiesPath))
            {
                if (capabilities == null) throw new InvalidOperationException();
                capabilities.SetValue("ApplicationName", RegisteredAppName, RegistryValueKind.String);
                capabilities.SetValue("ApplicationDescription", "本地、离线的 Markdown 阅读与编辑应用", RegistryValueKind.String);
                capabilities.SetValue("ApplicationIcon", quotedExecutable + ",0", RegistryValueKind.String);
            }
            using (RegistryKey associations = Registry.CurrentUser.CreateSubKey(CapabilitiesPath + "\\FileAssociations"))
            {
                if (associations == null) throw new InvalidOperationException();
                foreach (string extension in MarkdownExtensions) associations.SetValue(extension, ProgId, RegistryValueKind.String);
            }
            using (RegistryKey registered = Registry.CurrentUser.CreateSubKey("Software\\RegisteredApplications"))
            {
                if (registered == null) throw new InvalidOperationException();
                registered.SetValue(RegisteredAppName, CapabilitiesPath, RegistryValueKind.String);
            }
            SHChangeNotify(ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception)
        {
            error = "无法注册当前用户的默认应用候选项。请检查系统策略或文件权限后重试。";
            return false;
        }

        if (TryLaunchDefaultAppsSettings()) return true;
        error = "无法打开 Windows 设置。请手动打开“设置 > 应用 > 默认应用”，搜索“墨读 Markdown”或“.md”。";
        return false;
    }

    private static string CurrentExecutablePath()
    {
        try { return Path.GetFullPath(Assembly.GetEntryAssembly().Location); }
        catch { return ""; }
    }

    private static bool SamePath(string left, string right)
    {
        try
        {
            string a = Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string b = Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static bool TryLaunchDefaultAppsSettings()
    {
        string[] targets =
        {
            "ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(RegisteredAppName),
            "ms-settings:defaultapps"
        };
        foreach (string target in targets)
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
                return true;
            }
            catch { }
        }
        return false;
    }
}

internal static class NativeWindowVisuals
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int valueSize);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);

    public static void Apply(IntPtr window, bool dark, bool maximized)
    {
        if (window == IntPtr.Zero) return;
        try
        {
            int renderingEnabled = 2;
            DwmSetWindowAttribute(window, 2, ref renderingEnabled, sizeof(int));
            int darkMode = dark ? 1 : 0;
            if (DwmSetWindowAttribute(window, 20, ref darkMode, sizeof(int)) != 0)
                    DwmSetWindowAttribute(window, 19, ref darkMode, sizeof(int));
            int cornerPreference = maximized ? 1 : 3;
            DwmSetWindowAttribute(window, 33, ref cornerPreference, sizeof(int));
            int borderColor = SystemParameters.HighContrast ? -1 : maximized ? unchecked((int)0xFFFFFFFE) : (dark ? 0x004B4139 : 0x00C7BEB8);
            DwmSetWindowAttribute(window, 34, ref borderColor, sizeof(int));
            Margins margins = new Margins();
            int frame = maximized ? 0 : 1;
            margins.Left = frame; margins.Right = frame; margins.Top = frame; margins.Bottom = frame;
            DwmExtendFrameIntoClientArea(window, ref margins);
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }
}

public static class DragDropSupport
{
    public static bool TryGetReadableMarkdownFile(IDataObject data, out string path)
    {
        return TryGetSupportedMarkdownFile(data, true, out path);
    }

    public static bool TryGetSupportedMarkdownFile(IDataObject data, bool requireExistingFile, out string path)
    {
        path = null;
        if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return false;
        string[] files;
        try { files = data.GetData(DataFormats.FileDrop, true) as string[]; }
        catch { return false; }
        if (files == null || files.Length == 0) return false;
        foreach (string candidate in files)
        {
            if (String.IsNullOrWhiteSpace(candidate) || (requireExistingFile && !File.Exists(candidate))) continue;
            if (!Rendering.LinkPolicy.IsMarkdownPath(candidate)) continue;
            try { path = Path.GetFullPath(candidate); return true; }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            catch (IOException) { }
        }
        return false;
    }
}
}
