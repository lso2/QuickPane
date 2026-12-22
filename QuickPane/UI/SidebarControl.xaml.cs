// SidebarControl.xaml.cs
// Purpose: the pane's root control: builds the sections, rebuilds on settings and theme changes, profile tabs, collapse and resize.
// Reason: every host (Explorer window, beside window, dialog, desktop dock) shows this one control.
// Defines: SidebarControl (owner of the partial set).
// Set: SidebarControl.xaml.cs, SidebarControl.Filter.cs, SidebarControl.Keyboard.cs, SidebarControl.Wheel.cs.
// Doc: docs/notes/QuickPane/UI/SidebarControl.xaml.cs.md
using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using QuickPane.Services;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.UI
{
    /// <summary>
    /// Root of the embedded sidebar. Builds the sections in the order from settings, opens the real
    /// Settings window from its gear button, and rebuilds when the theme or a setting it draws changes.
    /// Each section redraws itself when its own data changes. One instance per Explorer window.
    /// </summary>
    public partial class SidebarControl : UserControl
    {
        private Action<string> _navigate;
        private bool _wired;
        private bool _detached;
        private bool _updateQueued;
        private string _sectionsShow;

        /// <summary>Process name of the app whose file dialog hosts this pane, or null in an Explorer
        /// window. The per-app sections exist only to answer "where does this app save", which an
        /// Explorer window has no answer to, so they are built only when this is set.</summary>
        public string HostApp { get; set; }

        /// <summary>The Explorer window this pane is in or beside, or zero in a file dialog and in the desktop
        /// dock.</summary>
        public IntPtr HostWindow { get; set; }

        /// <summary>The pane a row belongs to, found by walking up from the row. A row is built before it
        /// is in the tree, so anything that depends on the host app has to ask at the moment it is
        /// needed rather than at construction.</summary>
        internal static SidebarControl Owning(DependencyObject d)
        {
            while (d != null)
            {
                var sb = d as SidebarControl;
                if (sb != null) return sb;
                d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d);
            }
            return null;
        }

        /// <summary>Set while a drag or a context menu is active anywhere in a pane, so the desktop
        /// dock does not auto-collapse out from under the user mid-interaction.</summary>
        public static bool SuppressAutoHide;

        public SidebarControl()
        {
            InitializeComponent();

            AddHandler(ContextMenuOpeningEvent, new ContextMenuEventHandler((s, e) => SuppressAutoHide = true), true);
            AddHandler(ContextMenuClosingEvent, new ContextMenuEventHandler((s, e) => SuppressAutoHide = false), true);
            WireKeyboard();
            _filter.Changed += QueueFilter;

            PreviewMouseWheel += OnWheel;
            Loaded += (s, e) => { Wire(); HookHWheel(); };
            Unloaded += (s, e) => { Unwire(); UnhookHWheel(); };
        }

        public void Attach(Action<string> navigate)
        {
            _navigate = navigate;
            Wire();
            UpdateFromSettings();
        }

        private void Wire()
        {
            if (_wired || _detached) return;
            _wired = true;
            if (App.Theme != null) App.Theme.ThemeChanged += OnThemeChanged;
            if (App.Settings != null) App.Settings.Changed += OnSettingsChanged;
            ShellChanges.FolderChanged += OnFolderChanged;
        }

        private void Unwire()
        {
            if (!_wired) return;
            _wired = false;
            if (App.Theme != null) App.Theme.ThemeChanged -= OnThemeChanged;
            if (App.Settings != null) App.Settings.Changed -= OnSettingsChanged;
            ShellChanges.FolderChanged -= OnFolderChanged;
        }

        /// <summary>Release every subscription this pane and its sections hold, for good.
        ///
        /// A pane is hosted in an HwndSource, and disposing that host destroys the window without WPF
        /// ever raising Unloaded on the root visual, so the Unloaded handler above never runs for a pane
        /// torn down that way. The services it listens to all outlive the pane, so a pane left subscribed
        /// to them is held in memory for the life of the process and goes on redrawing itself. Every host
        /// calls this before disposing its window. A redraw that is still queued finds the flag set and
        /// does nothing, and nothing signs the pane up again.</summary>
        public void Detach()
        {
            if (_detached) return;
            _detached = true;
            Unwire();
            UnhookHWheel();
            DetachSections();
        }

        /// <summary>Each section holds subscriptions of its own, and clearing the panel only raises
        /// Unloaded on a pane that was loaded, so they are told directly.</summary>
        private void DetachSections()
        {
            foreach (var child in SectionsPanel.Children)
            {
                var g = child as GroupSection; if (g != null) { g.Detach(); continue; }
                var r = child as RecentsSection; if (r != null) { r.Detach(); continue; }
                var c = child as ComputerSection; if (c != null) { c.Detach(); continue; }
                var ra = child as RecentAppsSection; if (ra != null) { ra.Detach(); continue; }
                var ad = child as AppDefaultsSection; if (ad != null) { ad.Detach(); continue; }
                var sh = child as SshSection; if (sh != null) { sh.Detach(); continue; }
            }
        }

        /// <summary>Put the caret in the search box, for the keyboard shortcut.</summary>
        public bool FocusSearch()
        {
            var box = SectionsPanel.Children.OfType<SearchSection>().FirstOrDefault();
            if (box == null) return false;
            box.FocusBox();
            return true;
        }

        /// <summary>
        /// Give the pane's own window the keyboard, so a text box inside it receives what is typed.
        ///
        /// A pane is a child of another application's window and is created without activation, which is
        /// what stops it stealing focus from Explorer every time it appears. The cost is that clicking
        /// into it moves nothing: the host window's thread still owns the input queue that decides where
        /// keystrokes land, so focus has to be taken by borrowing that queue for the length of the call.
        /// </summary>
        internal bool FocusHostWindow()
        {
            try
            {
                var src = PresentationSource.FromVisual(this) as HwndSource;
                if (src == null || src.Handle == IntPtr.Zero) return false;

                IntPtr fg = NM.GetForegroundWindow();
                uint pid;
                uint theirs = fg == IntPtr.Zero ? 0 : NM.GetWindowThreadProcessId(fg, out pid);
                uint ours = NM.GetCurrentThreadId();

                bool attached = theirs != 0 && theirs != ours && NM.AttachThreadInput(ours, theirs, true);
                try { NM.SetFocus(src.Handle); }
                finally { if (attached) NM.AttachThreadInput(ours, theirs, false); }
                return true;
            }
            catch (Exception ex) { Log.Error("move the keyboard into the pane", ex); return false; }
        }

        // ---- building --------------------------------------------------------

        // Every color in the pane is read while it is built.
        private void OnThemeChanged()
        {
            _sectionsShow = null;
            QueueUpdate();
        }

        private void OnSettingsChanged(object sender, EventArgs e) { QueueUpdate(); }

        private void QueueUpdate()
        {
            if (_updateQueued || _detached) return;
            _updateQueued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _updateQueued = false;
                UpdateFromSettings();
            }), DispatcherPriority.Normal);
        }

        // A save that changes nothing the sections draw, such as a new pane width, leaves them as they are.
        private void UpdateFromSettings()
        {
            if (_detached || App.Settings == null) return;
            RefreshProfileTabs();
            WireTabHover();
            ApplyProfileTabsState();

            var shows = SectionsShow();
            if (shows == _sectionsShow) return;
            _sectionsShow = shows;
            BuildSections();
        }

        private static string SectionsShow()
        {
            var s = App.Settings.Current;
            return s.RecentAppsSource + "|" +
                string.Join("|", s.Sections.Where(x => x.Visible).OrderBy(x => x.Order).Select(x => x.Type + ">" + x.Title)) + "|" +
                string.Join("|", s.SshProfiles.Select(p => p.Name + ">" + p.DriveLetter));
        }

        private void BuildSections()
        {
            DetachSections();
            SectionsPanel.Children.Clear();
            foreach (var setting in App.Settings.Current.Sections.Where(x => x.Visible).OrderBy(x => x.Order).ToList())
            {
                FrameworkElement section = BuildSection(setting.Type);
                if (section == null) continue; // e.g. Linux when WSL is not installed
                if (SectionsPanel.Children.Count > 0) SectionsPanel.Children.Add(UiHelpers.MakeSeparator());
                SectionsPanel.Children.Add(section);
            }
            if (_filter.Active) ApplyFilter();
        }

        // ---- profile tabs ----------------------------------------------------
        private bool _tabsHover;
        private bool _hoverWired;
        private bool _paneCollapsed;
        private int _profilesShown = -1, _profileShown = -1;

        private void WireTabHover()
        {
            if (_hoverWired || HeaderPanel == null) return;
            _hoverWired = true;
            HeaderPanel.MouseEnter += (s, e) => { _tabsHover = true; ApplyProfileTabsState(); };
            HeaderPanel.MouseLeave += (s, e) => { _tabsHover = false; ApplyProfileTabsState(); };
        }

        private void RefreshProfileTabs()
        {
            if (ProfileTabsBar == null || App.Settings == null) return;
            ProfileTabsBar.Children.Clear();
            var st = App.Settings.Current;
            var profiles = st.Profiles;
            if (profiles == null) return;

            for (int i = 0; i < profiles.Count; i++)
            {
                int idx = i;
                bool active = i == st.ActiveProfileIndex;
                var tab = new Border
                {
                    Padding = new Thickness(8, 2, 8, 3),
                    Margin = new Thickness(0, 0, 4, 0),
                    CornerRadius = new CornerRadius(3),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    // A neutral lift off the pane rather than an accent tint, which reads as a colored
                    // highlight over a tinted surface.
                    Background = active ? UiHelpers.AppBrush("BadgeBackground") : Brushes.Transparent,
                    Child = new TextBlock
                    {
                        Text = profiles[i].Name,
                        FontSize = 12,
                        FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = active ? UiHelpers.AppBrush("TextPrimary") : UiHelpers.AppBrush("TextSecondary")
                    }
                };
                UiHelpers.OnClick(tab, () => App.Settings.SwitchProfile(idx));
                ProfileTabsBar.Children.Add(tab);
            }
            RevealProfileTab(profiles.Count, st.ActiveProfileIndex);
        }

        // The strip scrolls to an added profile and to a chosen one. In between it stays where it was scrolled to.
        private void RevealProfileTab(int count, int active)
        {
            bool first = _profilesShown < 0;
            int show = first ? (ProfileTabsHost.StartAt(null) ? -1 : active)
                : count > _profilesShown ? count - 1
                : active != _profileShown ? active : -1;
            _profilesShown = count;
            _profileShown = active;
            if (show >= 0 && show < count) ProfileTabsHost.Reveal((FrameworkElement)ProfileTabsBar.Children[show]);
        }

        private void ApplyProfileTabsState()
        {
            if (ProfileTabsHost == null) return;
            if (App.Settings == null) { ProfileTabsHost.Visibility = Visibility.Collapsed; return; }
            var st = App.Settings.Current;
            bool show = st.ShowProfileTabs && !_paneCollapsed && (st.Profiles != null && st.Profiles.Count > 0);
            if (!show) { ProfileTabsHost.Visibility = Visibility.Collapsed; return; }
            // Auto-hide collapses the row until the cursor is over the header.
            ProfileTabsHost.Visibility = (st.ProfileTabsAutoHide && !_tabsHover)
                ? Visibility.Collapsed : Visibility.Visible;
        }

        private FrameworkElement BuildSection(string type)
        {
            switch (type)
            {
                case "groups":
                    var g = new GroupSection(); g.Build(_navigate); return g;
                case "recents":
                    var r = new RecentsSection(); r.Build(_navigate); return r;
                case "search":
                    return new SearchSection(_filter);
                case "appdefaults":
                    // Only inside a file dialog: an Explorer window is not an app asking for a folder.
                    if (string.IsNullOrEmpty(HostApp)) return null;
                    var ad = new AppDefaultsSection(); ad.Build(_navigate, HostApp); return ad;
                case "recentapps":
                    var ra = new RecentAppsSection(); ra.Build(_navigate); return ra;
                case "computer":
                    var c = new ComputerSection(); c.Build(_navigate); return c;
                case "network":
                    // shell: form rather than the raw CLSID. Navigate2 rejects "::{GUID}" outright with
                    // "value does not fall within the expected range".
                    var n = new ShellRootSection("network", "Network", "shell:NetworkPlacesFolder");
                    n.Build(_navigate); return n;
                case "linux":
                    if (!ShellRootSection.WslPresent()) return null;
                    var lx = new ShellRootSection("linux", "Linux", "\\\\wsl$");
                    lx.Build(_navigate); return lx;
                case "ssh":
                    if (App.Settings.Current.SshProfiles.Count == 0) return null;
                    var ssh = new SshSection(); ssh.Build(_navigate); return ssh;
                default:
                    return null;
            }
        }

        // ---- settings ----------------------------------------------

        // Opens the real Settings window instead of embedding a second, cramped copy of the settings
        // UI in the sidebar itself, so there is exactly one settings surface to keep in sync.
        private void OnGearClick(object sender, RoutedEventArgs e)
        {
            App.ShowSettings();
        }

        // ---- support + resize ----

        private void OnSupportClick(object sender, RoutedEventArgs e)
        {
            OpenSupportLink();
        }

        /// <summary>Action for the title-row toggle. The host decides what it does: collapse the pane
        /// for the window modes, or toggle auto-hide for the desktop dock.</summary>
        public Action TitleToggle;

        private void OnTitleToggle(object sender, RoutedEventArgs e)
        {
            var t = TitleToggle;
            if (t != null) t();
        }

        /// <summary>Collapse to just the title strip (only the expand chevron stays), or restore.</summary>
        public void SetCollapsed(bool collapsed)
        {
            _paneCollapsed = collapsed;
            ApplyProfileTabsState();
            var v = collapsed ? Visibility.Collapsed : Visibility.Visible;
            if (TitleContent != null) TitleContent.Visibility = v;
            if (Scroller != null) Scroller.Visibility = v;
            if (SupportButton != null) SupportButton.Visibility = v;
            if (GearButton != null) GearButton.Visibility = v;
            if (TitleToggleGlyph != null) TitleToggleGlyph.Text = collapsed ? "" : ""; // ChevronRight / ChevronLeft
            if (TitleToggleButton != null) UiHelpers.NameButton(TitleToggleButton, collapsed ? "Expand" : "Collapse");
        }

        internal static void OpenSupportLink()
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://plexpixel.com/donate") { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Error("open support link", ex); }
        }

        private int _resizeStartPx;
        private double _resizeAccum;
        private bool _resizeFromLeft;

        /// <summary>Place the resize grip on the left edge (used in beside mode, where the right edge is
        /// held flush against the Explorer window). Dragging the left edge outward widens the pane.</summary>
        public void SetResizeFromLeft(bool fromLeft)
        {
            _resizeFromLeft = fromLeft;
            ResizeThumb.HorizontalAlignment = fromLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        }

        /// <summary>Keep the last part of the right edge free of rows, and let the grip span it. A maximized window
        /// next to the desktop dock lies over that part with its invisible frame.</summary>
        public void ClearRightEdge(double width)
        {
            Body.Margin = new Thickness(0, 0, width, 0);
            ResizeThumb.Width += width;
        }

        private void OnResizeStarted(object sender, DragStartedEventArgs e)
        {
            _resizeStartPx = App.Settings != null ? App.Settings.Current.SidebarWidthPx : 220;
            _resizeAccum = 0;
        }

        private void OnResizeDelta(object sender, DragDeltaEventArgs e)
        {
            if (App.Settings == null) return;
            _resizeAccum += e.HorizontalChange;
            double scale = 1.0;
            try { scale = VisualTreeHelper.GetDpi(this).DpiScaleX; } catch { }
            int sign = _resizeFromLeft ? -1 : 1; // dragging the left grip outward (left) widens
            int px = _resizeStartPx + sign * (int)Math.Round(_resizeAccum * scale);
            App.Settings.NotifyWidthLive(px);
        }

        private void OnResizeCompleted(object sender, DragCompletedEventArgs e)
        {
            if (App.Settings != null) App.Settings.Save(); // persist the final width
        }
    }
}
