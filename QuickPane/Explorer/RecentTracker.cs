// RecentTracker.cs
// Purpose: notices which folder and which program is in front, for the Recent and Recent Apps lists.
// Reason: the lists reflect real use, and not only what was opened through the pane.
// Defines: RecentTracker.
// Doc: docs/notes/QuickPane/Explorer/RecentTracker.cs.md
using System;
using System.Windows.Threading;
using QuickPane.Interop;
using QuickPane.Services;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Explorer
{
    /// <summary>
    /// Records the folder of whatever Explorer window the user is browsing, so Recent reflects real
    /// usage and not only folders opened through QuickPane. It reacts to window activation and runs a
    /// slow safety poll. There is deliberately no NAMECHANGE hook: that event fires for nearly every
    /// control text change on the desktop, and answering each one with a cross-process Shell COM
    /// enumeration stalled the input queue the UI thread shares with Explorer. The COM query runs on the
    /// recents thread.
    /// </summary>
    internal sealed class RecentTracker : IDisposable
    {
        private WinEventHook _fg;
        private DispatcherTimer _poll;
        private volatile bool _busy;    // one COM query in flight at a time
        private IntPtr _lastHwnd;
        private string _lastPath;

        // The window and title of the last query. Answering one takes Explorer about 6 ms. Its title changes with
        // the folder, and the query is repeated less often while the title stays the same: the next folder
        // can have the name of the one before it.
        private const int SameTitleMs = 10000;
        private IntPtr _askedHwnd;
        private string _askedTitle;
        private int _askedAt;

        public void Start()
        {
            _fg = new WinEventHook(NM.EVENT_SYSTEM_FOREGROUND, NM.EVENT_SYSTEM_FOREGROUND);
            _fg.Event += OnEvt; _fg.Install();

            // In-window navigations do not change the foreground window, so a light poll of the
            // foreground Explorer window catches those. RecordNavigation already skips repeats.
            _poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
            _poll.Tick += (s, e) => Track(NM.GetForegroundWindow());
            _poll.Start();

            Track(NM.GetForegroundWindow()); // record whatever is already in front
        }

        private void OnEvt(uint evt, IntPtr hwnd, int idObject, int idChild, uint thread)
        {
            if (idObject != NM.OBJID_WINDOW || idChild != 0 || hwnd == IntPtr.Zero) return;
            NoteApp(hwnd);
            Track(hwnd);
        }

        // Which program was just switched to. Reading the path is a pair of handle calls. Whether it belongs
        // on the list is decided on a background thread.
        private void NoteApp(IntPtr hwnd)
        {
            if (App.RecentApps == null) return;
            if (hwnd == _lastAppHwnd) return;
            _lastAppHwnd = hwnd;
            var exe = NM.ExePathOf(hwnd);
            if (!string.IsNullOrEmpty(exe)) App.RecentApps.RecordRunning(exe);
        }

        private IntPtr _lastAppHwnd;

        private void Track(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || _busy) return;
            var c = NM.ClassOf(hwnd);
            if (c != "CabinetWClass" && c != "ExploreWClass") return;

            var title = NM.TextOf(hwnd);
            int now = Environment.TickCount;
            if (hwnd == _askedHwnd && title == _askedTitle && now - _askedAt < SameTitleMs) return;
            _askedHwnd = hwnd;
            _askedTitle = title;
            _askedAt = now;

            _busy = true;
            WorkQueue.PostRecents(() =>
            {
                try
                {
                    var path = ExplorerNavigator.GetCurrentPath(hwnd);
                    if (!string.IsNullOrEmpty(path) &&
                        !(hwnd == _lastHwnd && string.Equals(path, _lastPath, StringComparison.OrdinalIgnoreCase)))
                    {
                        _lastHwnd = hwnd;
                        _lastPath = path;
                        App.Recents?.RecordNavigation(path);
                    }
                }
                catch (Exception ex) { Log.Error("recent track", ex); }
                finally { _busy = false; }
            });
        }

        public void Dispose()
        {
            try { _poll?.Stop(); } catch { }
            try { _fg?.Dispose(); } catch { }
        }
    }
}
