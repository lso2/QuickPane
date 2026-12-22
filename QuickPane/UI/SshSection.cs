// SshSection.cs
// Purpose: the SSH section: a row for each saved connection, with Connect on the ones that are not connected.
// Reason: a connected server is a drive and opens out into its folders like any other.
// Defines: SshSection.
// Doc: docs/notes/QuickPane/UI/SshSection.cs.md
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using QuickPane.Models;
using QuickPane.Services;

namespace QuickPane.UI
{
    internal sealed class SshSection : UserControl
    {
        private readonly SectionFrame _frame;
        private Action<string> _navigate;
        private bool _wired, _detached;

        public SshSection()
        {
            var root = new StackPanel();
            Focusable = false;
            Content = root;
            _frame = new SectionFrame(root, "ssh", "SSH", FillRows);
            // Windows theme changes unload a pane's content and load it again.
            Loaded += (s, e) => { if (!_wired) { Wire(); Refresh(); } };
            Unloaded += (s, e) => Unwire();
        }

        private void Wire()
        {
            if (_wired || _detached) return;
            _wired = true;
            SshfsService.MountStatusChanged += Refresh;
        }

        private void Unwire()
        {
            if (!_wired) return;
            _wired = false;
            SshfsService.MountStatusChanged -= Refresh;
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
            Refresh();
        }

        internal void SetSearching(bool searching) { _frame.SetSearching(searching); }

        private void Refresh()
        {
            if (_detached || _navigate == null) return;
            _frame.Refresh();
            var pane = SidebarControl.Owning(this);
            if (pane != null) pane.RowsChanged();
        }

        private void FillRows()
        {
            _frame.Items.Children.Clear();
            var profiles = App.Settings.Current.SshProfiles;
            if (profiles == null) return;
            foreach (var profile in profiles)
                _frame.Items.Children.Add(SshfsService.IsMounted(profile) ? ConnectedRow(profile) : DisconnectedRow(profile));
        }

        private FrameworkElement ConnectedRow(SshProfile profile)
        {
            var node = new FolderTreeNode(profile.Name, SshfsService.DrivePath(profile), true, _navigate, 0);
            UiHelpers.MenuOnOpen(node.Row, m => FillMenu(m, "Disconnect", () => SshfsService.Unmount(profile)));
            return node;
        }

        private static FrameworkElement DisconnectedRow(SshProfile profile)
        {
            var row = new Grid { Margin = new Thickness(6, 2, 8, 2), Background = Brushes.Transparent };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new TextBlock
            {
                Text = profile.Name,
                FontSize = 12,
                Opacity = UiHelpers.Faded(0.6),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = UiHelpers.AppBrush("TextPrimary")
            };
            Grid.SetColumn(name, 0);
            row.Children.Add(name);

            var connect = new Button
            {
                Content = "Connect",
                FontSize = 11,
                Padding = new Thickness(6, 1, 6, 1),
                Background = Brushes.Transparent,
                BorderBrush = UiHelpers.AppBrush("SeparatorColor"),
                BorderThickness = new Thickness(1),
                Foreground = UiHelpers.AppBrush("TextPrimary"),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            Action start = () =>
            {
                connect.IsEnabled = false;
                connect.Content = "Connecting...";
                SshfsService.Connect(profile, problem =>
                {
                    connect.IsEnabled = true;
                    connect.Content = "Connect";
                    System.Windows.Forms.MessageBox.Show(problem, "QuickPane");
                });
            };
            connect.Click += (s, e) => start();
            Grid.SetColumn(connect, 1);
            row.Children.Add(connect);
            UiHelpers.MenuOnOpen(row, m => FillMenu(m, "Connect", start));
            return row;
        }

        private static void FillMenu(ContextMenu menu, string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (s, e) => action();
            menu.Items.Add(item);
            var settings = new MenuItem { Header = "SSH connection settings..." };
            settings.Click += (s, e) => App.ShowSettings();
            menu.Items.Add(settings);
        }
    }
}
