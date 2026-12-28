using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace CodexMarkdownReader.Core
{
    // One preference set per running profile, shared by tabs and windows. No editor
    // contents, completion history or local citation keys are written to this file.
    internal sealed class SourceAssistSettings
    {
        internal bool Syntax = true, Suggest = true, Pairs = true, Indent = true;
        private static readonly ConditionalWeakTable<AppSettings, SourceAssistSettings> profiles =
            new ConditionalWeakTable<AppSettings, SourceAssistSettings>();

        internal static SourceAssistSettings For(AppSettings app)
        {
            return profiles.GetValue(app, delegate { return Load(); });
        }

        private static string FilePath { get { return Path.Combine(AppSettings.DataDirectory, "source-assist.ini"); } }

        private static SourceAssistSettings Load()
        {
            var value = new SourceAssistSettings();
            if (AppSettings.PrivateSession) return value;
            try
            {
                var file = new FileInfo(FilePath);
                if (!file.Exists || file.Length > 2048 || (file.Attributes & FileAttributes.ReparsePoint) != 0) return value;
                foreach (string line in File.ReadAllLines(file.FullName, Encoding.UTF8))
                {
                    switch (line.Trim())
                    {
                        case "syntax=0": value.Syntax = false; break;
                        case "suggest=0": value.Suggest = false; break;
                        case "pairs=0": value.Pairs = false; break;
                        case "indent=0": value.Indent = false; break;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return value;
        }

        internal bool Save()
        {
            if (AppSettings.PrivateSession) return true;
            try
            {
                string text = "syntax=" + (Syntax ? "1" : "0") + "\r\nsuggest=" + (Suggest ? "1" : "0") +
                    "\r\npairs=" + (Pairs ? "1" : "0") + "\r\nindent=" + (Indent ? "1" : "0") + "\r\n";
                TextFileCodec.WriteAtomic(FilePath, Encoding.UTF8.GetBytes(text), false);
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
