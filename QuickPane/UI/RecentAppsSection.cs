// RecentAppsSection.cs
// Purpose: the Recent Apps section: a row for each program used lately, and a browser's profiles beneath its row.
// Reason: the section draws the list that RecentAppsService keeps, and it redraws when that list changes.
// Defines: RecentAppsSection.
// Doc: docs/notes/QuickPane/UI/RecentAppsSection.cs.md
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using QuickPane.Services;

namespace QuickPane.UI
{
    /// <summary>
    /// A row opens its app. The folder that app's dialog was last sent to is on the row's right-click menu:
    /// reopening the program and going back to where it was working are two different intentions, and only
    /// one of them is a click away in Windows already.
    /// </summary>
    internal sealed class RecentAppsSection : UserControl
    {
        private readonly StackPanel _root = new StackPanel();
        private readonly SectionFrame _frame;
        private readonly RowCache _rows = new RowCache();
        private Action<string> _navigate;
        private bool _wired, _detached, _refreshQueued, _waitingForPointer;

        public RecentAppsSection()
        {
            Focusable = false;
            Content = _root;
            _frame = new SectionFrame(_root, "recentapps", "Recent Apps", FillRows);
            // Windows theme changes unload a pane's content and load it again.
            Loaded += (s, e) => { if (!_wired) { Wire(); OnChanged(false); } };
            Unloaded += (s, e) => Unwire();

            // The list reorders itself every time another program comes to the front. A redraw that arrives
            // while the pointer is here waits until the pointer leaves, and no row moves out from under a
            // click already in progress.
            MouseLeave += (s, e) => { if (_waitingForPointer) OnChanged(true); };
        }

        private void Wire()
        {
            if (_wired || _detached) return;
            _wired = true;
            if (App.RecentApps != null) App.RecentApps.Changed += OnChanged;
            AppShortcuts.Loaded += OnIconsLoaded;   // icons improve once the Start menu has been read
            AppShortcuts.BeginLoad();
        }

        private void Unwire()
        {
            if (!_wired) return;
            _wired = false;
            if (App.RecentApps != null) App.RecentApps.Changed -= OnChanged;
            AppShortcuts.Loaded -= OnIconsLoaded;
        }

        /// <summary>Release this section for good. Called by the pane, because a pane hosted in an
        /// HwndSource never raises Unloaded. A redraw that is still queued finds the section detached and
        /// does nothing.</summary>
        public void Detach()
        {
            _detached = true;
            Unwire();
        }

        private void OnIconsLoaded() { OnChanged(false); }

        /// <param name="asked">True when a person acted on the list, which redraws it under the pointer
        /// too.</param>
        private void OnChanged(bool asked)
        {
            if (_detached || _navigate == null) return;
            if (!asked && IsMouseOver) { _waitingForPointer = true; return; }
            _waitingForPointer = false;
            if (_refreshQueued) return;
            _refreshQueued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _refreshQueued = false;
                if (!_detached) Refresh();
            }), DispatcherPriority.Loaded);
        }

        public void Build(Action<string> navigate)
        {
            if (_detached) return;
            _navigate = navigate;
            Wire();
            Refresh();
        }

        private void Refresh()
        {
            _frame.Refresh();
            var pane = SidebarControl.Owning(this);
            if (pane != null) pane.RowsChanged();
        }

        internal void SetSearching(bool searching) { _frame.SetSearching(searching); }

        private void FillRows()
        {
            _rows.Begin();
            if (App.RecentApps != null)
            {
                foreach (var item in App.RecentApps.ItemsFor(App.Settings.Current.RecentAppsSource))
                {
                    var entry = item;
                    var profiles = BrowserProfiles.For(entry.ExePath);
                    var shows = entry.Name + "|" + entry.Folder + "|" + AppShortcuts.IsLoaded + "|" +
                        string.Join("|", profiles.Select(p => p.Name + p.Arguments));
                    _rows.Add(entry.ExePath, shows, () => BuildRow(entry, profiles));
                }
            }
            _rows.End(_frame.Items);
        }

        // A browser is several signed-in identities behind one program, and its row opens out into them.
        // Every row is built the same way whether or not it has any, and they line up down one edge.
        private FrameworkElement BuildRow(RecentAppsService.Entry entry, List<BrowserProfiles.Profile> profiles)
        {
            Func<int, List<FrameworkElement>> children = null;
            if (profiles.Count > 1) children = level => ProfileRows(entry, profiles, level);

            var node = new FolderTreeNode(entry.Name, entry.ExePath, true, _navigate, 0,
                isFile: children == null, showIcon: i => IconHelper.ShowAppIcon(i, entry.ExePath),
                childProvider: children, onClick: () => Launch(entry.ExePath, null));
            node.Row.ToolTip = entry.ExePath +
                (string.IsNullOrEmpty(entry.Folder) ? "" : Environment.NewLine + "Last folder: " + entry.Folder);
            UiHelpers.MenuOnOpen(node.Row, m => FillMenu(m, entry));
            return node;
        }

        private List<FrameworkElement> ProfileRows(RecentAppsService.Entry entry,
            List<BrowserProfiles.Profile> profiles, int level)
        {
            var rows = new List<FrameworkElement>();
            foreach (var p in profiles)
            {
                var profile = p;
                var row = new FolderTreeNode(profile.Name, entry.ExePath, true, _navigate, level,
                    isFile: true, showIcon: i => IconHelper.ShowAppIcon(i, entry.ExePath),
                    onClick: () => Launch(entry.ExePath, profile.Arguments));
                row.Row.ToolTip = profile.Name + Environment.NewLine + entry.Name;
                rows.Add(row);
            }
            return rows;
        }

        private void FillMenu(ContextMenu menu, RecentAppsService.Entry entry)
        {
            menu.Items.Add(Item("Open " + entry.Name, () => Launch(entry.ExePath, null)));
            if (!string.IsNullOrEmpty(entry.Folder))
                menu.Items.Add(Item("Open last folder", () => _navigate(entry.Folder)));
            menu.Items.Add(Item("Open file location", () => _navigate(Path.GetDirectoryName(entry.ExePath))));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Forget " + entry.Name, () => App.RecentApps.Forget(entry.ExePath)));
            menu.Items.Add(Item("Forget all", () => App.RecentApps.Clear()));
        }

        // Starting a program can take seconds when its disk is asleep.
        private static void Launch(string exePath, string arguments)
        {
            WorkQueue.RunFileOperation(() =>
            {
                try
                {
                    if (!File.Exists(exePath))
                    {
                        Log.Info("\"" + exePath + "\" is no longer on disk, so the row did not open it.");
                        return;
                    }
                    Log.Info("opening " + exePath + " " + (arguments ?? "") + " from the recent apps list.");
                    Process.Start(new ProcessStartInfo(exePath)
                    {
                        Arguments = arguments ?? "",
                        UseShellExecute = true,
                        WorkingDirectory = Path.GetDirectoryName(exePath) ?? ""
                    });
                }
                catch (Exception ex) { Log.Error("open '" + exePath + "'", ex); }
            });
        }

        private static MenuItem Item(string header, Action action)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (s, e) => { try { action(); } catch (Exception ex) { Log.Error("recent apps menu", ex); } };
            return mi;
        }
    }
}
