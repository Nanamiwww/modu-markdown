using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace CodexMarkdownReader.Core
{
    // Fractions work across zoom levels, window sizes and the source/preview panes.
    internal sealed class ReadingPosition
    {
        internal string Heading = "";
        internal double SectionFraction;
        internal double DocumentFraction;
        internal LineReference Paragraph;
        internal double ParagraphTop;
        internal bool FromSource;

        private static string PositionFile(string path)
        {
            string full = Path.GetFullPath(path).ToUpperInvariant();
            string key = TextFileCodec.Hash(Encoding.UTF8.GetBytes(full)).TrimEnd('=').Replace('/', '_').Replace('+', '-');
            return Path.Combine(AppSettings.DataDirectory, "positions", key + ".pos");
        }

        internal static ReadingPosition Load(string path)
        {
            try
            {
                if (AppSettings.PrivateSession) return null;
                string[] fields = File.ReadAllLines(PositionFile(path), Encoding.UTF8);
                ReadingPosition value = new ReadingPosition();
                if ((fields.Length != 3 && fields.Length != 4) || !TryFraction(fields[1], out value.SectionFraction) ||
                    !TryFraction(fields[2], out value.DocumentFraction)) return null;
                value.Heading = fields[0].StartsWith("id:", StringComparison.Ordinal) ? AppSettings.Decode(fields[0].Substring(3)) : fields[0];
                if (fields.Length == 4)
                {
                    string[] extra = fields[3].Split('|');
                    double top;
                    if (extra.Length == 3 && (extra[0] == "source" || extra[0] == "preview") &&
                        double.TryParse(extra[1], NumberStyles.Float, CultureInfo.InvariantCulture, out top) && Math.Abs(top) <= 100000)
                    {
                        value.FromSource = extra[0] == "source";
                        value.ParagraphTop = top;
                        value.Paragraph = LineReference.Read(extra[2]);
                    }
                }
                return value;
            }
            catch (ArgumentException) { return null; }
            catch (FormatException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static bool TryFraction(string text, out double fraction)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out fraction) && fraction >= 0 && fraction <= 1;
        }

        internal void Save(string path)
        {
            if (AppSettings.PrivateSession) return;
            string temporary = null;
            try
            {
                string file = PositionFile(path);
                DirectoryInfo folder = Directory.CreateDirectory(Path.GetDirectoryName(file));
                if (!File.Exists(file))
                {
                    var marks = folder.GetFiles("*.pos");
                    if (marks.Length >= 500)
                    {
                        Array.Sort(marks, (a,b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                        for (int i = 499; i < marks.Length; i++)
                            if (marks[i].Name.Length == 47) try { marks[i].Delete(); } catch (IOException) { }
                    }
                }
                temporary = Path.Combine(Path.GetDirectoryName(file), Guid.NewGuid().ToString("N") + ".tmp");
                var lines = new System.Collections.Generic.List<string> { "id:" + AppSettings.Encode(Heading),
                    SectionFraction.ToString("R", CultureInfo.InvariantCulture), DocumentFraction.ToString("R", CultureInfo.InvariantCulture) };
                if (Paragraph != null)
                    lines.Add((FromSource ? "source|" : "preview|") + ParagraphTop.ToString("R", CultureInfo.InvariantCulture) + "|" + Paragraph.Serialize());
                File.WriteAllLines(temporary, lines, new UTF8Encoding(false));
                if (!File.Exists(file))
                {
                    try { File.Move(temporary, file); return; }
                    catch (IOException) { if (!File.Exists(file)) throw; }
                }
                TextFileCodec.ReplaceFromSameDirectory(temporary, file);
            }
            catch (ArgumentException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally
            {
                try { if (temporary != null) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
