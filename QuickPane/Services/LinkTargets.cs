// LinkTargets.cs
// Purpose: remembers what each shortcut of a pin or a recent item points at.
// Reason: reading a shortcut takes about 1.5 ms, and a scan of 100 unchanged ones read every one again.
// Defines: LinkTargets.
// Doc: docs/notes/QuickPane/Services/LinkTargets.cs.md
using System;
using System.Collections.Generic;
using System.IO;

namespace QuickPane.Services
{
    /// <summary>Entries are keyed by shortcut path. A shortcut whose write time or length changed is read
    /// again. One instance is for 1 thread at a time: GroupStore uses its own with the disk lock held, and
    /// RecentFoldersService uses its own on the recents thread.</summary>
    internal sealed class LinkTargets
    {
        private sealed class Entry
        {
            public DateTime Written;
            public long Length;
            public string Target;
            public bool? IsFile;
        }

        private readonly Dictionary<string, Entry> _map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The target of a shortcut, or an empty string when it cannot be read, and the file-or-folder
        /// kind the shortcut stores for it.</summary>
        public string Of(FileInfo link, out bool? isFile)
        {
            Entry e;
            if (!_map.TryGetValue(link.FullName, out e) || e.Written != link.LastWriteTimeUtc || e.Length != link.Length)
            {
                e = new Entry { Written = link.LastWriteTimeUtc, Length = link.Length };
                e.Target = ShellLink.ResolveTarget(link.FullName, out e.IsFile) ?? "";
                _map[link.FullName] = e;
            }
            isFile = e.IsFile;
            return e.Target;
        }

        /// <summary>Forget every shortcut that is not one of these.</summary>
        public void KeepOnly(IEnumerable<FileInfo> links)
        {
            var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var link in links) kept.Add(link.FullName);
            foreach (var path in new List<string>(_map.Keys))
                if (!kept.Contains(path)) _map.Remove(path);
        }

        /// <summary>A shortcut, or a folder with shortcuts in it, was renamed.</summary>
        public void Renamed(string from, string to)
        {
            var moved = new List<string>();
            foreach (var path in _map.Keys)
                if (GroupStore.IsAtOrUnder(path, from)) moved.Add(path);
            foreach (var path in moved)
            {
                var e = _map[path];
                _map.Remove(path);
                _map[to + path.Substring(from.Length)] = e;
            }
        }
    }
}
