using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace CodexMarkdownReader.Core
{
    public enum LineEnding { CrLf, Lf, Cr }

    /// <summary>How a file is stored on disk. Preserved on save so opening and saving never silently converts a file.</summary>
    public sealed class TextFormat
    {
        public int CodePage = 65001;
        public bool Bom;
        public LineEnding LineEnding = LineEnding.CrLf;
        public bool MixedLineEndings;
        public bool DecodedWithFallback;
        /// <summary>Some bytes were not valid in this encoding and were shown as U+FFFD; saving would replace them for good.</summary>
        public bool LossyDecode;
        /// <summary>
        /// Code page for reading this file again (external refresh, reload, draft recovery); 0 = detect it again.
        /// Set when the user picks an encoding, so that choice is not lost the next time the file is read.
        /// </summary>
        public int ReadCodePage;

        public TextFormat Clone()
        {
            TextFormat copy = new TextFormat();
            copy.CodePage = CodePage; copy.Bom = Bom; copy.LineEnding = LineEnding;
            copy.MixedLineEndings = MixedLineEndings; copy.DecodedWithFallback = DecodedWithFallback;
            copy.LossyDecode = LossyDecode;
            copy.ReadCodePage = ReadCodePage;
            return copy;
        }

        /// <summary>UTF-8 and BOM-marked UTF-16/32 are recognised again when the file is read; other encodings are not.</summary>
        public bool IsSelfIdentifying
        {
            get { return CodePage == 65001 || (Bom && (CodePage == 1200 || CodePage == 1201 || CodePage == 12000 || CodePage == 12001)); }
        }

        public bool SameStorage(TextFormat other)
        {
            return other != null && other.CodePage == CodePage && other.Bom == Bom && other.LineEnding == LineEnding;
        }

        public string EncodingLabel
        {
            get
            {
                switch (CodePage)
                {
                    case 65001: return Bom ? "UTF-8 BOM" : "UTF-8";
                    case 1200: return "UTF-16 LE";
                    case 1201: return "UTF-16 BE";
                    case 12000: return "UTF-32 LE";
                    case 12001: return "UTF-32 BE";
                    case 936: return "GBK";
                    case 54936: return "GB18030";
                    case 950: return "Big5";
                    case 932: return "Shift-JIS";
                    case 1252: return "Windows-1252";
                }
                try { return Encoding.GetEncoding(CodePage).WebName.ToUpperInvariant(); }
                catch { return "CP" + CodePage.ToString(); }
            }
        }

        public string LineEndingLabel
        {
            get { return LineEnding == LineEnding.Lf ? "LF" : LineEnding == LineEnding.Cr ? "CR" : "CRLF"; }
        }

        public static TextFormat Default()
        {
            TextFormat format = new TextFormat();
            format.CodePage = 65001;
            format.Bom = false;
            format.LineEnding = LineEnding.CrLf;
            return format;
        }
    }

    public sealed class DecodedText
    {
        public string Text;          // normalized to CRLF for the editor
        public TextFormat Format;
    }

    public sealed class UnencodableTextException : Exception
    {
        public UnencodableTextException(string encoding) : base("部分字符无法用 " + encoding + " 编码保存。") { }
    }

    public static class TextFileCodec
    {
        public static DecodedText Decode(byte[] bytes, int forcedCodePage)
        {
            DecodedText result = new DecodedText();
            TextFormat format = new TextFormat();
            string text;
            bool lossy = false;
            if (forcedCodePage == 0)
            {
                int unicode = DetectUnicode(bytes);
                if (unicode != 0)
                {
                    format.CodePage = unicode;
                    format.Bom = unicode >= 12000;
                    text = DecodeChecked(StrictEncoding(unicode), Encoding.GetEncoding(unicode), bytes, format.Bom ? 4 : 0, ref lossy);
                }
                else if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                {
                    format.CodePage = 65001; format.Bom = true;
                    text = DecodeChecked(new UTF8Encoding(false, true), new UTF8Encoding(false, false), bytes, 3, ref lossy);
                }
                else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                {
                    format.CodePage = 1200; format.Bom = true;
                    text = DecodeChecked(new UnicodeEncoding(false, false, true), Encoding.Unicode, bytes, 2, ref lossy);
                }
                else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                {
                    format.CodePage = 1201; format.Bom = true;
                    text = DecodeChecked(new UnicodeEncoding(true, false, true), Encoding.BigEndianUnicode, bytes, 2, ref lossy);
                }
                else
                {
                    try
                    {
                        text = new UTF8Encoding(false, true).GetString(bytes);
                        format.CodePage = 65001;
                    }
                    catch (DecoderFallbackException)
                    {
                        // Not valid UTF-8: most Chinese Windows files are GBK (the ANSI code page).
                        int ansi = Encoding.Default.CodePage;
                        if (ansi == 65001) ansi = 54936;
                        format.CodePage = ansi;
                        format.DecodedWithFallback = true;
                        text = DecodeChecked(StrictEncoding(ansi), Encoding.GetEncoding(ansi), bytes, 0, ref lossy);
                    }
                }
            }
            else
            {
                Encoding encoding = Encoding.GetEncoding(forcedCodePage);
                format.CodePage = forcedCodePage;
                format.ReadCodePage = forcedCodePage;
                int skip = 0;
                byte[] preamble = encoding.GetPreamble();
                if (preamble.Length > 0 && bytes.Length >= preamble.Length)
                {
                    bool match = true;
                    for (int i = 0; i < preamble.Length; i++) if (bytes[i] != preamble[i]) { match = false; break; }
                    if (match) { skip = preamble.Length; format.Bom = true; }
                }
                text = DecodeChecked(StrictEncoding(forcedCodePage), encoding, bytes, skip, ref lossy);
            }
            // NUL is not expected in a text document. Keep the overwrite guard for ambiguous input.
            format.LossyDecode = lossy || text.IndexOf('\0') >= 0;

            int crlf = 0, lf = 0, cr = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n') { crlf++; i++; }
                    else cr++;
                }
                else if (text[i] == '\n') lf++;
            }
            if (crlf == 0 && lf == 0 && cr == 0) format.LineEnding = LineEnding.CrLf;
            else if (lf >= crlf && lf >= cr) format.LineEnding = LineEnding.Lf;
            else if (cr > crlf) format.LineEnding = LineEnding.Cr;
            else format.LineEnding = LineEnding.CrLf;
            int kinds = (crlf > 0 ? 1 : 0) + (lf > 0 ? 1 : 0) + (cr > 0 ? 1 : 0);
            format.MixedLineEndings = kinds > 1;

            result.Text = NormalizeToCrLf(text);
            result.Format = format;
            return result;
        }

        /// <summary>
        /// Decodes strictly first. Bytes that are not valid in the encoding are still shown (as U+FFFD),
        /// but the loss is reported so that saving can ask before the original bytes are overwritten.
        /// </summary>
        private static string DecodeChecked(Encoding strict, Encoding lenient, byte[] bytes, int offset, ref bool lossy)
        {
            try { return strict.GetString(bytes, offset, bytes.Length - offset); }
            catch (DecoderFallbackException)
            {
                lossy = true;
                return lenient.GetString(bytes, offset, bytes.Length - offset);
            }
        }

        private static int DetectUnicode(byte[] data)
        {
            if (data.Length < 4) return 0;
            if (data[0] == 255 && data[1] == 254 && data[2] == 0 && data[3] == 0) return 12000;
            if (data[0] == 0 && data[1] == 0 && data[2] == 254 && data[3] == 255) return 12001;
            if (data.Length % 2 != 0 || (data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) ||
                (data[0] == 0xFE && data[1] == 0xFF) || (data[0] == 0xFF && data[1] == 0xFE)) return 0;
            int pairs = Math.Min(2048, data.Length / 2), le = 0, be = 0;
            for (int i = 0; i < pairs * 2; i += 2)
            {
                if (data[i] == 0 && data[i+1] == 0) return 0;
                if (data[i] == 0 && data[i+1] < 128) be++;
                if (data[i+1] == 0 && data[i] < 128) le++;
            }
            return be == 0 && le * 4 >= 3 * pairs ? 1200 : le == 0 && be * 4 >= 3 * pairs ? 1201 : 0;
        }

        private static Encoding StrictEncoding(int codePage)
        {
            if (codePage == 65001) return new UTF8Encoding(false, true);
            if (codePage == 1200) return new UnicodeEncoding(false, false, true);
            if (codePage == 1201) return new UnicodeEncoding(true, false, true);
            return Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }

        public static string NormalizeToCrLf(string text)
        {
            if (String.IsNullOrEmpty(text)) return text ?? "";
            return NormalizeLines(text, LineEnding.CrLf);
        }

        private static string NormalizeLines(string text, LineEnding mode)
        {
            string ending = mode == LineEnding.CrLf ? "\r\n" : mode == LineEnding.Cr ? "\r" : "\n";
            StringBuilder builder = null;
            int from = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '\r' && text[i] != '\n') continue;
                int n = text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
                if (n != ending.Length || text[i] != ending[0])
                {
                    if (builder == null) builder = new StringBuilder(text.Length);
                    builder.Append(text, from, i - from).Append(ending);
                    from = i + n;
                }
                i += n - 1;
            }
            return builder == null ? text : builder.Append(text, from, text.Length - from).ToString();
        }

        public static byte[] Encode(string text, TextFormat format)
        {
            string normalized = NormalizeLines(text ?? "", format.LineEnding);

            Encoding encoding;
            if (format.CodePage == 65001) encoding = new UTF8Encoding(false, true);
            else if (format.CodePage == 1200) encoding = new UnicodeEncoding(false, false, true);
            else if (format.CodePage == 1201) encoding = new UnicodeEncoding(true, false, true);
            else encoding = Encoding.GetEncoding(format.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

            byte[] body;
            try { body = encoding.GetBytes(normalized); }
            catch (EncoderFallbackException) { throw new UnencodableTextException(format.EncodingLabel); }

            byte[] preamble = new byte[0];
            if (format.Bom)
            {
                if (format.CodePage == 65001) preamble = new byte[] { 0xEF, 0xBB, 0xBF };
                else if (format.CodePage == 1200) preamble = new byte[] { 0xFF, 0xFE };
                else if (format.CodePage == 1201) preamble = new byte[] { 0xFE, 0xFF };
                else if (format.CodePage == 12000 || format.CodePage == 12001) preamble = Encoding.GetEncoding(format.CodePage).GetPreamble();
            }
            if (preamble.Length == 0) return body;
            byte[] combined = new byte[preamble.Length + body.Length];
            Buffer.BlockCopy(preamble, 0, combined, 0, preamble.Length);
            Buffer.BlockCopy(body, 0, combined, preamble.Length, body.Length);
            return combined;
        }

        public static string Hash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(bytes ?? new byte[0]));
        }

        internal const int MaxDocumentBytes = 32 * 1024 * 1024;
        internal static int CheckedDocumentLength(long size)
        {
            if (size < 0 || size > MaxDocumentBytes)
                throw new IOException("此文件超过 32 MiB 的文档读取上限，请先将它拆分为较小的笔记。");
            return (int)size;
        }

        public static byte[] ReadAllBytesShared(string path)
        {
            return ReadDocument(path, FileShare.ReadWrite | FileShare.Delete);
        }

        // An automatic refresh or a proposed overwrite must not treat a writer's
        // half-written buffer as an approved revision. Manual Open remains permissive.
        internal static byte[] ReadStableDocument(string path)
        {
            return ReadDocument(path, FileShare.Read);
        }

        private static byte[] ReadDocument(string path, FileShare sharing)
        {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, sharing))
            {
                byte[] buffer = new byte[CheckedDocumentLength(stream.Length)];
                int offset = 0;
                while (offset < buffer.Length)
                {
                    int read = stream.Read(buffer, offset, buffer.Length - offset);
                    if (read <= 0) break;
                    offset += read;
                }
                if (offset != buffer.Length || stream.Length != offset)
                    throw new IOException("文件正在被其他程序更改，请稍后重新打开。");
                return buffer;
            }
        }

        /// <summary>Writes through a temporary file in the same folder, then swaps it in.</summary>
        public static void WriteAtomic(string path, byte[] bytes)
        {
            WriteAtomic(path, bytes, true);
        }

        internal static void WriteAtomic(string path, byte[] bytes, bool retainOnReplaceFailure, ExportProgress progress = null,
            Action beforeReplace = null)
        {
            string full = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(full);
            if (String.IsNullOrEmpty(directory)) directory = Environment.CurrentDirectory;
            Directory.CreateDirectory(directory);
            string temporary = TemporaryBeside(full);
            bool keepTemporary = false, created = false;
            try
            {
                using (FileStream stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    for (int i=0; i<bytes.Length; )
                    {
                        int chunk = Math.Min(131072, bytes.Length-i);
                        if (progress!=null) progress.Report(.8+.19*i/bytes.Length,"正在写入文件");
                        stream.Write(bytes, i, chunk);
                        i += chunk;
                    }
                    stream.Flush(true);
                }
                if (progress!=null) { progress.Publish(temporary,full); return; }
                // Check the approved destination again after slow backup and staging I/O.
                // A rejected write leaves the editor dirty and discards only our staging file.
                bool replace = File.Exists(full);
                if (beforeReplace != null) beforeReplace();
                try
                {
                    if (replace) ReplaceFromSameDirectory(temporary, full, beforeReplace);
                    else File.Move(temporary, full);
                }
                catch (Exception ex)
                {
                    if (!retainOnReplaceFailure || !File.Exists(temporary)) throw;
                    keepTemporary = true;
                    throw new IOException("无法安全写入目标文件。可以重试或另存为。本次编辑的完整副本已保留在：" +
                        Environment.NewLine + temporary + Environment.NewLine + ex.Message, ex);
                }
            }
            finally { try { if (created && !keepTemporary && File.Exists(temporary)) File.Delete(temporary); } catch { } }
        }

        internal static string TemporaryBeside(string path)
        {
            string full = Path.GetFullPath(path);
            bool shortName = full.Length >= 222 || Path.GetFileName(full).Length > 217;
            string prefix = shortName ? ".m-" : "." + Path.GetFileName(full) + ".";
            return Path.Combine(Path.GetDirectoryName(full), prefix + Guid.NewGuid().ToString("N").Substring(0, shortName ? 12 : 32) + ".tmp");
        }

        internal static void ReplaceFromSameDirectory(string temporary, string target, Action revalidate = null)
        {
            // ReplaceFile can move the original away before reporting failure. Giving it a backup
            // name keeps that version recoverable even in the middle of the replacement.
            string backup = Path.Combine(Path.GetDirectoryName(temporary), ".modu-" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".bak");
            try
            {
                for (int retry = 0; ; retry++)
                {
                    // A reader may block replacement, then release its handle just as
                    // another writer changes the file. Approval expires across a wait.
                    if (retry > 0 && revalidate != null) revalidate();
                    try { File.Replace(temporary, target, backup, true); break; }
                    catch (PlatformNotSupportedException) { }
                    catch (IOException ex)
                    {
                        int code = ex.HResult & 65535;
                        if (retry < 3 && (code == 32 || code == 33) && !File.Exists(backup) && File.Exists(temporary))
                        {
                            System.Threading.Thread.Sleep(25 * (retry + 1));
                            continue;
                        }
                        // ERROR_INVALID_FUNCTION, ERROR_NOT_SUPPORTED, ERROR_CALL_NOT_IMPLEMENTED.
                        if (code != 1 && code != 50 && code != 120) throw;
                    }
                    if (revalidate != null) revalidate();
                    RenameOverExisting(temporary, target);
                    break;
                }
            }
            catch (Exception ex)
            {
                if (!File.Exists(backup)) throw;
                if (!File.Exists(target))
                {
                    try { File.Move(backup, target); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                if (File.Exists(backup))
                    throw new IOException("替换前的原文件已保留在：" + Environment.NewLine + backup + Environment.NewLine + ex.Message, ex);
                throw;
            }
            try { if (File.Exists(backup)) File.Delete(backup); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool MoveFileExW(string source, string destination, uint flags);

        internal static void RenameOverExisting(string temporary, string target)
        {
            const uint replaceExisting = 1, writeThrough = 8;
            // Both paths are in the same directory. Never enable MOVEFILE_COPY_ALLOWED.
            if (!MoveFileExW(temporary, target, replaceExisting | writeThrough))
            {
                Win32Exception error = new Win32Exception(Marshal.GetLastWin32Error());
                throw new IOException(error.Message, error);
            }
        }
    }
}
