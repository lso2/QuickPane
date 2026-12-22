// FolderItem.xaml.cs
// Purpose: a single clickable folder row with an icon, used by the App Folders section.
// Reason: App Folders rows need click and Enter handling without the tree behavior of FolderTreeNode.
// Defines: FolderItem.
// Doc: docs/notes/QuickPane/UI/FolderItem.xaml.cs.md
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace QuickPane.UI
{
    /// <summary>One folder row. Shows the real shell icon for the target so custom folder icons are
    /// respected, dims broken targets without deleting them.</summary>
    public partial class FolderItem : UserControl
    {
        public string DisplayName { get; private set; }
        public string TargetPath { get; private set; }
        public bool IsBroken { get; private set; }

        public event Action Clicked;

        private bool _isFile;
        private bool _middlePressed;

        public FolderItem()
        {
            InitializeComponent();
            MouseEnter += (s, e) => Root.Background = Brush("ItemHoverBackground");
            MouseLeave += (s, e) => Root.Background = Brushes.Transparent;
            UiHelpers.OnClick(this, Activate);

            // Middle-clicking a folder row opens it in a new tab, or in a new window where Explorer has no tabs.
            MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) { _middlePressed = true; e.Handled = true; } };
            MouseUp += (s, e) =>
            {
                if (e.ChangedButton != MouseButton.Middle) return;
                e.Handled = true;
                bool pressedHere = _middlePressed;
                _middlePressed = false;
                if (pressedHere && !IsBroken && !_isFile && !string.IsNullOrEmpty(TargetPath))
                    FolderActions.OpenBeside(this, TargetPath);
            };
            MouseLeave += (s, e) => _middlePressed = false;

            // Reachable by keyboard: arrows move between rows and Enter opens the one in focus. Rows are
            // only in the tab order when keyboard navigation is switched on, so nothing changes for
            // anyone who leaves it off.
            Focusable = true;
            KeyDown += (s, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Enter && e.Key != System.Windows.Input.Key.Space) return;
                var h = Clicked;
                if (h != null) { h(); e.Handled = true; }
            };
            GotKeyboardFocus += (s, e) => Root.Background = UiHelpers.AppBrush("ItemHoverBackground");
            LostKeyboardFocus += (s, e) => Root.Background = System.Windows.Media.Brushes.Transparent;
        }

        /// <summary>The text this row shows, which is what the pane's search box filters on.</summary>
        public string LabelText { get; private set; }

        /// <summary>Open the row the way a click does, for Enter in the pane's search box.</summary>
        internal void Activate()
        {
            var h = Clicked;
            if (h != null) h();
        }

        public void Bind(string display, string targetPath, bool exists, bool isFile = false)
        {
            LabelText = display;
            DisplayName = display;
            TargetPath = targetPath;
            IsBroken = !exists;
            _isFile = isFile;
            Label.Text = display;
            System.Windows.Automation.AutomationProperties.SetName(this, display);
            ToolTip = targetPath;

            IconHelper.ShowPathIcon(Icon, targetPath, exists, isFile);

            if (IsBroken)
            {
                Root.Opacity = UiHelpers.Faded(0.5);
                Label.Foreground = Brush("BrokenLinkColor");
                ToolTip = targetPath + "  (target not found)";
            }
        }

        private Brush Brush(string key)
        {
            var b = TryFindResource(key) as Brush;
            return b ?? Brushes.Transparent;
        }
    }
}
