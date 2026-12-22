// GroupStore.Order.cs
// Purpose: the numbers at the front of group, tab and pin names, which are the order on screen, and the renames that change them.
// Reason: each entry is renamed once, straight to its new name. At every moment all of them are on disk under their own names.
// Defines: GroupStore (partial): Entry, Folders, Pins, Arrange, Rename, Now, active tabs.
// Doc: docs/notes/QuickPane/Services/GroupStore.Order.cs.md
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using QuickPane.Models;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Services
{
    public partial class GroupStore
    {
        /// <summary>A group folder, a tab folder or a pin, as it is on disk right now.</summary>
        private sealed class Entry
        {
            public string Path;      // null for a pin that is still to be written
            public string Name;      // without the number
            public int Number;
            public byte[] Contents;  // the shortcut to write, when Path is null
        }

        private static List<Entry> Folders(string parent)
        {
            return InOrder(new DirectoryInfo(parent).GetDirectories().Select(d => Read(d.FullName, d.Name)));
        }

        private static List<Entry> Pins(string tabFolder)
        {
            return InOrder(new DirectoryInfo(tabFolder).GetFiles("*.lnk")
                .Select(f => Read(f.FullName, Path.GetFileNameWithoutExtension(f.Name))));
        }

        private static List<Entry> InOrder(IEnumerable<Entry> entries)
        {
            return entries.OrderBy(e => e.Number).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static Entry Read(string path, string nameOnDisk)
        {
            var e = new Entry { Path = path };
            Split(nameOnDisk, out e.Number, out e.Name);
            return e;
        }

        private static Entry FolderEntry(string path) { return Read(path, Path.GetFileName(path)); }
        private static Entry PinEntry(string path) { return Read(path, Path.GetFileNameWithoutExtension(path)); }

        private static int IndexOf(List<Entry> entries, string path)
        {
            return entries.FindIndex(e => SamePath(e.Path, path));
        }

        private static bool SamePath(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Put an entry in front of the entry at <paramref name="before"/>, or at the end when that is
        /// null or gone. An entry already in the list moves within it.</summary>
        private static void Place(List<Entry> entries, Entry entry, string before)
        {
            int to = before == null ? entries.Count : IndexOf(entries, before);
            if (to < 0) to = entries.Count;
            int from = entry.Path == null ? -1 : IndexOf(entries, entry.Path);
            if (from >= 0)
            {
                entries.RemoveAt(from);
                if (to > from) to--;
            }
            entries.Insert(to, entry);
        }

        /// <summary>Number the entries of a folder in this order. Entries from another folder are moved in, and
        /// new pins are written. When a rename fails, the ones before it are taken back.</summary>
        private void Arrange(string parent, List<Entry> entries, bool pins)
        {
            int first = FirstNumber(parent, entries, pins);
            var done = new List<KeyValuePair<string, string>>();
            try
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var from = entries[i].Path;
                    var to = Numbered(parent, first + i, entries[i].Name, pins);
                    if (from == null || from == to) continue;
                    Rename(from, to);
                    done.Add(new KeyValuePair<string, string>(from, to));
                }
                for (int i = 0; i < entries.Count; i++)
                    if (entries[i].Path == null)
                        File.WriteAllBytes(Numbered(parent, first + i, entries[i].Name, pins), entries[i].Contents);
            }
            catch
            {
                for (int i = done.Count - 1; i >= 0; i--)
                {
                    try { Rename(done[i].Value, done[i].Key); }
                    catch (IOException ex) { Log.Info(ex.Message); }
                }
                throw;
            }
        }

        // 1, as long as no entry needs a name that another entry still has. That happens only between entries
        // with the same name, and the numbers after the highest one in use are free for all of them.
        private static int FirstNumber(string parent, List<Entry> entries, bool pins)
        {
            var inUse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int highest = 0;
            foreach (var e in entries)
            {
                if (e.Path != null) inUse.Add(e.Path);
                if (e.Number != int.MaxValue) highest = Math.Max(highest, e.Number);
            }
            for (int i = 0; i < entries.Count; i++)
            {
                var to = Numbered(parent, 1 + i, entries[i].Name, pins);
                if (inUse.Contains(to) && !SamePath(to, entries[i].Path)) return highest + 1;
            }
            return 1;
        }

        private static string Numbered(string parent, int number, string name, bool pin)
        {
            return Path.Combine(parent, pin ? number.ToString("000") + "_" + name + ".lnk" : number.ToString("00") + "_" + name);
        }

        /// <summary>Give an entry another name and leave its place in the order as it is.</summary>
        private void SetName(string path, string name, bool pin)
        {
            name = Clean(name);
            if (name.Length == 0) return;
            var parent = Path.GetDirectoryName(path);
            var entries = pin ? Pins(parent) : Folders(parent);
            var entry = entries[IndexOf(entries, path)];
            entry.Name = name;

            var to = Numbered(parent, entry.Number, name, pin);
            bool free = entry.Number != int.MaxValue && !entries.Any(e => e != entry && SamePath(e.Path, to));
            if (free) Rename(path, to);
            else Arrange(parent, entries, pin);
        }

        // ---- renaming --------------------------------------------------------

        // Every rename of this session in order. A pane can hold a group, tab or pin from before one of them.
        private readonly List<KeyValuePair<string, string>> _renames = new List<KeyValuePair<string, string>>();

        /// <summary>The one way a folder or shortcut gets another name or place. What is known about it, and
        /// about everything inside it, follows to the new path.</summary>
        private void Rename(string from, string to)
        {
            if (from == to) return;
            if (!NM.MoveFileExW(from, to, 0))
                throw new IOException("\"" + from + "\" could not be renamed to \"" + to + "\": " +
                    new Win32Exception(Marshal.GetLastWin32Error()).Message);
            _links.Renamed(from, to);
            UiState.Rename("group:" + from, "group:" + to);
            UiState.Rename("strip:" + from, "strip:" + to);
            lock (_gate)
            {
                _renames.Add(new KeyValuePair<string, string>(from, to));
                foreach (var a in _activeTabs)
                {
                    a.Group = Moved(a.Group, from, to);
                    a.Tab = Moved(a.Tab, from, to);
                }
            }
        }

        private static string Moved(string path, string from, string to)
        {
            return IsAtOrUnder(path, from) ? to + path.Substring(from.Length) : path;
        }

        internal static bool IsAtOrUnder(string path, string folder)
        {
            return path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) &&
                   (path.Length == folder.Length || path[folder.Length] == '\\');
        }

        /// <summary>Where something is now that was at this path when a number of renames had been made.</summary>
        private string Now(string path, int renamesSeen)
        {
            lock (_gate)
                for (int i = renamesSeen; i < _renames.Count; i++)
                    path = Moved(path, _renames[i].Key, _renames[i].Value);
            return path;
        }

        private string Now(PinnedGroup g) { return Now(g.FolderPath, g.RenamesSeen); }
        private string Now(PinnedTab t) { return Now(t.FolderPath, t.RenamesSeen); }
        private string Now(PinnedFolder p) { return Now(p.LinkPath, p.RenamesSeen); }

        // ---- active tabs -----------------------------------------------------

        private sealed class ActiveTab
        {
            public string Group;   // group folder
            public string Tab;     // tab folder
            public int Index;      // its place, for the tab that takes over when this one is deleted
        }

        private readonly List<ActiveTab> _activeTabs = new List<ActiveTab>();

        /// <summary>Show a tab. The other panes follow.</summary>
        public void SetActiveTab(PinnedGroup group, int index)
        {
            if (group == null || group.Tabs.Count == 0) return;
            index = Math.Max(0, Math.Min(index, group.Tabs.Count - 1));
            var folder = Now(group);
            var tab = Now(group.Tabs[index]);
            lock (_gate)
            {
                _activeTabs.RemoveAll(a => SamePath(a.Group, folder));
                _activeTabs.Add(new ActiveTab { Group = folder, Tab = tab, Index = index });
                group.ActiveTab = index;
                foreach (var g in _groups)
                    if (SamePath(g.FolderPath, folder)) g.ActiveTab = ActiveIndex(g);
            }
            Report();
        }

        // Called with _gate held.
        private int ActiveIndex(PinnedGroup group)
        {
            var active = _activeTabs.FirstOrDefault(a => SamePath(a.Group, group.FolderPath));
            if (active == null) return 0;
            int at = group.Tabs.FindIndex(t => SamePath(t.FolderPath, active.Tab));
            return at >= 0 ? at : Math.Max(0, Math.Min(active.Index, group.Tabs.Count - 1));
        }
    }
}
