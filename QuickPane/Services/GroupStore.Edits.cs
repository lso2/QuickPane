// GroupStore.Edits.cs
// Purpose: edits to groups, tabs and pins: create, rename, move, reorder, delete.
// Reason: every edit works on the folders as they are when its turn comes, and is followed by 1 scan.
// Defines: GroupStore (partial): group, tab and pin edits.
// Doc: docs/notes/QuickPane/Services/GroupStore.Edits.cs.md
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using QuickPane.Models;

namespace QuickPane.Services
{
    /// <summary>
    /// The public edits return at once and run on the groups thread. The panes redraw through GroupsChanged
    /// a few milliseconds later.
    /// </summary>
    public partial class GroupStore
    {
        /// <summary>The folder of the tab that was last added, moved or renamed. The strip it is in shows it
        /// whole.</summary>
        public string EditedTab { get { return _editedTab; } }

        private volatile string _editedTab;

        // Long names make paths that Windows refuses. A pin's path has 3 names in it and the groups folder in front.
        private const int MaxName = 60;

        private void Edit(string what, Action change)
        {
            WorkQueue.PostGroups(() =>
            {
                bool onOwnDisk = PathStatus.IsLocalDisk(Root);
                lock (_disk)
                {
                    try { change(); }
                    catch (Exception ex) { Log.Error(what + " failed", ex); }
                    if (onOwnDisk) Scan();
                }
                if (onOwnDisk) Report();
                else PostScan(Rescan);
            });
        }

        /// <summary>What a group is called on screen: its tab's name, or all of them.</summary>
        public static string DisplayName(PinnedGroup g)
        {
            return g == null ? "" : string.Join(" / ", g.Tabs.Select(t => t.Name));
        }

        // ---- groups ----------------------------------------------------------

        /// <summary>Add a group at the end, with a first tab of the same name and any pins given.</summary>
        public void CreateGroup(string name, params string[] targets)
        {
            var root = Root; // another profile can be active when the targets have been read
            PrepareThenEdit("create group", targets, pins => WritePins(NewGroup(root, name), pins, null));
        }

        /// <summary>Add a group below another one.</summary>
        public void CreateGroupAfter(PinnedGroup reference, string name)
        {
            Edit("create group", () =>
            {
                var after = Now(reference);
                var root = Path.GetDirectoryName(after);
                var created = Path.GetDirectoryName(NewGroup(root, name));
                PlaceAfter(root, created, after);
            });
        }

        // Returns the folder of the new group's first tab.
        private static string NewGroup(string root, string name)
        {
            name = Clean(name);
            if (name.Length == 0) name = "Group";
            return NewFolder(NewFolder(root, name), name);
        }

        public void DeleteGroup(PinnedGroup group)
        {
            Edit("delete group", () => Recycle(Now(group)));
        }

        /// <summary>Rename a group with 1 tab. The tab carries the name on screen, and the folder follows it.</summary>
        public void RenameGroup(PinnedGroup group, string newName)
        {
            Edit("rename group", () =>
            {
                if (group.Tabs.Count == 1 && !group.Tabs[0].IsGroupFolder) SetName(Now(group.Tabs[0]), newName, false);
                SetName(Now(group), newName, false);
            });
        }

        public void MoveGroup(PinnedGroup group, int delta)
        {
            Edit("move group", () => Shift(Now(group), delta, false));
        }

        /// <summary>Put a group above or below another one.</summary>
        public void PlaceGroup(PinnedGroup group, PinnedGroup target, bool after)
        {
            Edit("move group", () =>
            {
                var path = Now(group);
                var root = Path.GetDirectoryName(path);
                if (after) { PlaceAfter(root, path, Now(target)); return; }
                var all = Folders(root);
                Place(all, FolderEntry(path), Now(target));
                Arrange(root, all, false);
            });
        }

        private void PlaceAfter(string root, string path, string reference)
        {
            var all = Folders(root);
            int next = IndexOf(all, reference) + 1;
            Place(all, FolderEntry(path), next > 0 && next < all.Count ? all[next].Path : null);
            Arrange(root, all, false);
        }

