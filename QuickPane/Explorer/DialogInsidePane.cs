// DialogInsidePane.cs
// Purpose: the pane inside a Save or Open dialog: a WPF host window in the strip that DialogLayout clears.
// Reason: building the pane needs the UI thread, and moving the dialog's controls must not run on it.
// Defines: DialogInsidePane.
// Doc: docs/notes/QuickPane/Explorer/DialogInsidePane.cs.md
using System;
using System.Windows.Interop;
using QuickPane.Interop;
using QuickPane.Services;
using QuickPane.UI;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Explorer
{
    /// <summary>
    /// The pane is built while DialogLayout makes room on another thread, and it is shown once both are done.
    /// Nothing here waits for the dialog. It can be busy for seconds while its app opens or saves a file.
    /// </summary>
    internal sealed class DialogInsidePane : IDisposable
    {
        private readonly IntPtr _dialog;
        private readonly DialogLayout _layout;
        private HwndSource _host;
        private SidebarControl _sidebar;
        private readonly System.Diagnostics.Stopwatch _sinceFound = System.Diagnostics.Stopwatch.StartNew();
        private long _builtMs;
        private int _seenW, _seenH;
        private bool _shown, _disposed;

        /// <summary>Raised on the UI thread when the pane cannot stay inside. Says why, worded to follow "the
        /// {app} dialog", and whether the app itself kept putting its controls back.</summary>
        public event Action<string, bool> GaveUp;

        /// <summary>The hosted pane window, for moving keyboard focus into it.</summary>
        public IntPtr PaneHandle { get { return _host != null ? _host.Handle : IntPtr.Zero; } }

        public SidebarControl Sidebar { get { return _sidebar; } }

        /// <param name="before">The pane that was taken out of the same dialog when it was hidden, or null.</param>
        public DialogInsidePane(IntPtr dialog, Action<string> navigate, string hostApp, DialogInsidePane before)
        {
            _dialog = dialog;
            _layout = new DialogLayout(dialog, PaneWidth(), ShowInStrip, RaiseGaveUp, before == null ? null : before._layout);
            _layout.Check();
            App.Settings.Changed += OnWidth;
            App.Settings.WidthChangedLive += OnWidth;

            // A termination that never reaches a managed handler still leaves this in the heartbeat.
            Log.Activity("attaching inside pane to the " + hostApp + " dialog " + dialog.ToString("X"));
            try
            {
                _sidebar = new SidebarControl { HostApp = hostApp };   // set before Attach, which builds the sections
                _sidebar.Attach(navigate);
                CreateHost();
            }
            catch { Dispose(); throw; }
            _builtMs = _sinceFound.ElapsedMilliseconds;
            Log.Activity("idle");
        }

        private static int PaneWidth() { return Math.Max(160, Math.Min(400, App.Settings.Current.SidebarWidthPx)); }

        private void OnWidth(object sender, EventArgs e) { _layout.SetWidth(PaneWidth()); }

        private void CreateHost()
        {
            NM.RECT client;
            NM.GetClientRect(_dialog, out client); // the pane is laid out once, at its final height
            _host = new HwndSource(new HwndSourceParameters("QuickPaneSidebar")
            {
                ParentWindow = _dialog,
                WindowStyle = unchecked((int)(NM.WS_CHILD | NM.WS_CLIPSIBLINGS | NM.WS_CLIPCHILDREN)),
                ExtendedWindowStyle = unchecked((int)(NM.WS_EX_NOACTIVATE | NM.WS_EX_NOPARENTNOTIFY)),
                PositionX = 0,
                PositionY = 0,
                Width = PaneWidth(),
                Height = Math.Max(1, client.Height)
            });
            // HwndSource swallows a failed CreateWindowEx and disposes itself. Assigning RootVisual to it throws.
            if (_host.IsDisposed || _host.Handle == IntPtr.Zero)
            {
                _host = null;
                if (NM.IsWindow(_dialog)) WorkQueue.PostUI(() => RaiseGaveUp("does not accept a pane inside", false));
                return;
            }
            _host.RootVisual = _sidebar;
            _host.CompositionTarget.BackgroundColor = UiHelpers.PaneColor;
        }

        private void ShowInStrip(int width, int height)
        {
            if (_disposed || _host == null) return;
            long clearMs = _sinceFound.ElapsedMilliseconds;
            if (width > 0) NM.SetWindowPos(_host.Handle, NM.HWND_TOP, 0, 0, width, height, NM.SWP_NOACTIVATE);
            NM.ShowWindow(_host.Handle, width > 0 ? NM.SW_SHOWNA : NM.SW_HIDE);
            if (_shown || width == 0) return;
            _shown = true;
            Log.Info("dialog " + _dialog.ToString("X") + ": pane built after " + _builtMs + " ms, strip clear after " + clearMs +
                " ms, pane shown after " + _sinceFound.ElapsedMilliseconds + " ms.");
        }

        private void RaiseGaveUp(string why, bool appFought)
        {
            var h = GaveUp;
            if (!_disposed && h != null) h(why, appFought);
        }

        /// <summary>A control of the dialog moved, or it is time for another look.</summary>
        public void Check() { _layout.Check(); }

        /// <summary>A person took hold of the dialog, by its title bar or by one of its borders, or let go of
        /// it.</summary>
        public void Dragged(bool started) { _layout.Dragged(started); }

        /// <summary>The pointer moved onto a sizing edge of the dialog, or off it.</summary>
        public void Pointed(bool onEdge) { _layout.Pointed(onEdge); }

        /// <summary>The button that shows and hides the folders went down or up.</summary>
        public void FoldPressed(bool down) { _layout.FoldPressed(down); }

        /// <summary>The dialog itself moved. Only a new size changes anything inside it.</summary>
        public void DialogMoved()
        {
            NM.RECT client;
            if (!NM.GetClientRect(_dialog, out client) || (client.Width == _seenW && client.Height == _seenH)) return;
            _seenW = client.Width;
            _seenH = client.Height;
            _layout.Check();
        }

        /// <summary>Take the pane out. The dialog gets its strip back in the background, when it still
        /// exists.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            App.Settings.Changed -= OnWidth;
            App.Settings.WidthChangedLive -= OnWidth;
            _layout.Release();
            try { if (_sidebar != null) _sidebar.Detach(); } catch (Exception ex) { Log.Error("sidebar detach", ex); }
            try { if (_host != null) _host.Dispose(); } catch (Exception ex) { Log.Error("dialog pane host dispose", ex); }
            _host = null;
            _sidebar = null;
        }

        /// <summary>For the exit path: wait until the dialog has its strip back, up to a limit.</summary>
        public void WaitForRelease(int ms) { _layout.WaitForRelease(ms); }
    }
}
