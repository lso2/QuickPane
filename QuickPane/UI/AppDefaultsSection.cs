// AppDefaultsSection.cs
// Purpose: the App Folders section of a pane in a file dialog: the folder chosen for the app that opened it.
// Reason: the place an app always works in is the first thing in reach when that app asks for a file.
// Defines: AppDefaultsSection.
// Doc: docs/notes/QuickPane/UI/AppDefaultsSection.cs.md
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using QuickPane.Services;

namespace QuickPane.UI
{
    /// <summary>Set from any pane folder's right-click menu. The pane builds this section only inside a
    /// dialog, because an Explorer window is nobody's app.</summary>
    internal sealed class AppDefaultsSection : UserControl
    {
        private readonly SectionFrame _frame;
        private Action<string> _navigate;
        private string _app;
        private bool _wired, _detached;

        public AppDefaultsSection()
        {
            var root = new StackPanel();
            Focusable = false;
            Content = root;
            _frame = new SectionFrame(root, "appdefaults", "App Folders", FillRows);
            // Windows theme changes unload a pane's content and load it again.
            Loaded += (s, e) => { if (!_wired) { Wire(); OnChanged(); } };
            Unloaded += (s, e) => Unwire();
        }

        private void Wire()
        {
            if (_wired || _detached || App.AppDefaults == null) return;
            _wired = true;
            App.AppDefaults.Changed += OnChanged;
        }

        private void Unwire()
        {
            if (!_wired) return;
            _wired = false;
            App.AppDefaults.Changed -= OnChanged;
        }

        /// <summary>Release this section for good. Called by the pane, because a pane hosted in an
        /// HwndSource never raises Unloaded. A redraw that is still queued finds the section detached and
        /// does nothing.</summary>
        public void Detach()
        {
            _detached = true;
            Unwire();
        }

        private void OnChanged()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_detached || _app == null) return;
                _frame.Refresh();
                var pane = SidebarControl.Owning(this);
                if (pane != null) pane.RowsChanged();
            }), DispatcherPriority.Loaded);
        }

        public void Build(Action<string> navigate, string app)
        {
            if (_detached) return;
            _navigate = navigate;
            _app = app;
            Wire();
            _frame.Refresh();
        }

        internal void SetSearching(bool searching) { _frame.SetSearching(searching); }

        private void FillRows()
        {
            _frame.Items.Children.Clear();
            var folder = App.AppDefaults == null ? null : App.AppDefaults.For(_app);
            _frame.Items.Children.Add(string.IsNullOrEmpty(folder)
                ? (UIElement)UiHelpers.MakeHint("Right-click a folder and choose \"Always start " + _app + " here\"")
                : Row(folder));
        }

        private FolderItem Row(string folder)
        {
            var row = new FolderItem();
            var name = Path.GetFileName(folder);
            row.Bind(string.IsNullOrEmpty(name) ? folder : name, folder, true);
            row.FontWeight = FontWeights.SemiBold;
            row.Clicked += () => _navigate(folder);
            UiHelpers.MenuOnOpen(row, menu =>
            {
                var clear = new MenuItem { Header = "Forget this folder for " + _app };
                clear.Click += (s, e) => App.AppDefaults.Remove(_app);
                menu.Items.Add(clear);
            });
            return row;
        }
    }
}
