// GroupSection.xaml.cs
// Purpose: builds the Groups section of the pane: group headers, tab strips, tab buttons and pin rows.
// Reason: row building is one responsibility, separate from drag and drop and from menus.
// Defines: GroupSection (owner of the partial set), GroupSection.GroupBlock, GroupSection.GroupTab.
// Set: GroupSection.xaml.cs, GroupSection.Drop.cs, GroupSection.Menus.cs.
// Doc: docs/notes/QuickPane/UI/GroupSection.xaml.cs.md
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using QuickPane.Models;
using QuickPane.Services;

namespace QuickPane.UI
{
    /// <summary>The Groups section. Each group holds one or more tabs; a single-tab group looks like a
    /// plain group, several tabs show a scrollable tab row. Pins, tabs, and groups all drag to reorder,
    /// dragging a group onto another merges its tabs in, dragging a tab to empty space makes it a
    /// group, and a pin or file dropped on a tab button is placed in that tab.</summary>
    public partial class GroupSection : UserControl
    {
        /// <summary>One group on screen. It stays from scan to scan, and a scan replaces the group and tab in
        /// it. Handlers read them from here at the moment they run.</summary>
        private sealed class GroupBlock
        {
            // Header and rows are 1 panel. A group with nothing left after filtering goes away as a whole.
            public readonly StackPanel Panel = new StackPanel { Tag = UiHelpers.FilterBlockTag };
            public readonly StackPanel Items = new StackPanel();
            public readonly FrameworkElement LineAbove = UiHelpers.MakeSeparator();
            public readonly RowCache Rows = new RowCache();
            public Dictionary<FolderTreeNode, PinnedFolder> Pins = new Dictionary<FolderTreeNode, PinnedFolder>();
            public PinnedGroup Group;
            public PinnedTab Tab;          // the tab whose pins are on screen
            public List<string> HeaderTabs; // the tab folders the header was built from
            public RotateTransform Chevron;
            public TabStrip Strip;         // null for a group with 1 tab
            public bool StripPlaced;       // it started at a position it was scrolled to before
            public List<GroupTab> Buttons;
            public GroupTab Marked;        // the button drawn as the active tab
            public bool Open, Filled;
        }

        /// <summary>A tab's button in the strip.</summary>
        private sealed class GroupTab : TabButton
        {
            private readonly GroupBlock _block;
            private readonly int _index;

            public GroupTab(GroupBlock block, int index) : base(block.Group.Tabs[index].Name)
            {
                _block = block;
                _index = index;
            }

            public PinnedTab Tab { get { return _block.Group.Tabs[_index]; } }
        }

        private Dictionary<string, GroupBlock> _blocks = new Dictionary<string, GroupBlock>(StringComparer.OrdinalIgnoreCase);
        private Action<string> _navigate;
        private bool _wired, _detached, _rebuildQueued, _searching;

        public GroupSection()
        {
            InitializeComponent();
            // Empty space in the section is a drop target: a tab dropped here becomes its own group,
            // and files/folders dropped here are pinned to the last group.
            Root.Background = Brushes.Transparent;
            Root.AllowDrop = true;
            Root.DragOver += OnRootDragOver;
            Root.Drop += OnRootDrop;
            Root.DragLeave += (s, e) => FolderTreeNode.ClearDropHighlight();
            // Windows theme changes unload a pane's content and load it again.
            Loaded += (s, e) => { if (!_wired) { Wire(); QueueRebuild(); } };
            Unloaded += (s, e) => Unwire();
        }

        private void Wire()
        {
            if (_wired || _detached) return;
            _wired = true;
            if (App.Groups != null) App.Groups.GroupsChanged += QueueRebuild;
            PathStatus.Changed += QueueRebuild;
        }

        private void Unwire()
        {
            if (!_wired) return;
            _wired = false;
            if (App.Groups != null) App.Groups.GroupsChanged -= QueueRebuild;
            PathStatus.Changed -= QueueRebuild;
        }

