// ComputerSection.xaml.cs
// Purpose: the This PC section: a This PC row that opens out into the drives, each of which opens out into its folders.
// Reason: the section draws the list that DriveService keeps, and it redraws when a drive comes or goes.
// Defines: ComputerSection.
// Doc: docs/notes/QuickPane/UI/ComputerSection.xaml.cs.md
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using QuickPane.Services;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.UI
{
    public partial class ComputerSection : UserControl
    {
        /// <summary>The shell name for This PC. Navigate2 rejects the raw "::{CLSID}" form.</summary>
        private const string ThisPcPath = "shell:MyComputerFolder";
        private const string DefaultTitle = "This PC";

        private readonly SectionFrame _frame;
        private readonly RowCache _drives = new RowCache();
        private Action<string> _navigate;
        private FolderTreeNode _pcNode;
        private bool _wired, _detached;

        public ComputerSection()
        {
            InitializeComponent();
            _frame = new SectionFrame(Root, "computer", DefaultTitle, FillRows);
            // Windows theme changes unload a pane's content and load it again.
            Loaded += (s, e) => { if (!_wired) { Wire(); OnDrivesRefreshed(); } };
            Unloaded += (s, e) => Unwire();
        }

        private void Wire()
        {
            if (_wired || _detached || App.Drives == null) return;
            _wired = true;
            App.Drives.Refreshed += OnDrivesRefreshed;
        }

        private void Unwire()
        {
            if (!_wired) return;
            _wired = false;
            App.Drives.Refreshed -= OnDrivesRefreshed;
        }

        /// <summary>Release this section for good. Called by the pane, because a pane hosted in an
        /// HwndSource never raises Unloaded.</summary>
        public void Detach()
        {
            _detached = true;
            Unwire();
        }

        public void Build(Action<string> navigate)
        {
            if (_detached) return;
            _navigate = navigate;
            Wire();
            _frame.Refresh();
        }

        internal void SetSearching(bool searching) { _frame.SetSearching(searching); }

        // One This PC node holds the drives, and the whole computer is a single row that opens This PC on
        // click and expands to its drives, matching how Network and Linux read.
        private void FillRows()
        {
            if (_pcNode != null) return;
            var title = SectionFrame.Title("computer", DefaultTitle);
            _pcNode = new FolderTreeNode(title, ThisPcPath, true, _navigate, 0,
                showIcon: i => IconHelper.ShowSpecialIcon(i, NM.CSIDL_DRIVES), childProvider: DriveRows);
            _pcNode.Row.ToolTip = title;
            UiHelpers.MenuOnOpen(_pcNode.Row, FillComputerMenu);
            _frame.Items.Children.Add(_pcNode);
        }

        // A drive that is still there keeps its row, with everything open beneath it.
        private void OnDrivesRefreshed()
        {
            if (_pcNode == null) return;
            _pcNode.ReloadChildren();
            var pane = SidebarControl.Owning(this);
            if (pane != null) pane.RowsChanged();
        }

        private List<FrameworkElement> DriveRows(int level)
        {
            _drives.Begin();
            foreach (var d in App.Drives.GetDrives())
            {
                var drive = d;
                _drives.Add(drive.RootPath, drive.Label + "|" + drive.Ready, () => DriveRow(drive, level));
            }
            return _drives.End().Cast<FrameworkElement>().ToList();
        }

        // A drive as an expandable tree node, like a pinned folder, with its free space in the tooltip.
        private FrameworkElement DriveRow(DriveItem drive, int level)
        {
            var label = drive.Label + "  (" + drive.Letter + ")";
            var node = new FolderTreeNode(label, drive.RootPath, drive.Ready, _navigate, level);
            UiHelpers.MenuOnOpen(node.Row, m => FillDriveMenu(m, drive, node));

            // Free space is asked for when the pointer reaches the row, and the tooltip opens a moment later.
            node.Row.MouseEnter += (s, e) => App.Drives.RefreshAsync();
            node.Row.ToolTipOpening += (s, e) => node.Row.ToolTip = DriveTip(label, App.Drives.Find(drive.RootPath));
            return node;
        }

        private static string DriveTip(string label, DriveItem now)
        {
            if (now == null || !now.Ready || now.TotalBytes <= 0) return label;
            const long gb = 1024L * 1024L * 1024L;
            return label + Environment.NewLine + (now.FreeBytes / gb) + " GB free of " + (now.TotalBytes / gb) + " GB";
        }

        private void FillComputerMenu(ContextMenu menu)
        {
            FolderActions.AddTo(menu, _pcNode, ThisPcPath, () => _navigate(ThisPcPath));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Rename", () => SectionFrame.Rename("computer", DefaultTitle)));
        }

        private void FillDriveMenu(ContextMenu menu, DriveItem drive, FolderTreeNode row)
        {
            FolderActions.AddTo(menu, row, drive.RootPath, () => _navigate(drive.RootPath));
            menu.Items.Add(Item("Copy path", () => Clipboard.SetText(drive.RootPath)));
            FolderTreeNode.AddAppDefaultItem(menu, row, drive.RootPath);
        }

        private static MenuItem Item(string header, Action action)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (s, e) => { try { action(); } catch (Exception ex) { Log.Error("drive menu action", ex); } };
            return mi;
        }
    }
}
