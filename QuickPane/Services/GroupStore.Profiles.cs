// GroupStore.Profiles.cs
// Purpose: group folders of any profile, for the profile columns in Settings: list, create, move, copy, reorder, recycle.
// Reason: these work on a groups folder by its path, separate from the active profile's loaded groups.
// Defines: GroupStore (partial): ListGroups, CreateGroupIn, DeleteGroupFolder, MoveGroupTo, CopyGroupTo, IsRoot, OrderGroups, Recycle.
// Doc: docs/notes/QuickPane/Services/GroupStore.Profiles.cs.md
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using QuickPane.Models;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Services
{
    public partial class GroupStore
    {
        /// <summary>List (folderPath, displayName) of the groups in a groups folder, in order, and hand it to
        /// <paramref name="done"/> on the UI thread. It runs after the edits asked for before it. The list is null for a
        /// folder that cannot be read.</summary>
        public void ListGroups(string root, Action<List<Tuple<string, string>>> done)
        {
            PostWhenFound(root, found =>
            {
                List<Tuple<string, string>> list = null;
                try
                {
                    if (found) list = Directory.Exists(root)
                        ? Folders(root).Select(e => Tuple.Create(e.Path, e.Name)).ToList()
                        : new List<Tuple<string, string>>();
                }
                catch (Exception ex) { Log.Error("ListGroups failed", ex); }
                WorkQueue.PostUI(() => done(list));
            });
        }

        /// <summary>Add a group, with its first tab, to a groups folder.</summary>
        public void CreateGroupIn(string root, string name)
        {
            Edit("create group", () =>
            {
                Directory.CreateDirectory(root);
                NewGroup(root, name);
            });
        }

        /// <summary>Send a group folder and its contents to the Recycle Bin.</summary>
        public void DeleteGroupFolder(string folder)
        {
            Edit("delete group", () => Recycle(folder));
        }

        /// <summary>Move a group folder into another profile's groups folder (drag between columns).</summary>
        public void MoveGroupTo(string folder, string destRoot)
        {
            Edit("move group to a profile", () => MoveInto(folder, destRoot));
        }

        /// <summary>The same for a group in the pane.</summary>
        public void MoveGroupTo(PinnedGroup group, string destRoot)
        {
            Edit("move group to a profile", () => MoveInto(Now(group), destRoot));
        }

        /// <summary>Copy a group folder into another profile's groups folder (Ctrl-drag between columns).</summary>
        public void CopyGroupTo(string folder, string destRoot)
        {
            Edit("copy group to a profile", () => CopyInto(folder, destRoot));
        }

        /// <summary>The same for a group in the pane.</summary>
        public void CopyGroupTo(PinnedGroup group, string destRoot)
        {
            Edit("copy group to a profile", () => CopyInto(Now(group), destRoot));
        }

        /// <summary>True for the groups folder that is on screen.</summary>
        public bool IsRoot(string folder)
        {
            try { return SamePath(Path.GetFullPath(folder).TrimEnd('\\'), Root); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { return false; }
        }

        private void MoveInto(string folder, string destRoot)
        {
            var into = Path.GetFullPath(Directory.CreateDirectory(destRoot).FullName).TrimEnd('\\');
            if (SamePath(Path.GetDirectoryName(folder), into)) return;
            if (SamePath(Path.GetPathRoot(folder), Path.GetPathRoot(into)))
            {
                var all = Folders(into);
                all.Add(FolderEntry(folder));
                Arrange(into, all, false);
                return;
            }
            // Another drive: Windows renames a folder only within one.
            CopyInto(folder, into);
            Recycle(folder);
        }

        private static void CopyInto(string folder, string destRoot)
        {
            var into = Directory.CreateDirectory(destRoot).FullName;
            CopyDir(folder, NewFolder(into, FolderEntry(folder).Name));
        }

        /// <summary>Put the groups of a groups folder in this order (drag within a column).</summary>
        public void OrderGroups(string root, List<string> folders)
        {
            Edit("reorder groups", () =>
            {
                var all = Folders(root).OrderBy(e =>
                {
                    int at = folders.FindIndex(f => SamePath(f, e.Path));
                    return at < 0 ? int.MaxValue : at;
                }).ToList();
                Arrange(root, all, false);
            });
        }

        private static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        /// <summary>
        /// Send a group or tab folder, with every pin in it, to the Recycle Bin. A person can restore it
        /// from there.
        /// </summary>
        internal static void Recycle(string folder)
        {
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;

                // SHFileOperation reads pFrom as a double-null-terminated list.
                var from = folder + "\0\0";
                IntPtr buffer = Marshal.StringToHGlobalUni(from);
                try
                {
                    var op = new NM.SHFILEOPSTRUCT
                    {
                        wFunc = NM.FO_DELETE,
                        pFrom = buffer,
                        fFlags = (ushort)(NM.FOF_ALLOWUNDO | NM.FOF_NOCONFIRMATION | NM.FOF_NOERRORUI | NM.FOF_SILENT)
                    };
                    int rc = NM.SHFileOperation(ref op);
                    if (rc != 0)
                    {
                        Log.Info("the shell refused to recycle \"" + folder + "\" (code " + rc + "); deleting it instead.");
                        Directory.Delete(folder, true);
                    }
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            catch (Exception ex) { Log.Error("recycle folder '" + folder + "'", ex); }
        }
    }
}
