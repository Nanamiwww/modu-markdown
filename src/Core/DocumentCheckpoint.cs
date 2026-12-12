using System;

namespace CodexMarkdownReader.Core
{
    /// <summary>Commits the comparison baseline only after a successful load or write.</summary>
    internal sealed class DocumentCheckpoint
    {
        private string saved = "";
        private string checkedText;
        private bool textChanged;
        internal TextFormat Format = TextFormat.Default();
        internal string Hash;
        internal bool Missing;

        internal void Record(string text, TextFormat storage, byte[] bytes)
        {
            saved = text ?? "";
            checkedText = null;
            Format = storage.Clone();
            Hash = bytes == null ? null : TextFileCodec.Hash(bytes);
            Missing = false;
        }

        internal bool Edited(string text, TextFormat storage)
        {
            if (!Object.ReferenceEquals(checkedText, text))
            {
                textChanged = !String.Equals(text, saved, StringComparison.Ordinal);
                checkedText = text;
            }
            return textChanged || !storage.SameStorage(Format);
        }
    }
}
