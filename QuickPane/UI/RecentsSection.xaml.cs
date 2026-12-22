// RecentsSection.xaml.cs
// Purpose: the Recent section: the tabs All, Folders and Files, and a row for each item used lately.
// Reason: the section draws the lists that RecentFoldersService keeps, and it redraws when one of them changes.
// Defines: RecentsSection.
// Doc: docs/notes/QuickPane/UI/RecentsSection.xaml.cs.md
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using QuickPane.Models;
using QuickPane.Services;

namespace QuickPane.UI
{
    public partial class RecentsSection : UserControl
    {
        // In the order of RecentKind.
        private static readonly string[] TabNames = { "All", "Folders", "Files" };
        private static readonly string[] EmptyTexts = { "No recent items", "No recent folders", "No recent files" };
        private const string TabKey = "tab:recents";

        private readonly SectionFrame _frame;
        private readonly RowCache _rows = new RowCache();
        private readonly StackPanel _list = new StackPanel();
        private readonly TabButton[] _tabs = new TabButton[TabNames.Length];
        private TabStrip _strip;
        private RecentKind _kind;       // the tab on screen
        private Action<string> _navigate;
        private bool _wired, _detached, _refreshQueued;

        public RecentsSection()
        {
            InitializeComponent();
            _frame = new SectionFrame(Root, "recents", "Recent", FillRows);
            BuildTabs();
            _frame.Items.Children.Add(_strip);
            _frame.Items.Children.Add(_list);
            // Windows theme changes unload a pane's content and load it again.
            Loaded += (s, e) => { if (!_wired) { Wire(); QueueRefresh(); } };
            Unloaded += (s, e) => Unwire();
        }

        private void Wire()
        {
            if (_wired || _detached) return;
            _wired = true;
            if (App.Recents != null) App.Recents.RecentsChanged += QueueRefresh;
            PathStatus.Changed += QueueRefresh;
        }

        private void Unwire()
        {
            if (!_wired) return;
            _wired = false;
            if (App.Recents != null) App.Recents.RecentsChanged -= QueueRefresh;
            PathStatus.Changed -= QueueRefresh;
        }

        /// <summary>Release this section for good. Called by the pane, because a pane hosted in an
        /// HwndSource never raises Unloaded. A redraw that is still queued finds the section detached and
        /// does nothing.</summary>
        public void Detach()
        {
            _detached = true;
            Unwire();
        }

        private void QueueRefresh()
        {
            if (_refreshQueued || _detached) return;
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

        // ---- tabs ------------------------------------------------------------

        private void BuildTabs()
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < _tabs.Length; i++)
            {
                var kind = (RecentKind)i;
                _tabs[i] = new TabButton(TabNames[i]);
                UiHelpers.OnClick(_tabs[i], () => ShowTab(kind));
                bar.Children.Add(_tabs[i]);
            }
            // The first tab's name is in line with the section's name.
            _strip = new TabStrip { Key = "strip:recents", Content = bar, Margin = new Thickness(24, 0, 8, 2) };
            _kind = (RecentKind)Math.Max(0, Math.Min(_tabs.Length - 1, UiState.GetTab(TabKey)));
            _tabs[(int)_kind].Mark(true);
            if (!_strip.StartAt(null)) _strip.Reveal(_tabs[(int)_kind]);
        }

        // The tab is remembered for the next pane. Panes that are open stay on theirs.
        private void ShowTab(RecentKind kind)
        {
            if (kind == _kind) return;
            _tabs[(int)_kind].Mark(false);
            _tabs[(int)kind].Mark(true);
            _kind = kind;
            UiState.SetTab(TabKey, (int)kind);
            _strip.Reveal(_tabs[(int)kind]);
            Refresh();
        }

        // ---- rows ------------------------------------------------------------

        // Built as tree rows. A recent folder opens out into its subfolders the way a pinned one does, and
        // every folder row in the pane lines up down the same edge.
        private void FillRows()
        {
            _rows.Begin();
            if (App.Recents != null)
            {
                foreach (var item in App.Recents.Items(_kind))
                {
                    var rec = item;
                    bool exists = PathStatus.IsAlive(rec.TargetPath);
                    _rows.Add(rec.TargetPath, rec.DisplayName + "|" + rec.TargetPath + "|" + exists + rec.IsFile, () =>
                    {
                        var node = new FolderTreeNode(rec.DisplayName, rec.TargetPath, exists, _navigate, 0, rec.IsFile);
                        UiHelpers.MenuOnOpen(node.Row, m => FillRecentMenu(m, rec, node));
                        return node;
                    });
                }
            }
            var rows = _rows.End();
            if (rows.Count == 0) rows.Add(UiHelpers.MakeHint(EmptyText()));
            UiHelpers.SetChildren(_list, rows);
        }

        private string EmptyText()
        {
            var notice = _kind == RecentKind.Files && App.Recents != null ? App.Recents.FilesNotice : null;
            return notice ?? EmptyTexts[(int)_kind];
        }

        private void FillRecentMenu(ContextMenu menu, PinnedFolder rec, FolderTreeNode row)
        {
            if (rec.IsFile)
            {
                menu.Items.Add(Item("Open file", () => FolderActions.OpenFile(rec.TargetPath)));
                menu.Items.Add(Item("Open containing folder", () => _navigate(Path.GetDirectoryName(rec.TargetPath))));
            }
            else
            {
                FolderActions.AddTo(menu, row, rec.TargetPath, () => _navigate(rec.TargetPath));
                FolderTreeNode.AddAppDefaultItem(menu, row, rec.TargetPath);
                menu.Items.Add(new Separator());
            }
            AddPinItem(menu, rec);
            menu.Items.Add(Item("Remove from recents", () => App.Recents.RemoveFromRecents(rec)));
        }

        private static void AddPinItem(ContextMenu menu, PinnedFolder rec)
        {
            var pinTo = new MenuItem { Header = rec.IsFile ? "Pin file to group" : "Pin folder to group" };
            foreach (var g in App.Groups.Groups)
            {
                var dest = g;
                pinTo.Items.Add(Item(GroupStore.DisplayName(dest), () => App.Groups.AddPin(dest, rec.TargetPath)));
            }
            if (pinTo.Items.Count > 0) pinTo.Items.Add(new Separator());
            pinTo.Items.Add(Item("New group...", () =>
            {
                var name = TextPrompt.Ask("New group name", "");
                if (name != null) App.Groups.CreateGroup(name, rec.TargetPath);
            }));
            menu.Items.Add(pinTo);
        }

        private static MenuItem Item(string header, Action action)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (s, e) => { try { action(); } catch (Exception ex) { Log.Error("recent menu action", ex); } };
            return mi;
        }
    }
}
