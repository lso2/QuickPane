// FolderTreeNode.Children.cs
// Purpose: the rows beneath a folder row: opening them, listing them on a background thread, and keeping an open list current.
// Reason: subfolders change while a row is open, and the list has to follow without losing the rows already there.
// Defines: FolderTreeNode (partial): Toggle, RestoreOpen, RefreshChildren, ReloadChildren.
// Doc: docs/notes/QuickPane/UI/FolderTreeNode.Children.cs.md
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using QuickPane.Services;

namespace QuickPane.UI
{
    internal sealed partial class FolderTreeNode
    {
        // Rows added per dispatcher turn. A folder with thousands of subfolders fills in while the pane
        // keeps answering clicks.
        private const int RowsPerTurn = 60;

        private bool _provided;     // the supplied children have been asked for
        private int _listing;       // number of the newest listing, and an older answer is dropped

        /// <summary>The subtree beneath this row, for the pane's filter.</summary>
        internal StackPanel ChildrenHost { get { return _children; } }

        /// <summary>True when the row is open and shows the folders inside this path.</summary>
        internal bool ShowsFolder(string folder)
        {
            return _expanded && _childProvider == null &&
                   string.Equals(_path.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        private void Toggle()
        {
            _expanded = !_expanded;
            UiState.SetExpanded("tree:" + _path, _expanded);
            if (_expanded)
            {
                LoadChildren();
                _chevGlyph.Opacity = 1; // keep the caret visible while open
            }
            UiHelpers.ToggleExpand(_children, _chevron, _expanded);
        }

        // Open a subtree that was open before, in a pane or a row that has just been built. Network and the
        // Linux distros stay closed until they are clicked: listing them starts a network search or the distro.
        private void RestoreOpen()
        {
            if (!_hasChildren || !UiState.GetExpanded("tree:" + _path, false)) return;
            if (_childProvider == null && (ShellFolders.NeedsShell(_path) || PathStatus.InWsl(_path))) return;
            _expanded = true;
            LoadChildren();
            _chevGlyph.Opacity = 1;
            _children.Visibility = Visibility.Visible;
            _children.MaxHeight = double.PositiveInfinity;
            _chevron.Angle = 90;
        }

        /// <summary>List the folder again after something inside it changed.</summary>
        internal void RefreshChildren()
        {
            if (_expanded && _childProvider == null) LoadChildren();
        }

        /// <summary>Ask the supplier for the children again, keeping the node open. Used when the drive list
        /// changes under an open This PC node.</summary>
        public void ReloadChildren()
        {
            if (_childProvider == null || !_provided) return;
            UiHelpers.SetChildren(_children, new List<UIElement>(_childProvider(_level + 1)));
        }

        // Runs on every opening, not only the first one. The rows from the last listing stay on screen until
        // the new listing arrives.
        private void LoadChildren()
        {
            if (_childProvider != null)
            {
                if (_provided) return;
                _provided = true;
                ReloadChildren();
                return;
            }
            var path = _path;
            int listing = ++_listing;
            // Network, \\wsl$ and other server roots are not paths a directory listing accepts.
            if (ShellFolders.NeedsShell(path))
                WorkQueue.PostNetworkCheck(() => ShowWhenListed(ShellFolders.List(path), listing));
            else
                PathStatus.PostCheck(path, () => ShowWhenListed(SubFolders.List(path), listing));
        }

        private void ShowWhenListed(List<ShellFolders.Entry> found, int listing)
        {
            if (found != null) WorkQueue.PostUI(() => ShowListing(found, listing, 0));
        }

        // Brings the rows in line with a listing. A folder that is still there keeps its row, with
        // everything open beneath it.
        private void ShowListing(List<ShellFolders.Entry> found, int listing, int from)
        {
            if (listing != _listing) return;
            var rows = _children.Children;
            if (from == 0) RemoveMissing(found);

            int stop = Math.Min(found.Count, from + RowsPerTurn);
            for (int i = from; i < stop; i++)
            {
                var row = i < rows.Count ? (FolderTreeNode)rows[i] : null;
                if (row != null && row.LabelText == found[i].Name && SamePath(row._path, found[i].Path)) continue;
                rows.Insert(i, new FolderTreeNode(found[i].Name, found[i].Path, true, _navigate, _level + 1));
            }

            if (stop < found.Count)
            {
                Dispatcher.BeginInvoke(new Action(() => ShowListing(found, listing, stop)), DispatcherPriority.Loaded);
                return;
            }
            if (rows.Count > found.Count) rows.RemoveRange(found.Count, rows.Count - found.Count);
            var pane = SidebarControl.Owning(this);
            if (pane != null) pane.RowsChanged();
        }

        private void RemoveMissing(List<ShellFolders.Entry> found)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in found) paths.Add(f.Path);
            for (int i = _children.Children.Count - 1; i >= 0; i--)
                if (!paths.Contains(((FolderTreeNode)_children.Children[i])._path)) _children.Children.RemoveAt(i);
        }

        private static bool SamePath(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
