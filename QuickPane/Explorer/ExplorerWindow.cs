// ExplorerWindow.cs
// Purpose: one Explorer window's embedded pane: a WPF HwndSource reparented into CabinetWClass.
// Reason: inside mode draws the pane in Explorer's own window. ExplorerContent keeps Explorer's content next to it.
// Defines: ExplorerWindow.
// Doc: docs/notes/QuickPane/Explorer/ExplorerWindow.cs.md
using System;
using System.Windows.Interop;
using QuickPane.Interop;
using QuickPane.Services;
using QuickPane.UI;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Explorer
{
    /// <summary>
    /// The embedded sidebar for a single Explorer window. A WPF HwndSource is reparented as a child of
    /// the CabinetWClass window and placed below the toolbar, at the left edge. Explorer's content starts at its
    /// right edge (ExplorerContent).
    /// </summary>
    internal sealed class ExplorerWindow : IDisposable
    {
        private const int CollapsedPx = 36;
        private const int NoToolbarMs = 5000;

        private readonly IntPtr _cabinet;
        private readonly ExplorerContent _content;
        private HwndSource _host;
        private SidebarControl _sidebar;
        private int _width;
        private bool _collapsed;
        private bool _disposed;
        private bool _ready;              // false until the window is presented and its toolbar laid out
        private bool _inPass;
        private int _attachTick;          // tick recorded at attach, for the readiness grace fallback
        private int _logCount;

        public ExplorerWindow(IntPtr cabinet)
        {
            _cabinet = cabinet;
            _content = new ExplorerContent(cabinet);
            _width = ClampWidth(App.Settings != null ? App.Settings.Current.SidebarWidthPx : 220);
        }

        private int EffWidth() { return _collapsed ? CollapsedPx : _width; }

        public void ToggleCollapsed()
        {
            _collapsed = !_collapsed;
            _sidebar?.SetCollapsed(_collapsed);
            ApplyLayout();
        }

        /// <summary>True when hwnd is one of this window's content hosts, including a tab opened after
        /// attach.</summary>
        public bool IsContentHost(IntPtr hwnd) { return _content.IsHost(hwnd); }

        /// <summary>Put the keyboard in this window's pane, for the keyboard navigation shortcut. A
        /// collapsed strip opens first.</summary>
        public bool FocusPane()
        {
            if (_sidebar == null || !_ready) return false;
            if (_collapsed) ToggleCollapsed();
            return _sidebar.FocusPane();
        }

        public bool TryAttach()
        {
            if (_disposed || _host != null) return _host != null;
            if (!NM.IsWindow(_cabinet) || !_content.Find(_width)) return false; // children not ready yet, caller retries

            try
            {
                _sidebar = new SidebarControl { HostWindow = _cabinet };
                _sidebar.Attach(NavigateInThisWindow);
                _sidebar.TitleToggle = ToggleCollapsed;

                NM.RECT client;
                NM.GetClientRect(_cabinet, out client);
                _content.Look();
                int top = _content.MeasureTop(client);

                var p = new HwndSourceParameters("QuickPaneSidebar")
                {
                    ParentWindow = _cabinet,
                    WindowStyle = unchecked((int)(NM.WS_CHILD | NM.WS_CLIPSIBLINGS | NM.WS_CLIPCHILDREN)),
                    ExtendedWindowStyle = unchecked((int)(NM.WS_EX_NOACTIVATE | NM.WS_EX_NOPARENTNOTIFY)),
                    PositionX = 0,
                    PositionY = top,
                    Width = _width,
                    Height = Math.Max(0, client.Height - top)
                };
                _host = new HwndSource(p);
                _host.RootVisual = _sidebar;
                // Clear the child HWND to an opaque theme color, so even before the WPF visual tree
                // paints there is a solid strip. This both removes any see-through and acts as a
                // diagnostic: a blank colored strip would mean the HWND presents but the tree does not.
                _host.CompositionTarget.BackgroundColor = UiHelpers.PaneColor;

                // Created hidden. ApplyLayout reveals the strip only once the window is presented and its
                // toolbar has laid out, so it never flashes blank or sits over the toolbar during load.
                _attachTick = Environment.TickCount;
                ApplyLayout();

                if (App.Settings != null)
                {
                    App.Settings.Changed += OnSettingsChanged;
                    App.Settings.WidthChangedLive += OnSettingsChanged;
                }
                Log.Info("Attached sidebar to Explorer window " + _cabinet.ToString("X") + ".");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("TryAttach failed for " + _cabinet.ToString("X"), ex);
                SafeTeardownHost();
                return false;
            }
        }

        private void NavigateInThisWindow(string path)
        {
            App.Recents?.RecordNavigation(path);
            ExplorerNavigator.NavigateAsync(_cabinet, path); // never block the input-attached UI thread
        }

        private void OnSettingsChanged(object sender, EventArgs e)
        {
            int w = ClampWidth(App.Settings.Current.SidebarWidthPx);
            if (w == _width) return;
            _width = w;
            ApplyLayout();
        }

        /// <summary>Place the sidebar, and have the content start next to it. Called on attach and on every event
        /// that can change the layout.</summary>
        public void ApplyLayout()
        {
            // Placing the sidebar can bring in the next event before it returns. The event or sweep after that
            // one catches up.
            if (_inPass) return;
            _inPass = true;
            try { ApplyLayoutPass(); }
            finally { _inPass = false; }
        }

        private void ApplyLayoutPass()
        {
            NM.RECT client;
            if (_host == null || !NM.IsWindow(_cabinet) || !_content.Look()) return;
            if (!NM.GetClientRect(_cabinet, out client)) return;
            int width = EffWidth();
            if (client.Width <= width + 40 || client.Height <= 0) return; // too small to split sanely

            int top = _content.MeasureTop(client), height = client.Height - top;

            // Hold everything until the window is actually presented and its toolbar has laid out.
            // Attaching mid-load measured the content's top as 0, which placed the strip over the toolbar and
            // shifted the content away while the strip's own window was still hidden, leaving the blank
            // gap on the left. Require the cabinet visible and a real content top, with a time fallback
            // so a window that never reports a toolbar still attaches.
            if (!_ready)
            {
                if (!NM.IsWindowVisible(_cabinet)) return;
                if (top <= 0 && Environment.TickCount - _attachTick < NoToolbarMs) return;
                _ready = true;
                // Place the strip before revealing it, so it never flashes at its creation spot.
                NM.SetWindowPos(_host.Handle, NM.HWND_TOP, 0, top, width, Math.Max(0, height), NM.SWP_NOACTIVATE);
                NM.ShowWindow(_host.Handle, NM.SW_SHOWNA);
                _content.Place(width, top);
                _content.Hold(); // Explorer is still settling the new window
            }

            // The content first. The sidebar draws itself during its own move, and the next step of a drag comes
            // sooner than that.
            bool contentOff = _content.Place(width, top);
            bool paneOff = !_content.IsAt(_host.Handle, 0, top, width, height);
            if (!paneOff && !contentOff) return;

            if (_logCount < 3)
            {
                _logCount++;
                Log.Info("ApplyLayout cabinet=" + _cabinet.ToString("X") + " client=" + client.Width + "x" + client.Height + " contentTop=" + top +
                         " sidebar=" + width + "x" + height + " content=" + (client.Width - width) + "x" + height);
            }

            // The sidebar goes to the top of the z-order, above Explorer's content.
            if (paneOff)
                NM.SetWindowPos(_host.Handle, NM.HWND_TOP, 0, top, width, height, NM.SWP_NOACTIVATE | NM.SWP_DEFERERASE);
        }

        /// <summary>Keep the content next to the sidebar for a moment, while Explorer rearranges the window.</summary>
        public void Hold()
        {
            if (_ready && !_disposed) _content.Hold();
        }

        /// <summary>A drag of the window or of one of its borders started or ended.</summary>
        public void Dragged(bool started)
        {
            if (_ready && !_disposed) _content.Dragged(started);
        }

        /// <summary>The pointer moved to this point of the screen.</summary>
        public void Pointed(NM.POINT at)
        {
            if (_ready && !_disposed) _content.Pointed(WindowPlace.IsOnSizingEdge(_cabinet, at));
        }

        private static int ClampWidth(int w)
        {
            if (w < 160) return 160;
            if (w > 400) return 400;
            return w;
        }

        // ---- teardown --------------------------------------------------------

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (App.Settings != null)
            {
                App.Settings.Changed -= OnSettingsChanged;
                App.Settings.WidthChangedLive -= OnSettingsChanged;
            }

            _content.End();
            SafeTeardownHost();
        }

        private void SafeTeardownHost()
        {
            try { _sidebar?.Detach(); } catch (Exception ex) { Log.Error("sidebar detach", ex); }
            try { _host?.Dispose(); } catch (Exception ex) { Log.Error("host dispose", ex); }
            _host = null;
            _sidebar = null;
        }

        /// <summary>For the exit path: wait until Explorer has its content back at full width, up to a
        /// limit.</summary>
        public void WaitForRelease(int ms) { _content.WaitForEnd(ms); }
    }
}
