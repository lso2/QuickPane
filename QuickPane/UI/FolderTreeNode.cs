// FolderTreeNode.cs
// Purpose: one folder or file row in the pane: its icon, name, click, keyboard and right-click menu.
// Reason: groups, recents, drives and shell roots share one row type with one set of click, middle-click and drop rules.
// Defines: PinDropContext, FolderTreeNode (owner of the partial set).
// Set: FolderTreeNode.cs, FolderTreeNode.Children.cs, FolderTreeNode.Drop.cs.
// Doc: docs/notes/QuickPane/UI/FolderTreeNode.cs.md
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuickPane.Services;

namespace QuickPane.UI
{
    /// <summary>Context handed to a pinned row so an ambiguous drop can offer "Pin to group".</summary>
    internal sealed class PinDropContext
    {
        public string GroupName;
        public Action<string[]> PinHere;
    }

    /// <summary>
    /// A folder or file row. Folder rows can expand to reveal subfolders inline, like the native
    /// Explorer tree; file rows open their target. Building a row performs no disk access at all:
    /// existence and file-vs-folder come from the caller (probe cache), and the icon and the subfolders
    /// are read on background threads.
    /// </summary>
    internal sealed partial class FolderTreeNode : StackPanel
    {
        private readonly string _path;
        private readonly int _level;
        private readonly Action<string> _navigate;
        private readonly Border _row;
        private readonly StackPanel _children;
        private readonly RotateTransform _chevron;
        private readonly TextBlock _chevGlyph;
        private readonly PinDropContext _pinContext;
        private readonly Func<int, List<FrameworkElement>> _childProvider;
        private readonly Action _onClick;
        private readonly Action _activate;    // the row's action, run by clicking the row or pressing Enter on it
        private bool _expanded;
        private bool _leftPressed, _middlePressed;
        private readonly bool _hasChildren;

        public Border Row { get { return _row; } }

        /// <summary>The row's visible text, for the pane's filter.</summary>
        public string LabelText { get; private set; }

        /// <param name="showIcon">Puts the row's icon into its image. A null value shows the icon of the
        /// path.</param>
        /// <param name="childProvider">Supplies this node's children instead of enumerating the path,
        /// for a virtual root such as This PC whose children are drives rather than subfolders. A node
        /// built this way is not a drop target, because its path names a shell folder and not a
        /// directory anything can be copied into.</param>
        /// <param name="onClick">Run instead of opening the path, for a row that stands for something
        /// the pane does rather than somewhere it goes, such as a program to start.</param>
        public FolderTreeNode(string display, string path, bool exists, Action<string> navigate, int level,
            bool isFile = false, Action<Image> showIcon = null, PinDropContext pinContext = null,
            Func<int, List<FrameworkElement>> childProvider = null, Action onClick = null)
        {
            _path = path;
            _level = level;
            _navigate = navigate;
            _pinContext = pinContext;
            _childProvider = childProvider;
            _onClick = onClick;
            LabelText = display;

            // Any existing folder gets an expander, with no look inside it. An empty one opens out to nothing.
            _hasChildren = !isFile && (exists || childProvider != null);
            _chevron = new RotateTransform(0);
            _chevGlyph = new TextBlock
            {
                Text = "", // Segoe MDL2 ChevronRight, same glyph and size as the group caret
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 10,
                Foreground = UiHelpers.AppBrush("ChevronColor"),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _chevron,
                // A row whose children are handed to it always shows its caret, because there is no
                // other sign that This PC or a browser opens out into something. A folder row keeps the
                // hover behavior: every folder has a caret and showing them all is just noise.
                Opacity = childProvider != null ? 1 : 0
            };
            var chevHit = new Border { Width = 18, Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = _chevGlyph };
            chevHit.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                if (!_leftPressed) return;
                _leftPressed = false;
                Toggle();
            };

