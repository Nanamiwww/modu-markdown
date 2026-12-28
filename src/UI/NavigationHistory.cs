using System;
using System.Collections.Generic;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    internal sealed class NavEntry
    {
        public string Path;
        public double Offset;
        public double SourceOffset;
        public ReadingPosition Position;
        public int UntitledGeneration;
    }

    internal sealed class NavigationHistory
    {
        private readonly List<NavEntry> back = new List<NavEntry>();
        private readonly List<NavEntry> forward = new List<NavEntry>();
        public int BackCount { get { return back.Count; } }
        public int ForwardCount { get { return forward.Count; } }

        private static void Add(List<NavEntry> entries, NavEntry entry)
        {
            if (entry == null || (String.IsNullOrEmpty(entry.Path) && entry.UntitledGeneration == 0)) return;
            entries.Add(entry);
            if (entries.Count > 60) entries.RemoveAt(0);
        }

        public void Clear()
        {
            back.Clear();
            forward.Clear();
        }

        public void NameUntitled(int generation, string path)
        {
            foreach (var entries in new[] { back, forward })
                foreach (var entry in entries)
                    if (entry.UntitledGeneration == generation && entry.Path == null) entry.Path = path;
        }

        public void Visit(NavEntry previous)
        {
            Add(back, previous);
            forward.Clear();
        }

        public NavEntry Peek(bool backwards)
        {
            var entries = backwards ? back : forward;
            return entries.Count == 0 ? null : entries[entries.Count - 1];
        }

        // Commit the move only after a successful load. Pass null to forget a missing file.
        public void Complete(bool backwards, NavEntry current)
        {
            CompleteTo(backwards, current, this);
        }

        public void CompleteTo(bool backwards, NavEntry current, NavigationHistory target)
        {
            var entries = backwards ? back : forward;
            if (entries.Count == 0) return;
            entries.RemoveAt(entries.Count - 1);
            Add(backwards ? target.forward : target.back, current);
        }
    }
}
