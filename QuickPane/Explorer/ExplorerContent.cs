// ExplorerContent.cs
// Purpose: keeps the content of 1 Explorer window next to the sidebar, and gives it the whole window back at the end.
// Reason: Explorer fills its window with content again after every new size, activation and new tab.
// Defines: ExplorerContent.
// Origin: the Windows 11 tab handling is ported from jprisant's fork, commits 8842577 and 05ef6f3 (MIT, see NOTICE.md).
// Doc: docs/notes/QuickPane/Explorer/ExplorerContent.cs.md
using System;
using System.Collections.Generic;
using QuickPane.Interop;
using QuickPane.Services;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Explorer
{
    /// <summary>
    /// The content can be next to the sidebar in 2 ways, and looks the same in both:
    ///
    /// Moved: each content host (1 ShellTabWindowClass per tab on Windows 11) starts at the sidebar's right edge.
    /// This lasts through every folder change, and Explorer ends it with the next new size of the window.
    ///
    /// Reserved: the host fills the window, and Explorer keeps the sidebar's space free inside it
    /// (ExplorerBorder). This lasts through every new size, and Explorer ends it with the next folder change.
    ///
    /// The content is moved, except while the pointer is on a sizing edge of the window and while a border is
    /// dragged. The space is reserved for that time, and Explorer places the content next to the sidebar by itself
    /// in every step. The switch is made when the pointer arrives on the edge. Explorer's first step comes a few
    /// milliseconds after the button goes down, and a switch started by the drag itself is still running then.
    ///
    /// Each call to Explorer's windows waits for Explorer, which can be busy for seconds with a slow folder. These
    /// calls run on the window's own WindowWorker thread, the mover. The public methods are for the UI thread.
    /// </summary>
    internal sealed class ExplorerContent
    {
        public const string TabClass = "ShellTabWindowClass";
        private const int HoldMs = 250;
        private const int SlowMs = 250;

        private readonly IntPtr _cabinet;
        private readonly WindowWorker _mover;
        private readonly List<IntPtr> _hosts = new List<IntPtr>(4); // of the last Look, for the UI thread

        // Written on the UI thread and read by the mover.
        private volatile int _width;      // the sidebar's width, or 0 before the first Place
        private volatile int _top;
        private volatile bool _ended;
        private volatile bool _dragged;   // the window is being moved or sized
        private volatile bool _armed;     // the pointer is on a sizing edge of the window
        private NM.POINT _grabbedAt;      // where the pointer was when the drag started

        // Written by the mover.
        private volatile int _reserved;   // the width Explorer was last asked to reserve, or 0
        private ExplorerBorder _border;
        private bool _reserving;          // the tabs were switched to reserved space
        private bool _dragChecked;        // the start of the present drag was looked at
        private bool _dragOnBorder;       // the present drag sizes the window

        public ExplorerContent(IntPtr cabinet)
        {
            _cabinet = cabinet;
            _mover = new WindowWorker("QuickPane Explorer window " + cabinet.ToString("X"), Work, GiveBack, FindBrowsers);
        }

        /// <summary>Find the window's content for the first time. False while Explorer has not created it. The
        /// toolbars come before it, and none of them stands in for it.</summary>
        public bool Find(int sidebarWidth)
        {
            var host = NextHost(IntPtr.Zero);
            if (host == IntPtr.Zero) return false;
            // A session that crashed during a drag leaves the space reserved.
            if (Near(LeftInTab(host), sidebarWidth)) _reserved = sidebarWidth;
            return true;
        }

        /// <summary>True when hwnd is one of this window's content hosts, including a tab opened later. The watcher
        /// calls this only for children of this cabinet, and the class lookup is not run for location events from
        /// other windows.</summary>
        public bool IsHost(IntPtr hwnd)
        {
            return hwnd != IntPtr.Zero && NM.GetParent(hwnd) == _cabinet && NM.ClassOf(hwnd) == TabClass;
        }

        /// <summary>Read which content hosts there are, for the calls that follow. False when there is none.</summary>
        public bool Look()
        {
            _hosts.Clear();
            for (var c = NextHost(IntPtr.Zero); c != IntPtr.Zero; c = NextHost(c)) _hosts.Add(c);
            return _hosts.Count > 0;
        }

        /// <summary>Top of the content in client coordinates (below the toolbar or ribbon), shared by every tab.
        /// The largest reading is used. A tab Explorer is still creating can be at the client's top edge for a
        /// moment, and using a 0 read from it would place the pane and every tab over the toolbar.</summary>
        public int MeasureTop(NM.RECT client)
        {
            int best = 0;
            foreach (var c in _hosts)
            {
                NM.RECT r;
                if (!PlaceOf(c, out r) || r.Width <= 0 || r.Height <= 0) continue;
                if (r.Top >= 0 && r.Top < client.Height && r.Top > best) best = r.Top;
            }
            return best;
        }

        /// <summary>Have the content start here. True when it was somewhere else. Content that is placed already is left
        /// alone: each move raises a location event, and moving it again on that event would never end.</summary>
        public bool Place(int width, int top)
        {
            _width = width;
            _top = top;
            bool off = false;
            foreach (var c in _hosts) off |= NeedsMove(c);
            if (off && _dragged) _mover.Hold(HoldMs); // the next step of a drag comes soon
            else if (off) _mover.Ask();
            return off;
        }

        /// <summary>Keep the content at its place for a moment, every few milliseconds. Explorer fills the window
        /// with it when a window opens, is activated or gets a new tab, and the correction is made before the
        /// screen shows it.</summary>
        public void Hold()
        {
            if (_width > 0) _mover.Hold(HoldMs);
        }

        /// <summary>A drag of the window or of one of its borders started or ended.</summary>
        public void Dragged(bool started)
        {
            if (_width == 0) return;
            if (started) NM.GetCursorPos(out _grabbedAt);
            _dragged = started;
            _mover.Ask();
        }

        /// <summary>The pointer moved onto a sizing edge of the window, or off it.</summary>
        public void Pointed(bool onEdge)
        {
            if (_width == 0 || onEdge == _armed) return;
            _armed = onEdge;
            _mover.Ask();
        }

        /// <summary>Give the content the whole window back, and stop.</summary>
        public void End()
        {
            _ended = true;
            _mover.End();
        }

        /// <summary>Wait until the content is back, up to a limit.</summary>
        public void WaitForEnd(int ms) { _mover.WaitForEnd(ms); }

        // ---- the mover thread --------------------------------------------------

        private void Work()
        {
            if (_ended || _width == 0) return;
            bool reserve = _armed;
            if (_dragged)
            {
                // A drag that started away from the edge band: the pointer got there faster than its event, or the
                // window is moved.
                if (!_dragChecked)
                {
                    _dragChecked = true;
                    _dragOnBorder = _armed || WindowPlace.IsOnBorder(_cabinet, _grabbedAt);
                }
                reserve |= _dragOnBorder;
            }
            else _dragChecked = false;
            if (reserve != _reserving)
            {
                _reserving = reserve;
                SwitchTabs(reserve);
            }

            for (var c = NextHost(IntPtr.Zero); c != IntPtr.Zero; c = NextHost(c))
            {
                if (!NeedsMove(c)) continue;
                int from = Environment.TickCount;
                // A drag that was faster than the switch, one with the keyboard, or a maximized window dragged down.
                if (!_reserving || !Reserve(c)) Put(c, _width - ReservedIn(c));
                int took = Environment.TickCount - from;
                if (took > SlowMs) Log.Info("Explorer window " + _cabinet.ToString("X") + " took " + took + " ms to move its content.");
            }
        }

        // The browser objects are at hand for the first drag then.
        private void FindBrowsers()
        {
            if (!_ended && _border == null) _border = new ExplorerBorder(_cabinet);
        }

        private void SwitchTabs(bool reserve)
        {
            var tabs = new List<IntPtr>();
            for (var c = NextHost(IntPtr.Zero); c != IntPtr.Zero; c = NextHost(c))
                if (IsShown(c) && ReservedIn(c) > 0 != reserve) tabs.Add(c);
            if (tabs.Count == 0) return;
            if (_border == null || !tabs.TrueForAll(_border.Knows))
            {
                if (_border != null) _border.Dispose();
                _border = new ExplorerBorder(_cabinet);
            }
            foreach (var tab in tabs) if (_border.Knows(tab)) Switch(tab, reserve);
        }

        // Both ways show the content at the same place, and going from one to the other takes 2 steps. Explorer's
        // drawing is held in between, and nothing moves on the screen.
        private void Switch(IntPtr tab, bool reserve)
        {
            NM.SendMessage(tab, NM.WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            try
            {
                if (reserve)
                {
                    Put(tab, 0);
                    if (!Reserve(tab)) Put(tab, _width);
                }
                else
                {
                    _border.Reserve(tab, 0);
                    Put(tab, _width);
                }
            }
            finally
            {
                NM.SendMessage(tab, NM.WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
                NM.RedrawWindow(tab, IntPtr.Zero, IntPtr.Zero,
                    NM.RDW_INVALIDATE | NM.RDW_ERASE | NM.RDW_FRAME | NM.RDW_ALLCHILDREN);
            }
        }

        // Have Explorer keep the sidebar's space free in a tab that fills the window. False when the content does not
        // start there after that.
        private bool Reserve(IntPtr tab)
        {
            NM.RECT r;
            int width = _width;
            if (_border == null || !_border.Reserve(tab, width)) return false;
            if (Near(LeftInTab(tab), width))
            {
                _reserved = width;
                return PlaceOf(tab, out r) && Near(r.Left, 0);
            }
            _border.GiveUp(tab);
            return false;
        }

        private void Put(IntPtr host, int x)
        {
            NM.RECT client;
            if (!NM.GetClientRect(_cabinet, out client)) return;
            NM.SetWindowPos(host, IntPtr.Zero, x, _top, client.Width - x, client.Height - _top,
                NM.SWP_NOZORDER | NM.SWP_NOACTIVATE | NM.SWP_DEFERERASE);
        }

        // As the last thing the mover does. The window looks as it did before the pane.
        private void GiveBack()
        {
            if (_width > 0 && NM.IsWindow(_cabinet))
                for (var c = NextHost(IntPtr.Zero); c != IntPtr.Zero; c = NextHost(c))
                {
                    if (ReservedIn(c) > 0)
                    {
                        if (_border == null || !_border.Knows(c)) { if (_border != null) _border.Dispose(); _border = new ExplorerBorder(_cabinet); }
                        _border.Reserve(c, 0);
                    }
                    Put(c, 0);
                }
            if (_border != null) _border.Dispose();
        }

        // ---- places, on both threads --------------------------------------------

        /// <summary>True if a window in the cabinet is at (x,y,cx,cy) in client coordinates, within a 2px slop.</summary>
        public bool IsAt(IntPtr hwnd, int x, int y, int cx, int cy)
        {
            NM.RECT r;
            return PlaceOf(hwnd, out r) && Near(r.Left, x) && Near(r.Top, y) && Near(r.Width, cx) && Near(r.Height, cy);
        }

        // True when the content in a host does not fill the space right of the sidebar. A tab Explorer has not sized
        // yet is skipped. Its first layout raises a location event, and it is looked at again then.
        private bool NeedsMove(IntPtr host)
        {
            NM.RECT r, client;
            if (!PlaceOf(host, out r) || r.Width <= 0 || r.Height <= 0) return false;
            int reserved = ReservedIn(host);
            if (!Near(r.Left + reserved, _width)) return true;
            if (_dragged && reserved > 0) return false; // Explorer sizes the tab itself in every step
            return NM.GetClientRect(_cabinet, out client) &&
                !(Near(r.Right, client.Width) && Near(r.Top, _top) && Near(r.Bottom, client.Height));
        }

        // The space Explorer keeps free for the sidebar in a tab at this moment.
        private int ReservedIn(IntPtr host)
        {
            int reserved = _reserved;
            return reserved > 0 && Near(LeftInTab(host), reserved) ? reserved : 0;
        }

        // Where the content starts in a tab, counted from the tab's left edge. The content is its largest window.
        private int LeftInTab(IntPtr host)
        {
            NM.RECT tab, r;
            if (!PlaceOf(host, out tab)) return 0;
            long largest = 0;
            int left = tab.Left;
            for (var c = NM.FindWindowEx(host, IntPtr.Zero, null, null); c != IntPtr.Zero; c = NM.FindWindowEx(host, c, null, null))
            {
                if (!IsShown(c) || !PlaceOf(c, out r)) continue;
                long area = (long)r.Width * r.Height;
                if (area <= largest) continue;
                largest = area;
                left = r.Left;
            }
            return Math.Max(0, left - tab.Left);
        }

        // Its own setting. IsWindowVisible is false for everything in a tab whose drawing is held.
        private static bool IsShown(IntPtr hwnd) { return (NM.GetWindowLongPtr(hwnd, NM.GWL_STYLE).ToInt64() & NM.WS_VISIBLE) != 0; }

        private bool PlaceOf(IntPtr hwnd, out NM.RECT place) { return WindowPlace.In(_cabinet, hwnd, out place); }

        private static bool Near(int a, int b) { return Math.Abs(a - b) <= 2; }

        /// <summary>
        /// Walk the content hosts: IntPtr.Zero for the first, then the previous host. A folder window has its
        /// content in a ShellTabWindowClass child, on every Windows version .NET 4.8 runs on. Windows 11 gives every
        /// Explorer tab its own ShellTabWindowClass child, all visible, with the active tab on top. Shifting only
        /// the one found at attach left every other tab at full width, over or under the pane (lso2/QuickPane#3).
        /// Tabs open and close during the window's lifetime, and the walk runs live on every pass. FindWindowEx
        /// allocates nothing, and the mover walks every few milliseconds during a hold. A tab closed mid-walk ends
        /// the walk early, and every tab is placed on the next pass.
        /// </summary>
        private IntPtr NextHost(IntPtr after) { return NM.FindWindowEx(_cabinet, after, TabClass, null); }
    }
}