        /// <summary>Move every tab of a group into another one (drag a group onto a group).</summary>
        public void MergeGroups(PinnedGroup source, PinnedGroup dest)
        {
            Edit("merge groups", () =>
            {
                var from = Now(source);
                var into = Now(dest);
                if (SamePath(from, into)) return;
                var all = Folders(into);
                if (source.Tabs[0].IsGroupFolder) all.Add(FolderEntry(from));
                else all.AddRange(Folders(from));
                Arrange(into, all, false);
                _editedTab = Now(source.Tabs[0]);
                if (Directory.Exists(from)) Recycle(from);
            });
        }

        // ---- tabs ------------------------------------------------------------

        public void AddTab(PinnedGroup group, string name)
        {
            Edit("add tab", () =>
            {
                if (group.Tabs[0].IsGroupFolder) TabFolder(group.Tabs[0]); // the empty tab on screen stays
                name = Clean(name);
                _editedTab = NewFolder(Now(group), name.Length == 0 ? "Tab" : name);
            });
        }

        public void RenameTab(PinnedTab tab, string newName)
        {
            Edit("rename tab", () =>
            {
                SetName(Now(tab), newName, false);
                _editedTab = Now(tab);
            });
        }

        /// <summary>Delete a tab with its pins. The last tab takes its group along.</summary>
        public void DeleteTab(PinnedGroup group, PinnedTab tab)
        {
            Edit("delete tab", () => Recycle(Folders(Now(group)).Count <= 1 ? Now(group) : Now(tab)));
        }

        public void MoveTab(PinnedTab tab, int delta)
        {
            Edit("move tab", () =>
            {
                Shift(Now(tab), delta, false);
                _editedTab = Now(tab);
            });
        }

        /// <summary>Put a tab in front of another one, or at the end of a group when that is null. The tab can
        /// come from another group.</summary>
        public void PlaceTab(PinnedTab tab, PinnedGroup dest, PinnedTab before)
        {
            Edit("move tab", () =>
            {
                if (dest.Tabs[0].IsGroupFolder) TabFolder(dest.Tabs[0]);
                var path = Now(tab);
                var from = Path.GetDirectoryName(path);
                var into = Now(dest);
                var all = Folders(into);
                Place(all, FolderEntry(path), before == null ? null : Now(before));
                Arrange(into, all, false);
                _editedTab = Now(tab);
                if (Folders(from).Count == 0) Recycle(from); // that was the group's last tab
            });
        }

        /// <summary>Make a tab a group of its own at the end of the list (drag a tab to empty space).</summary>
        public void MoveTabToNewGroup(PinnedTab tab)
        {
            Edit("move tab to a new group", () =>
            {
                var path = Now(tab);
                var root = Path.GetDirectoryName(Path.GetDirectoryName(path));
                var name = FolderEntry(path).Name;
                Rename(path, Numbered(NewFolder(root, name), 1, name, false));
            });
        }

        // ---- pins ------------------------------------------------------------
        // Pins may target folders or files; both are stored as ordinary .lnk shortcuts.

        public void AddPin(PinnedGroup group, string target) { AddPins(group.Active, new[] { target }, null); }
        public void AddPin(PinnedTab tab, string target) { AddPins(tab, new[] { target }, null); }

        /// <summary>Pin targets to a tab, in front of a pin or at the end when that is null.</summary>
        public void AddPins(PinnedTab tab, string[] targets, PinnedFolder before)
        {
            PrepareThenEdit("add pins", targets,
                pins => WritePins(TabFolder(tab), pins, before == null ? null : Now(before)));
        }

        /// <summary>Point a pin at another path. Its name and its place in the group stay.</summary>
        public void SetPinTarget(PinnedFolder pin, string target)
        {
            PrepareThenEdit("edit pin path", new[] { target }, pins =>
            {
                if (pins.Count > 0) File.WriteAllBytes(Now(pin), pins[0].Contents);
            });
        }

        public void RemovePin(PinnedFolder pin)
        {
            Edit("remove pin", () => File.Delete(Now(pin)));
        }

        public void RenamePin(PinnedFolder pin, string newName)
        {
            Edit("rename pin", () => SetName(Now(pin), newName, true));
        }