            var icon = new Image
            {
                Width = 16,
                Height = 16,
                Margin = new Thickness(2, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            if (showIcon != null) showIcon(icon);
            else IconHelper.ShowPathIcon(icon, path, exists, isFile);
            var label = new TextBlock
            {
                Text = display,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = exists ? UiHelpers.AppBrush("TextPrimary") : UiHelpers.AppBrush("BrokenLinkColor")
            };

            var content = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(level * 14, 0, 0, 0) };
            content.Children.Add(chevHit);
            content.Children.Add(icon);
            content.Children.Add(label);

            _row = new RowBorder(display, () => _activate())
            {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 4, 8, 4),
                Cursor = Cursors.Hand,
                Child = content,
                ToolTip = exists ? path : path + "  (target not found)",
                Opacity = exists ? 1 : UiHelpers.Faded(0.5)
            };
            _row.MouseEnter += (s, e) => { _row.Background = UiHelpers.AppBrush("ItemHoverBackground"); if (_hasChildren) _chevGlyph.Opacity = 1; };
            _row.MouseLeave += (s, e) =>
            {
                _row.Background = _row.IsKeyboardFocused ? UiHelpers.AppBrush("ItemHoverBackground") : Brushes.Transparent;
                _leftPressed = _middlePressed = false;
                if (!_expanded && _childProvider == null) _chevGlyph.Opacity = 0;
            };
            _activate = () =>
            {
                if (_onClick != null) { _onClick(); return; }
                // A row built before its target was probed can carry a stale "file", and opening a folder
                // as a file starts a new Explorer window. The cached kind is read again at click time.
                bool fileNow = isFile && PathStatus.IsFile(path);
                if (exists && !fileNow) _navigate(path);
                else if (fileNow) FolderActions.OpenFile(path);
            };
            // Only a press that started on this row counts. Clicking a row to close an open menu releases
            // the button here with no press before it.
            _row.MouseLeftButtonDown += (s, e) => _leftPressed = true;
            _row.MouseLeftButtonUp += (s, e) =>
            {
                bool pressedHere = _leftPressed;
                _leftPressed = false;
                if (pressedHere) _activate();
            };
            // Middle-clicking a folder row opens it in a new tab, or in a new window where Explorer has no tabs.
            _row.MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) { _middlePressed = true; e.Handled = true; } };
            _row.MouseUp += (s, e) =>
            {
                if (e.ChangedButton != MouseButton.Middle) return;
                e.Handled = true;
                bool pressedHere = _middlePressed;
                _middlePressed = false;
                if (pressedHere && _onClick == null && exists && !isFile) FolderActions.OpenBeside(this, path);
            };
            if (level > 0 && onClick == null) UiHelpers.MenuOnOpen(_row, FillMenu);

            // Keyboard: pressing Up or Down moves focus between rows (SidebarControl.Keyboard.cs). Pressing
            // Enter or Space opens the row, Right expands it, and Left collapses it.
            _row.Focusable = true;
            _row.FocusVisualStyle = null;
            _row.GotKeyboardFocus += (s, e) => _row.Background = UiHelpers.AppBrush("ItemHoverBackground");
            _row.LostKeyboardFocus += (s, e) => { if (!_row.IsMouseOver) _row.Background = Brushes.Transparent; };
            _row.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter || e.Key == Key.Space) { _activate(); e.Handled = true; }
                else if (e.Key == Key.Right && _hasChildren && !_expanded) { Toggle(); e.Handled = true; }
                else if (e.Key == Key.Left && _expanded) { Toggle(); e.Handled = true; }
            };

            if (!isFile && exists && childProvider == null && onClick == null && !ShellFolders.NeedsShell(path))
                AcceptDrops();

            _children = new StackPanel { Visibility = Visibility.Collapsed, MaxHeight = 0 };

            Children.Add(_row);
            Children.Add(_children);
            RestoreOpen();
        }

        /// <summary>Open the row the way a click does, for Enter in the pane's search box.</summary>
        internal void Activate() { _activate(); }

        // ---- right-click menu of a row inside a tree -----------------------------

        private void FillMenu(ContextMenu menu)
        {
            FolderActions.AddTo(menu, this, _path, () => _navigate(_path));
            menu.Items.Add(MakeItem("Copy path", () => Clipboard.SetText(_path)));
            AddAppDefaultItem(menu, this, _path);
        }

        /// <summary>Add "Always start {app} here" to a folder's menu, in a pane that a file dialog hosts.
        /// An Explorer window has no app for the folder to be the default of.</summary>
        internal static void AddAppDefaultItem(ContextMenu menu, DependencyObject row, string path)
        {
            var pane = SidebarControl.Owning(row);
            var app = pane != null ? pane.HostApp : null;
            if (string.IsNullOrEmpty(app) || App.AppDefaults == null) return;
            menu.Items.Add(new Separator());
            menu.Items.Add(MakeItem("Always start " + app + " here", () => App.AppDefaults.Set(app, path)));
        }

        private static MenuItem MakeItem(string header, Action action)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (s, e) => { try { action(); } catch (Exception ex) { Log.Error("tree menu", ex); } };
            return mi;
        }
    }
}
