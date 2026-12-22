// ExplorerWatcher.cs
// Purpose: finds Explorer folder windows, attaches an embedded pane to each (inside mode), and reapplies the layout on window events.
// Reason: out-of-process WinEvent hooks run no code inside explorer.exe.
// Defines: ExplorerWatcher.
// Origin: the Windows 11 tab events are ported from jprisant's fork, commit 8842577 (MIT, see NOTICE.md).
// Doc: docs/notes/QuickPane/Explorer/ExplorerWatcher.cs.md
using System;
using System.Collections.Generic;
using System.Windows.Threading;
using QuickPane.Interop;
using QuickPane.Services;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Explorer
{
    /// <summary>
    /// Watches the desktop for Explorer folder windows and embeds a sidebar in each. Uses two
    /// out-of-process WinEvent hooks: one for create/destroy/show, one for location changes. No code
    /// runs inside explorer.exe, so a fault in QuickPane can never bring Explorer down.
    /// </summary>
    internal sealed class ExplorerWatcher : IDisposable
    {
        private readonly Dictionary<IntPtr, ExplorerWindow> _windows = new Dictionary<IntPtr, ExplorerWindow>();
        private readonly Dictionary<IntPtr, int> _pending = new Dictionary<IntPtr, int>();

        private WinEventHook _lifecycleHook;   // CREATE / DESTROY / SHOW
        private WinEventHook _locationHook;     // LOCATIONCHANGE
        private WinEventHook _foregroundHook;   // SYSTEM_FOREGROUND
        private WinEventHook _dragHook;         // SYSTEM_MOVESIZESTART / MOVESIZEEND
        private DispatcherTimer _retryTimer;
        private DispatcherTimer _sweepTimer;

        private bool _attaching;

        private const int ExitWaitMs = 1000;

        public void Start()
        {
            _lifecycleHook = new WinEventHook(NM.EVENT_OBJECT_CREATE, NM.EVENT_OBJECT_SHOW);
            _lifecycleHook.Event += OnLifecycleEvent;
            _lifecycleHook.Install();

            _locationHook = new WinEventHook(NM.EVENT_OBJECT_LOCATIONCHANGE, NM.EVENT_OBJECT_LOCATIONCHANGE);
            _locationHook.Event += OnLocationEvent;
            _locationHook.Install();

            // Reapply the split the moment a window is activated, because Explorer recomputes its
            // layout to full width on activation, which is the remaining source of the focus flash.
            _foregroundHook = new WinEventHook(NM.EVENT_SYSTEM_FOREGROUND, NM.EVENT_SYSTEM_FOREGROUND);
            _foregroundHook.Event += OnForegroundEvent;
            _foregroundHook.Install();

            _dragHook = new WinEventHook(NM.EVENT_SYSTEM_MOVESIZESTART, NM.EVENT_SYSTEM_MOVESIZEEND);
            _dragHook.Event += OnDragEvent;
            _dragHook.Install();

            // Normal priority. A timer of the default priority waits for as long as the mouse keeps moving.
            _retryTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(120) };
            _retryTimer.Tick += (s, e) => AttachPending();

            // Safety net: events can be missed, so sweep open Explorer windows once a second.
            _sweepTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(1000) };
            _sweepTimer.Tick += (s, e) => Rescan();
            _sweepTimer.Start();

            Rescan();

            Log.Info("ExplorerWatcher started. lifecycleHook=" + (_lifecycleHook != null) + " locationHook=" + (_locationHook != null));
        }

        // ---- window lifecycle ------------------------------------------------

        private void OnLifecycleEvent(uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread)
        {
            if (idObject != NM.OBJID_WINDOW || idChild != 0 || hwnd == IntPtr.Zero) return;

            if (eventType == NM.EVENT_OBJECT_DESTROY)
            {
                if (_windows.TryGetValue(hwnd, out var win))
                {
                    _windows.Remove(hwnd);
                    win.Dispose();
                    Log.Info("Explorer window closed " + hwnd.ToString("X"));
                }
                _pending.Remove(hwnd);
                return;
            }

            // CREATE or SHOW
            // A new Windows 11 tab in a window already held. Explorer creates and activates a new tab at
            // full width. The layout is applied now and held for a moment while Explorer finishes creating the
            // tab.
            ExplorerWindow owner;
            IntPtr parent = NM.GetParent(hwnd);
            if (parent != IntPtr.Zero && _windows.TryGetValue(parent, out owner) && owner.IsContentHost(hwnd))
            {
                owner.ApplyLayout();
                owner.Hold();
                return;
            }

            // A window that got its pane before it was shown. The pane appears with it.
            if (_windows.TryGetValue(hwnd, out owner))
            {
                owner.ApplyLayout();
                owner.Hold();
                return;
            }

            if (IsExplorerFolder(hwnd)) QueueAttach(hwnd);
            // The content of a window that waits for its pane.
            else if (_pending.ContainsKey(parent) && NM.ClassOf(hwnd) == ExplorerContent.TabClass) AttachPending();
        }

        private void OnLocationEvent(uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread)
        {
            if (idObject == NM.OBJID_CURSOR) { OnPointerMoved(); return; }
            if (idObject != NM.OBJID_WINDOW) return;

            if (_windows.TryGetValue(hwnd, out var win))
            {
                // Explorer moved or resized one of our tracked windows. Reapply the split.
                win.ApplyLayout();
                return;
            }

            // Explorer puts a content host back at full width when the window activates or resizes, and a
            // new Windows 11 tab starts at full width. The move is caught on the host itself and corrected
            // before the next sweep. Location events fire system-wide. The parent lookup is the first check,
            // and the class check runs only for children of a window held here.
            if (_windows.Count == 0) return;
            ExplorerWindow owner;
            IntPtr parent = NM.GetParent(hwnd);
            if (parent == IntPtr.Zero) return;
            if (_windows.TryGetValue(parent, out owner))
            {
                if (owner.IsContentHost(hwnd)) owner.ApplyLayout();
            }
            // The content inside a tab. A navigation takes back the space that a drag had Explorer reserve.
            else if (_windows.TryGetValue(NM.GetParent(parent), out owner) && owner.IsContentHost(parent)) owner.ApplyLayout();
        }

        // The location event of the pointer. A window gets ready for a drag of its border when the pointer arrives
        // on its sizing edge, before the button goes down. Nothing changes while the button is held: during a drag
        // the pointer runs ahead of the border, and a file dragged across a window is no reason to change it.
        // Explorer with tabs lays out the content too late for the first step of a drag. Each switch is a full layout of
        // the window, which takes seconds in Windows 10 Explorer, and its windows wait for the drag event.
        private void OnPointerMoved()
        {
            NM.POINT at;
            if (_windows.Count == 0 || PointerButton.IsDown() || !NM.GetCursorPos(out at)) return;
            foreach (var kv in _windows) if (ExplorerTabs.Has(kv.Key)) kv.Value.Pointed(at);
        }

        private void OnDragEvent(uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread)
        {
            ExplorerWindow win;
            if (idObject == NM.OBJID_WINDOW && _windows.TryGetValue(hwnd, out win)) win.Dragged(eventType == NM.EVENT_SYSTEM_MOVESIZESTART);
        }

        /// <summary>Move keyboard focus into the pane of the Explorer window in front, for the keyboard
        /// navigation shortcut. False when that window has no pane here.</summary>
        public bool FocusPaneFor(IntPtr window)
        {
            ExplorerWindow win;
            return window != IntPtr.Zero && _windows.TryGetValue(window, out win) && win.FocusPane();
        }

        private void OnForegroundEvent(uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread)
        {
            if (_windows.TryGetValue(hwnd, out var win)) { win.ApplyLayout(); win.Hold(); }
        }

        private static bool IsExplorerFolder(IntPtr hwnd)
        {
            if (!NM.IsWindow(hwnd)) return false;
            var cls = NM.ClassOf(hwnd);
            return cls == "CabinetWClass" || cls == "ExploreWClass";
        }

        private void QueueAttach(IntPtr hwnd)
        {
            if (!_pending.ContainsKey(hwnd)) _pending[hwnd] = 0;
            if (!_retryTimer.IsEnabled) _retryTimer.Start();
        }

        private static void DumpChildren(IntPtr hwnd)
        {
            try
            {
                Log.Info("Attach gave up on " + hwnd.ToString("X") + " class=" + NM.ClassOf(hwnd) + ". Direct children:");
                NM.EnumChildWindows(hwnd, (h, l) =>
                {
                    if (NM.GetParent(h) != hwnd) return true;
                    NM.RECT r;
                    NM.GetWindowRect(h, out r);
                    Log.Info("   child " + h.ToString("X") + " class='" + NM.ClassOf(h) + "' " +
                             r.Width + "x" + r.Height);
                    return true;
                }, IntPtr.Zero);
            }
            catch (Exception ex) { Log.Error("DumpChildren failed", ex); }
        }

        // Building a pane handles messages, and an event that comes in with them can ask for the same window again.
        private void AttachPending()
        {
            if (_attaching) return;
            _attaching = true;
            try { AttachEach(); }
            finally { _attaching = false; }
        }

        private void AttachEach()
        {
            if (_pending.Count == 0) { _retryTimer.Stop(); return; }

            var done = new List<IntPtr>();
            // Copy keys so we can mutate the dictionary while iterating.
            foreach (var hwnd in new List<IntPtr>(_pending.Keys))
            {
                if (!NM.IsWindow(hwnd)) { done.Add(hwnd); continue; }
                if (_windows.ContainsKey(hwnd)) { done.Add(hwnd); continue; }

                var win = new ExplorerWindow(hwnd);
                if (win.TryAttach())
                {
                    _windows[hwnd] = win;
                    done.Add(hwnd);
                }
                else
                {
                    int attempts = ++_pending[hwnd];
                    if (attempts > 12)
                    {
                        // Give up, but record the child window classes so we can see what the real
                        // content host is on this Windows build if ShellTabWindowClass was not found.
                        DumpChildren(hwnd);
                        done.Add(hwnd);
                        win.Dispose();
                    }
                }
            }

            foreach (var h in done) _pending.Remove(h);
            if (_pending.Count == 0) _retryTimer.Stop();
        }

        /// <summary>Re-sweep open Explorer windows. Reapplies layout to tracked ones, attaches new
        /// ones, and prunes windows whose DESTROY event was missed, so a lost event can no longer
        /// leak an ExplorerWindow (HwndSource + settings-event subscriptions) for the session.</summary>
        public void Rescan()
        {
            // Iterate a snapshot. ApplyLayout drives windows in explorer.exe, and a destroy event that
            // lands mid-pass removes an entry, so walking the live dictionary would throw partway
            // through and leave the remaining windows unlaid.
            List<IntPtr> dead = null;
            foreach (var kv in new List<KeyValuePair<IntPtr, ExplorerWindow>>(_windows))
            {
                if (NM.IsWindow(kv.Key)) kv.Value.ApplyLayout();
                else (dead ?? (dead = new List<IntPtr>())).Add(kv.Key);
            }
            if (dead != null)
            {
                foreach (var hwnd in dead)
                {
                    ExplorerWindow win;
                    if (!_windows.TryGetValue(hwnd, out win)) continue;
                    _windows.Remove(hwnd);
                    try { win.Dispose(); } catch (Exception ex) { Log.Error("prune dispose", ex); }
                    Log.Info("Explorer window pruned (missed destroy) " + hwnd.ToString("X"));
                }
            }

            NM.EnumWindows((hwnd, l) =>
            {
                if (NM.IsWindowVisible(hwnd) && IsExplorerFolder(hwnd) && !_windows.ContainsKey(hwnd))
                    QueueAttach(hwnd);
                return true;
            }, IntPtr.Zero);
        }

        // ---- teardown --------------------------------------------------------

        public void Dispose()
        {
            try { _retryTimer?.Stop(); } catch { }
            try { _sweepTimer?.Stop(); } catch { }

            foreach (var win in _windows.Values)
            {
                try { win.Dispose(); } catch (Exception ex) { Log.Error("window dispose", ex); }
            }
            var waited = System.Diagnostics.Stopwatch.StartNew();
            foreach (var win in _windows.Values) win.WaitForRelease(ExitWaitMs - (int)waited.ElapsedMilliseconds);
            _windows.Clear();
            _pending.Clear();

            try { _lifecycleHook?.Dispose(); } catch { }
            try { _locationHook?.Dispose(); } catch { }
            try { _foregroundHook?.Dispose(); } catch { }
            try { _dragHook?.Dispose(); } catch { }
        }
    }
}