        public void MovePin(PinnedFolder pin, int delta)
        {
            Edit("move pin", () => Shift(Now(pin), delta, true));
        }

        public void MovePinToGroup(PinnedFolder pin, PinnedGroup dest) { PlacePin(pin, dest.Active, null); }

        /// <summary>Put a pin in front of another one, or at the end of a tab when that is null. The pin can
        /// come from another tab.</summary>
        public void PlacePin(PinnedFolder pin, PinnedTab dest, PinnedFolder before)
        {
            Edit("move pin", () =>
            {
                var folder = TabFolder(dest);
                var all = Pins(folder);
                Place(all, PinEntry(Now(pin)), before == null ? null : Now(before));
                Arrange(folder, all, true);
            });
        }

        // Windows looks a target up while its shortcut is made, and waits when it is on a share that does not
        // answer. That part runs with the checks for its drive, ahead of the edit.
        private void PrepareThenEdit(string what, string[] targets, Action<List<Entry>> change)
        {
            var wanted = targets.Where(t => !string.IsNullOrWhiteSpace(t)).ToArray();
            if (wanted.Length == 0) { Edit(what, () => change(new List<Entry>())); return; }
            PathStatus.PostCheck(wanted[0], () =>
            {
                var pins = PreparePins(wanted);
                Edit(what, () => change(pins));
            });
        }

        private static List<Entry> PreparePins(IEnumerable<string> targets)
        {
            return targets.Select(t => new Entry { Name = LeafOf(t), Contents = ShellLink.Contents(t, LeafOf(t)) }).ToList();
        }

        private void WritePins(string tabFolder, List<Entry> pins, string before)
        {
            if (pins.Count == 0) return;
            var all = Pins(tabFolder);
            foreach (var pin in pins) Place(all, pin, before);
            Arrange(tabFolder, all, true);
        }

        // ---- for the pin window, which closes right after its 1 edit -----------

        public void AddPinNow(PinnedGroup group, string target)
        {
            lock (_disk) WritePins(TabFolder(group.Active), PreparePins(new[] { target }), null);
        }

        public void CreateGroupNow(string name, string target)
        {
            lock (_disk) WritePins(NewGroup(Root, name), PreparePins(new[] { target }), null);
        }

        // ---- helpers ---------------------------------------------------------

        private void Shift(string path, int delta, bool pin)
        {
            var parent = Path.GetDirectoryName(path);
            var all = pin ? Pins(parent) : Folders(parent);
            int from = IndexOf(all, path), to = from + delta;
            if (from < 0 || to < 0 || to >= all.Count) return;
            var entry = all[from];
            all.RemoveAt(from);
            all.Insert(to, entry);
            Arrange(parent, all, pin);
        }

        /// <summary>The folder of a tab. The tab of an empty group gets its folder here.</summary>
        private string TabFolder(PinnedTab tab)
        {
            if (!tab.IsGroupFolder) return Now(tab);
            var folder = Numbered(Now(tab), 1, tab.Name, false);
            Directory.CreateDirectory(folder);
            return folder;
        }

        /// <summary>Make a folder at the end of the ones in its parent.</summary>
        private static string NewFolder(string parent, string name)
        {
            int highest = 0;
            foreach (var e in Folders(parent))
                if (e.Number != int.MaxValue) highest = Math.Max(highest, e.Number);
            var folder = Numbered(parent, highest + 1, name, false);
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static string LeafOf(string target)
        {
            var trimmed = target.TrimEnd('\\', '/');
            var leaf = Clean(Path.GetFileName(trimmed));
            return leaf.Length > 0 ? leaf : Clean(trimmed.Length > 0 ? trimmed : "Folder");
        }

        // A name that Windows accepts for a file or folder. It drops dots and spaces at the end by itself, and
        // the folder would then be somewhere else than this app looks for it.
        private static string Clean(string name)
        {
            var kept = new string((name ?? "").Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim();
            if (kept.Length > MaxName) kept = kept.Substring(0, MaxName);
            return kept.TrimEnd('.', ' ');
        }
    }
}
