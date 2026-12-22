// SidebarControl.Filter.cs
// Purpose: walks the rows on screen: hides the ones the search box rules out, and refreshes the open ones whose folder changed.
// Reason: the sections build their rows and know nothing of a filter, and the behavior is the same in all of them.
// Defines: SidebarControl (partial): RowsChanged, ApplyFilter, FilterWithin, RefreshOpenRows.
// Doc: docs/notes/QuickPane/UI/SidebarControl.Filter.cs.md
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using QuickPane.Services;

namespace QuickPane.UI
{
    public partial class SidebarControl
    {
        private readonly PaneFilter _filter = new PaneFilter();
        private bool _filterQueued;

        /// <summary>The text in this pane's search box.</summary>
        internal PaneFilter Filter { get { return _filter; } }

        /// <summary>Called by a section after it changed its rows. New rows go through the filter too.</summary>
        internal void RowsChanged()
        {
            if (_filter.Active) QueueFilter();
        }

        // Typing only changes which rows are shown, and the rows are filtered again without a rebuild.
        private void QueueFilter()
        {
            if (_filterQueued || _detached) return;
            _filterQueued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _filterQueued = false;
                if (!_detached) ApplyFilter();
            }), DispatcherPriority.Normal);
        }

        /// <summary>Hide the rows that do not match what was typed in the search box. A section whose rows all
        /// disappear is hidden with them, so the pane does not fill with empty headers while typing.</summary>
        private void ApplyFilter()
        {
            foreach (var section in SectionsPanel.Children.OfType<FrameworkElement>())
            {
                if (section is SearchSection) continue;
                SetSearching(section, _filter.Active);
                int shown = FilterWithin(section);
                // With no filter every section stands; with one, only those with a surviving row.
                section.Visibility = !_filter.Active || shown > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        // A closed section or group builds its rows for the search.
        private static void SetSearching(FrameworkElement section, bool searching)
        {
            var g = section as GroupSection; if (g != null) { g.SetSearching(searching); return; }
            var r = section as RecentsSection; if (r != null) { r.SetSearching(searching); return; }
            var c = section as ComputerSection; if (c != null) { c.SetSearching(searching); return; }
            var ra = section as RecentAppsSection; if (ra != null) { ra.SetSearching(searching); return; }
            var ad = section as AppDefaultsSection; if (ad != null) { ad.SetSearching(searching); return; }
            var sr = section as ShellRootSection; if (sr != null) { sr.SetSearching(searching); return; }
            var sh = section as SshSection; if (sh != null) sh.SetSearching(searching);
        }

        /// <summary>
        /// Apply the filter to every folder row beneath an element, returning how many stayed.
        ///
        /// The pane has two kinds of row and the filter has to know both: a flat row, and a tree row
        /// that can hold more rows under it. A tree row survives when its own label matches or when
        /// anything already expanded beneath it does, so filtering never hides the way to a match.
        /// </summary>
        private int FilterWithin(DependencyObject root)
        {
            int shown = 0;
            foreach (var child in ChildrenOf(root))
            {
                var item = child as FolderItem;
                if (item != null)
                {
                    bool keepItem = _filter.Matches(item.LabelText);
                    item.Visibility = keepItem ? Visibility.Visible : Visibility.Collapsed;
                    if (keepItem) shown++;
                    continue;
                }

                var node = child as FolderTreeNode;
                if (node != null)
                {
                    int beneath = FilterWithin(node.ChildrenHost);
                    bool keepNode = beneath > 0 || _filter.Matches(node.LabelText);
                    node.Visibility = keepNode ? Visibility.Visible : Visibility.Collapsed;
                    if (keepNode) shown++;
                    continue;
                }

                var fe = child as FrameworkElement;
                var tag = fe == null ? null : fe.Tag as string;
                if (tag == UiHelpers.SeparatorTag)
                {
                    fe.Visibility = _filter.Active ? Visibility.Collapsed : Visibility.Visible;
                    continue;
                }

                int inside = FilterWithin(child);
                if (tag == UiHelpers.FilterBlockTag)
                    fe.Visibility = !_filter.Active || inside > 0 ? Visibility.Visible : Visibility.Collapsed;
                shown += inside;
            }
            return shown;
        }

        // The logical tree is there as soon as a section is built. The visual tree of a new pane is empty
        // until its first layout.
        private static IEnumerable<DependencyObject> ChildrenOf(DependencyObject parent)
        {
            return LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>().ToList();
        }

        // ---- folders that changed on disk ----

        private void OnFolderChanged(string folder)
        {
            RefreshOpenRows(SectionsPanel, folder);
        }

        private static void RefreshOpenRows(DependencyObject root, string folder)
        {
            foreach (var child in ChildrenOf(root))
            {
                var node = child as FolderTreeNode;
                if (node == null) { RefreshOpenRows(child, folder); continue; }
                if (node.ShowsFolder(folder)) node.RefreshChildren();
                RefreshOpenRows(node.ChildrenHost, folder);
            }
        }
    }
}