        /// <summary>Release this section for good. Called by the pane, because a pane hosted in an
        /// HwndSource never raises Unloaded. A redraw that is still queued finds the section detached and
        /// does nothing.</summary>
        public void Detach()
        {
            _detached = true;
            Unwire();
        }

        // Normal priority: the redraw shows what a person just did, and lower priorities wait for as long as
        // the mouse keeps moving.
        private void QueueRebuild()
        {
            if (_rebuildQueued || _detached) return;
            _rebuildQueued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _rebuildQueued = false;
                if (!_detached && _navigate != null) Rebuild();
            }), DispatcherPriority.Normal);
        }

        public void Build(Action<string> navigate)
        {
            if (_detached) return;
            _navigate = navigate;
            Wire();
            Rebuild();
        }

        /// <summary>While the pane is searching, closed groups have their rows too, and a header stays when one
        /// of them matches.</summary>
        internal void SetSearching(bool searching)
        {
            _searching = searching;
            if (!searching) return;
            foreach (var block in _blocks.Values)
                if (!block.Filled) FillRows(block);
        }

        // Brings the section in line with the groups. Whatever still shows the same thing stays on screen.
        private void Rebuild()
        {
            if (App.Groups == null) return;
            var blocks = new Dictionary<string, GroupBlock>(StringComparer.OrdinalIgnoreCase);
            var wanted = new List<UIElement>();
            foreach (var group in App.Groups.Groups)
            {
                GroupBlock block;
                if (!_blocks.TryGetValue(group.FolderPath, out block)) block = NewBlock();
                Update(block, group);
                if (wanted.Count > 0) wanted.Add(block.LineAbove);
                wanted.Add(block.Panel);
                blocks[group.FolderPath] = block;
            }
            if (wanted.Count == 0)
                wanted.Add(App.Groups.Notice != null ? UiHelpers.MakeHint(App.Groups.Notice) : BuildAddGroupRow());
            UiHelpers.SetChildren(Root, wanted);
            _blocks = blocks;
            ForgetOldAdorners();

            var pane = SidebarControl.Owning(this);
            if (pane != null) pane.RowsChanged();
        }

        private GroupBlock NewBlock()
        {
            var block = new GroupBlock();
            block.Panel.Children.Add(block.Items);
            EnableItemsDrop(block);
            return block;
        }

        private void Update(GroupBlock block, PinnedGroup group)
        {
            group.Expanded = UiState.GetExpanded("group:" + group.FolderPath);
            block.Group = group;
            block.Tab = group.Active;

            var tabs = group.Tabs.Select(t => t.FolderPath).ToList();
            if (block.HeaderTabs == null || !block.HeaderTabs.SequenceEqual(tabs)) BuildHeader(block, tabs);
            if (block.Strip != null) MarkActiveTab(block);
            if (block.Open != group.Expanded || block.Items.Children.Count == 0) ShowOpen(block, group.Expanded);

            block.Filled = false;
            if (block.Open || _searching) FillRows(block);
        }

        private void BuildHeader(GroupBlock block, List<string> tabs)
        {
            var before = block.HeaderTabs;
            if (before != null) block.Panel.Children.RemoveAt(0);
            block.HeaderTabs = tabs;
            block.Panel.Children.Insert(0, tabs.Count > 1 ? BuildTabRow(block) : BuildSingleHeader(block));
            block.Chevron.Angle = block.Open ? 90 : 0;

            // A tab that was just added, moved or renamed is shown whole.
            int edited = tabs.IndexOf(App.Groups.EditedTab);
            if (before != null && block.Strip != null && edited >= 0 && !before.Contains(tabs[edited]))
                block.Strip.Reveal(block.Buttons[edited]);
        }

        // Another tab became the active one: the strip scrolls to it. A strip that was only built again keeps
        // its position.
        private static void MarkActiveTab(GroupBlock block)
        {
            var before = block.Marked;
            var active = block.Buttons[block.Group.ActiveTab];
            if (active == before) return;
            if (before != null) before.Mark(false);
            active.Mark(true);
            block.Marked = active;

            bool sameTab = before == null ? block.StripPlaced : !block.Buttons.Contains(before) && before.Label == active.Label;
            if (!sameTab) block.Strip.Reveal(active);
        }

        private static void ShowOpen(GroupBlock block, bool open)
        {
            block.Open = open;
            block.Items.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            block.Items.MaxHeight = open ? double.PositiveInfinity : 0;
            block.Chevron.BeginAnimation(RotateTransform.AngleProperty, null);
            block.Chevron.Angle = open ? 90 : 0;
        }

        private void Toggle(GroupBlock block)
        {
            block.Open = block.Group.Expanded = !block.Open;
            UiState.SetExpanded("group:" + block.Group.FolderPath, block.Open);
            if (block.Open && !block.Filled) FillRows(block);
            UiHelpers.ToggleExpand(block.Items, block.Chevron, block.Open);
        }

        // ---- pin rows ----

        // Folders and files alike; files open, folders navigate. The number in a shortcut's name is left out
        // of the key, and a pin that only changed places keeps its row.
        private void FillRows(GroupBlock block)
        {
            var pins = new Dictionary<FolderTreeNode, PinnedFolder>();
            block.Rows.Begin();
            foreach (var pin in block.Tab.Items)
            {
                bool exists = pin.TargetPath.Length > 0 && PathStatus.IsAlive(pin.TargetPath);
                bool isFile = PathStatus.IsFile(pin.TargetPath);
                var name = pin.DisplayName;
                var target = pin.TargetPath;
                var row = block.Rows.Add(name + "|" + target, exists + "|" + isFile,
                    () => BuildPinRow(block, name, target, exists, isFile));
                pins[(FolderTreeNode)row] = pin;
            }
            block.Rows.End(block.Items);
            block.Pins = pins;
            block.Filled = true;
        }

        private FolderTreeNode BuildPinRow(GroupBlock block, string name, string target, bool exists, bool isFile)
        {
            var context = new PinDropContext
            {
                GroupName = GroupStore.DisplayName(block.Group),
                PinHere = paths => App.Groups.AddPins(block.Tab, paths, null)
            };
            var node = new FolderTreeNode(name, target, exists, _navigate, 0, isFile, null, context);
            UiHelpers.MenuOnOpen(node.Row, m => FillPinMenu(m, block, node, isFile));
            WirePinDragSource(block, node);
            return node;
        }

        // ---- single-tab header ----

        private FrameworkElement BuildSingleHeader(GroupBlock block)
        {
            TextBlock label;
            var header = UiHelpers.BuildHeader(block.Tab.Name, () => Toggle(block), () => RenameGroup(block),
                out block.Chevron, out label);
            block.Strip = null;
            block.Marked = null;
            UiHelpers.MenuOnOpen(header, m => FillGroupMenu(m, block));
            AddPlusButton(header, block);
            WireGroupDrag(header, block);
            EnableGroupDrop(header, block);
            return header;
        }

        // ---- multi-tab row ----

        private FrameworkElement BuildTabRow(GroupBlock block)
        {
            var grid = new Grid { Margin = new Thickness(6, 6, 8, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            block.Chevron = new RotateTransform(0);
            var glyph = new TextBlock
            {
                Text = "\uE76C", // Segoe MDL2 ChevronRight
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 10,
                Foreground = UiHelpers.AppBrush("ChevronColor"),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = block.Chevron
            };
            var chevHit = new Border { Width = 18, Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = glyph };
            UiHelpers.OnClick(chevHit, () => Toggle(block));
            WireGroupDrag(chevHit, block); // drag the chevron to move the whole tab group
            Grid.SetColumn(chevHit, 0);
            grid.Children.Add(chevHit);

            BuildStrip(block);
            Grid.SetColumn(block.Strip, 1);
            grid.Children.Add(block.Strip);

            var addTab = PlusButton(13, "Add tab");
            addTab.Click += (s, e) =>
            {
                var v = TextPrompt.Ask("New tab name", "");
                if (v != null) App.Groups.AddTab(block.Group, v);
            };
            Grid.SetColumn(addTab, 2);
            grid.Children.Add(addTab);

            UiHelpers.MenuOnOpen(grid, m => FillGroupMenu(m, block));
            // The row is a drop target for groups (merge) and tabs (move in).
            EnableGroupDrop(grid, block);
            return grid;
        }

        private void BuildStrip(GroupBlock block)
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            block.Buttons = Enumerable.Range(0, block.Group.Tabs.Count).Select(i => BuildTabButton(block, i)).ToList();
            foreach (var button in block.Buttons) bar.Children.Add(button);

            var strip = new TabStrip { Key = "strip:" + block.Group.FolderPath, Content = bar, AllowDrop = true };
            strip.DragOver += (s, e) => { strip.ScrollForDrag(e); OnTabBarDragOver(bar, block, e); };
            strip.DragLeave += (s, e) => OnTabBarDragLeave(strip, e);
            strip.Drop += (s, e) => OnTabBarDrop(bar, block, e);
            block.StripPlaced = strip.StartAt(block.Strip == null ? (double?)null : block.Strip.HorizontalOffset);
            block.Strip = strip;
        }

        private GroupTab BuildTabButton(GroupBlock block, int index)
        {
            var btn = new GroupTab(block, index);
            UiHelpers.MenuOnOpen(btn, m => FillTabMenu(m, block, btn.Tab));

            btn.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2) { e.Handled = true; RenameTab(btn.Tab); return; }
                BeginMaybeDrag(btn, e);
            };
            btn.PreviewMouseLeftButtonUp += (s, e) =>
            {
                // Only the tab the press landed on counts as a click. Releasing over a tab after pressing
                // somewhere else does not switch to it.
                if (_maybeDrag && ReferenceEquals(_pressedSource, btn)) ShowTab(block, index);
                EndMaybeDrag();
            };
            WireTabDrag(btn);
            return btn;
        }

        // Clicking a tab of a closed group opens the group on that tab.
        private void ShowTab(GroupBlock block, int index)
        {
            UiState.SetExpanded("group:" + block.Group.FolderPath, true);
            App.Groups.SetActiveTab(block.Group, index);
            Rebuild();
        }

        // ---- add group affordances ----

        private void AddPlusButton(Grid header, GroupBlock block)
        {
            var plus = PlusButton(14, "Add group below");
            plus.Opacity = 0;
            plus.Click += (s, e) => AskForGroupAfter(block);
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(plus, header.ColumnDefinitions.Count - 1);
            header.Children.Add(plus);
            header.MouseEnter += (s, e) => plus.Opacity = 1;
            header.MouseLeave += (s, e) => plus.Opacity = 0;
        }

        private static Button PlusButton(double size, string tip)
        {
            var plus = new Button
            {
                Content = "+",
                FontSize = size,
                FontWeight = FontWeights.Bold,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = UiHelpers.AppBrush("ChevronColor"),
                Cursor = Cursors.Hand,
                Padding = new Thickness(6, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            UiHelpers.NameButton(plus, tip);
            return plus;
        }

        private static FrameworkElement BuildAddGroupRow()
        {
            var btn = new Button
            {
                Content = "+  Add group",
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Foreground = UiHelpers.AppBrush("TextSecondary"),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Padding = new Thickness(8, 6, 8, 6),
                FontSize = 12
            };
            btn.Click += (s, e) =>
            {
                var v = TextPrompt.Ask("New group name", "");
                if (v != null) App.Groups.CreateGroup(v);
            };
            return btn;
        }
    }
}
