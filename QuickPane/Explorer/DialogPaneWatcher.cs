// DialogPaneWatcher.cs
// Purpose: finds Save and Open dialogs and gives each one an inside or a beside pane, following the pane mode.
// Reason: file dialogs are windows of other apps and need detection separate from Explorer windows.
// Defines: DialogPaneWatcher.
// Doc: docs/notes/QuickPane/Explorer/DialogPaneWatcher.cs.md
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using QuickPane.Interop;
using QuickPane.Services;
using QuickPane.UI;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Explorer
{
    /// <summary>
    /// Attaches a QuickPane to file Open/Save common dialogs, honoring the same Pane Mode as real
    /// Explorer windows. Inside mode puts the pane into the dialog; Beside mode places a follower pane
    /// against the dialog's edge; Off attaches nothing. The dialog is driven through DialogNavigator,
    /// because the Explorer Shell automation does not reach it.
    /// </summary>
    internal sealed class DialogPaneWatcher : IDisposable
    {
        private readonly Dictionary<IntPtr, FollowerPane> _beside = new Dictionary<IntPtr, FollowerPane>();
        private readonly Dictionary<IntPtr, DialogInsidePane> _inside = new Dictionary<IntPtr, DialogInsidePane>();
        private WinEventHook _life, _loc, _fg, _press;
        private DispatcherTimer _sweep;
        private string _mode = "inside";

        // A dialog window can be shown before its controls exist, and a message box never gets the controls
        // of a file dialog. A window without them is looked at again after each of these waits.
        private static readonly int[] LookAgainMs = { 40, 80, 160, 320, 640, 1280, 2560 };
        private readonly HashSet<IntPtr> _looking = new HashSet<IntPtr>();       // another look is due
        private readonly HashSet<IntPtr> _notFileDialogs = new HashSet<IntPtr>(); // every look is done
        private int _dumpsLogged;
        private const int ExitWaitMs = 1000;

        private static readonly uint OwnPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

        // QuickPane's own pickers show the pins in their navigation pane (PickerPlaces). The window event
        // hooks skip this process, and a pane attached to one of its dialogs would get no move or size events.
        private static bool IsOwnDialog(IntPtr hwnd)
        {
            uint pid;
            NM.GetWindowThreadProcessId(hwnd, out pid);
            return pid != 0 && pid == OwnPid;
        }

        public void Start()
        {
            _mode = CurrentMode();

            // Through HIDE: an app can hide its dialog and work for a while before it destroys it.
            _life = new WinEventHook(NM.EVENT_OBJECT_CREATE, NM.EVENT_OBJECT_HIDE);
            _life.Event += OnLife; _life.Install();
            _loc = new WinEventHook(NM.EVENT_OBJECT_LOCATIONCHANGE, NM.EVENT_OBJECT_LOCATIONCHANGE);
            _loc.Event += OnLoc; _loc.Install();
            _fg = new WinEventHook(NM.EVENT_SYSTEM_FOREGROUND, NM.EVENT_SYSTEM_FOREGROUND);
            _fg.Event += OnFg; _fg.Install();
            _press = new WinEventHook(NM.EVENT_SYSTEM_CAPTURESTART, NM.EVENT_SYSTEM_MOVESIZEEND);
            _press.Event += OnPress; _press.Install();

            // The sweep catches a dialog whose events were missed and prunes closed ones. Render priority: a
            // Background timer only runs when nothing else is queued. Rescan is wrapped because an exception
            // that escapes a Tick tears the timer down for good.
            _sweep = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(1000)
            };
            _sweep.Tick += (s, e) =>
            {
                try { Rescan(); }
                catch (Exception ex) { Log.Error("dialog sweep", ex); }
            };
            _sweep.Start();

            if (App.Settings != null) App.Settings.Changed += OnSettings;

            Log.Info("DialogPaneWatcher started. mode=" + _mode);
            Rescan();
        }

        private static string CurrentMode()
        {
            string m = App.Settings != null ? (App.Settings.Current.Mode ?? "inside") : "inside";
            m = m.Trim().ToLowerInvariant();
            if (m != "beside" && m != "off") m = "inside";
            return m;
        }

        private void OnSettings(object sender, EventArgs e)
        {
            string m = CurrentMode();
            if (m == _mode) return; // width and other changes are handled by the panes themselves
            _mode = m;
            TeardownAll();          // the next sweep rebuilds every open dialog under the new mode
            Rescan();
        }

        // Handles that a pane is being built for. Building one pumps the message queue, and an event for the
        // same dialog can come in before the pane is in a dictionary.
        private readonly HashSet<IntPtr> _claiming = new HashSet<IntPtr>();

        // Panes taken out of a dialog that was hidden. Minimizing an app hides its dialog, and restoring the app
        // shows the same one again.
        private readonly Dictionary<IntPtr, DialogInsidePane> _takenOut = new Dictionary<IntPtr, DialogInsidePane>();

        private bool Attached(IntPtr hwnd)
        {
            return _beside.ContainsKey(hwnd) || _inside.ContainsKey(hwnd) || _claiming.Contains(hwnd);
        }

        // ---- window events ---------------------------------------------------

        private void OnLife(uint evt, IntPtr hwnd, int idObject, int idChild, uint thread)
        {
            if (idObject != NM.OBJID_WINDOW || idChild != 0) return;
            if (evt == NM.EVENT_OBJECT_SHOW) LookAt(hwnd);
            else if (evt == NM.EVENT_OBJECT_HIDE || evt == NM.EVENT_OBJECT_DESTROY)
            {
                _notFileDialogs.Remove(hwnd);
                Detach(hwnd);
                if (evt == NM.EVENT_OBJECT_DESTROY) _takenOut.Remove(hwnd);
            }
        }

        // Location events come in for every window of every app. All of these lookups are local.
        private void OnLoc(uint evt, IntPtr hwnd, int idObject, int idChild, uint thread)
        {
            if (idObject == NM.OBJID_CURSOR) { OnPointerMoved(); return; }
            if (idObject != NM.OBJID_WINDOW || (_inside.Count == 0 && _beside.Count == 0)) return;
            DialogInsidePane inside;
            FollowerPane beside;
            if (_inside.TryGetValue(hwnd, out inside)) inside.DialogMoved();
            else if (_beside.TryGetValue(hwnd, out beside)) PositionBeside(hwnd, beside);
            else if (_inside.TryGetValue(NM.GetParent(hwnd), out inside)) inside.Check(); // a control inside the dialog
        }

        // The location event of the pointer. A dialog holds its drawing when the pointer arrives on its sizing edge,
        // before a drag of that edge. Nothing changes while the button is held.
        private void OnPointerMoved()
        {
            NM.POINT at;
            if (_inside.Count == 0 || PointerButton.IsDown() || !NM.GetCursorPos(out at)) return;
            foreach (var kv in _inside) kv.Value.Pointed(WindowPlace.IsOnSizingEdge(kv.Key, at));
        }

        // The press on a border, or on the "Hide Folders" button, comes before the first new size of a dialog. That button is
        // the one toolbar that is directly in the dialog.
        private void OnPress(uint evt, IntPtr hwnd, int idObject, int idChild, uint thread)
        {
            DialogInsidePane inside;
            if (_inside.Count == 0) return;
            if (evt == NM.EVENT_SYSTEM_MOVESIZESTART || evt == NM.EVENT_SYSTEM_MOVESIZEEND)
            {
                if (_inside.TryGetValue(hwnd, out inside)) inside.Dragged(evt == NM.EVENT_SYSTEM_MOVESIZESTART);
            }
            else if (_inside.TryGetValue(NM.GetParent(hwnd), out inside) && NM.ClassOf(hwnd) == "ToolbarWindow32")
                inside.FoldPressed(evt == NM.EVENT_SYSTEM_CAPTURESTART);
        }

        // A dialog that got its controls only after the last look is looked at again when it comes to the front.
        private void OnFg(uint evt, IntPtr hwnd, int idObject, int idChild, uint thread)
        {
            if (idObject != NM.OBJID_WINDOW || idChild != 0) return;
            _notFileDialogs.Remove(hwnd);
            LookAt(hwnd);
        }

        // ---- finding file dialogs --------------------------------------------

        // A file dialog comes to the front while it is still hidden, and it takes the size it was closed at only after
        // that. Its show event comes once it has that size.
        private void LookAt(IntPtr hwnd)
        {
            if (_mode == "off" || hwnd == IntPtr.Zero || !NM.IsWindowVisible(hwnd) || NM.ClassOf(hwnd) != "#32770") return;
            if (Attached(hwnd) || _looking.Contains(hwnd) || IsOwnDialog(hwnd) || IsChild(hwnd)) return;
            Look(hwnd, 0);
        }

        // A page of a settings dialog has the class of a dialog as well.
        private static bool IsChild(IntPtr hwnd)
        {
            return (NM.GetWindowLongPtr(hwnd, NM.GWL_STYLE).ToInt64() & NM.WS_CHILD) != 0;
        }

        private void Look(IntPtr hwnd, int looks)
        {
            var kind = DialogNavigator.Classify(hwnd);
            if (kind != DialogNavigator.DialogKind.NotReady) { Attach(hwnd, kind); return; }
            if (looks == LookAgainMs.Length)
            {
                _notFileDialogs.Add(hwnd);
                // The controls of an unfamiliar picker go to the log, for the first few windows of a session.
                if (_dumpsLogged++ < 12)
                    Log.Info("dialog " + hwnd.ToString("X") + " of " + DialogNavigator.Owner(hwnd) + " is not a file dialog; children: " + DumpChildren(hwnd));
                return;
            }
            _looking.Add(hwnd);
            var wait = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(LookAgainMs[looks]) };
            wait.Tick += (s, e) =>
            {
                wait.Stop();
                _looking.Remove(hwnd);
                if (_mode != "off" && NM.IsWindowVisible(hwnd) && !Attached(hwnd)) Look(hwnd, looks + 1);
            };
            wait.Start();
        }

        // ---- attaching -------------------------------------------------------

        /// <summary>Why a dialog gets a beside pane, or null for an inside one.</summary>
        private string BesideReason(IntPtr hwnd, string owner, DialogNavigator.DialogKind kind)
        {
            if (_mode == "beside") return "pane mode is beside";
            // A pane inside it would turn all of QuickPane DPI-unaware. The beside pane is a window of its own.
            if (!DpiContext.IsSameAsOwn(hwnd)) return "the app scales for the screen another way than QuickPane";
            // comdlg32 lays these out itself, and they break when their controls are moved.
            if (kind == DialogNavigator.DialogKind.Classic) return "classic comdlg32 dialog";
            if (IsKnownHostile(owner)) return "Photoshop dialogs run their own layout";
            if (BesideApps.Contains(owner)) return "this app's dialogs put their controls back over the inside pane before";
            return null;
        }

        // Apps known to run their own dialog layout, which fights the inside pane.
        private static bool IsKnownHostile(string processName)
        {
            return processName.IndexOf("photoshop", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Navigation for a dialog's pane. It records the folder for Recent Apps and drives the
        /// dialog on the navigation thread, away from the input-attached UI thread.</summary>
        private static Action<string> DialogNav(IntPtr hwnd)
        {
            var ownerExe = NM.ExePathOf(hwnd);
            return p =>
            {
                App.RecentApps?.RecordDialog(ownerExe, p);
                WorkQueue.PostNavigation(() => DialogNavigator.Navigate(hwnd, p));
            };
        }

        private void Attach(IntPtr hwnd, DialogNavigator.DialogKind kind)
        {
            _claiming.Add(hwnd);
            try
            {
                var owner = DialogNavigator.Owner(hwnd);
                ActiveDialog.App = owner;
                var beside = BesideReason(hwnd, owner, kind);
                if (beside != null)
                {
                    // A beside pane where an inside one was expected looks the same as no pane at all, and
                    // the log line names the reason.
                    Log.Info("the " + owner + " dialog " + hwnd.ToString("X") + " gets a beside pane (" + beside + ").");
                    AttachBeside(hwnd, owner);
                    return;
                }
                DialogInsidePane before;
                _takenOut.TryGetValue(hwnd, out before);
                var pane = new DialogInsidePane(hwnd, DialogNav(hwnd), owner, before);
                pane.GaveUp += (why, appFought) => GoBeside(hwnd, owner, why, appFought);
                _inside[hwnd] = pane;
                Log.Info("the " + owner + " dialog " + hwnd.ToString("X") + " gets an inside pane.");
            }
            catch (Exception ex) { Log.Error("attach dialog pane", ex); }
            finally { _claiming.Remove(hwnd); }
        }

        private void AttachBeside(IntPtr hwnd, string owner)
        {
            var pane = new FollowerPane(hwnd, DialogNav(hwnd), owner);
            _beside[hwnd] = pane;
            PositionBeside(hwnd, pane);
        }

        // The inside pane cannot stay. An app that kept putting its controls back is remembered, and its next
        // dialogs open with a beside pane.
        private void GoBeside(IntPtr hwnd, string owner, string why, bool appFought)
        {
            if (!_inside.ContainsKey(hwnd)) return;
            Detach(hwnd);
            if (appFought) BesideApps.Add(owner);
            Log.Event("glitch", "the " + owner + " dialog " + hwnd.ToString("X") + " " + why + ". It has a beside pane now" +
                (appFought ? ", and later " + owner + " dialogs open with one." : "."));
            if (NM.IsWindow(hwnd)) AttachBeside(hwnd, owner);
        }

        /// <summary>Move keyboard focus into the pane attached to a dialog, if one is.
        ///
        /// A dialog belongs to another process, so its thread owns the input queue that decides where
        /// focus goes. Borrowing that queue for the length of the call is what lets SetFocus land on our
        /// own hosted window rather than being ignored.</summary>
        public bool FocusPaneFor(IntPtr dialog)
        {
            IntPtr paneHandle = IntPtr.Zero;
            SidebarControl sidebar = null;

            DialogInsidePane inside;
            if (_inside.TryGetValue(dialog, out inside)) { paneHandle = inside.PaneHandle; sidebar = inside.Sidebar; }
            else
            {
                FollowerPane beside;
                if (_beside.TryGetValue(dialog, out beside)) { paneHandle = beside.Handle; sidebar = beside.Sidebar; }
            }
            if (paneHandle == IntPtr.Zero) return false;

            uint pid;
            uint theirs = NM.GetWindowThreadProcessId(dialog, out pid);
            uint ours = NM.GetCurrentThreadId();
            bool attached = theirs != ours && NM.AttachThreadInput(ours, theirs, true);
            try
            {
                NM.SetFocus(paneHandle);
                if (sidebar != null) sidebar.FocusPane();
            }
            finally { if (attached) NM.AttachThreadInput(ours, theirs, false); }
            return true;
        }

        private void Detach(IntPtr hwnd)
        {
            FollowerPane beside;
            DialogInsidePane inside;
            if (_beside.TryGetValue(hwnd, out beside)) { _beside.Remove(hwnd); beside.Close(); }
            if (_inside.TryGetValue(hwnd, out inside)) { _inside.Remove(hwnd); inside.Dispose(); _takenOut[hwnd] = inside; }
            // With no dialog attached the per-app section goes back to listing every app.
            if (_beside.Count == 0 && _inside.Count == 0) ActiveDialog.App = null;
        }

        private void PositionBeside(IntPtr hwnd, FollowerPane pane)
        {
            if (!NM.IsWindow(hwnd) || !NM.IsWindowVisible(hwnd) || NM.IsIconic(hwnd)) { pane.Hide(); return; }
            NM.RECT r;
            if (NM.DwmGetWindowAttribute(hwnd, NM.DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf(typeof(NM.RECT))) != 0)
            {
                if (!NM.GetWindowRect(hwnd, out r)) return;
            }
            pane.PositionBeside(r, WidthPx(hwnd));
        }

        /// <summary>Pane width in device pixels, as the user set it. The setting is already measured on
        /// their own screen, so it is used as written; converting it by the monitor's scale inflated it
        /// and left the pane and the space made for it disagreeing about how wide it was.</summary>
        private static int WidthPx(IntPtr forWindow)
        {
            int w = App.Settings != null ? App.Settings.Current.SidebarWidthPx : 220;
            if (w < 160) w = 160; if (w > 400) w = 400;
            return w;
        }

        private void Rescan()
        {
            if (_mode != "off")
            {
                NM.EnumWindows((hwnd, l) =>
                {
                    if (NM.IsWindowVisible(hwnd) && !_notFileDialogs.Contains(hwnd)) LookAt(hwnd);
                    return true;
                }, IntPtr.Zero);
            }

            // Copies, because an event that comes in during the pass can remove an entry.
            _notFileDialogs.RemoveWhere(h => !NM.IsWindow(h));
            foreach (var hwnd in new List<IntPtr>(_takenOut.Keys)) if (!NM.IsWindow(hwnd)) _takenOut.Remove(hwnd);
            foreach (var hwnd in new List<IntPtr>(_inside.Keys)) if (!NM.IsWindow(hwnd)) Detach(hwnd);
            foreach (var hwnd in new List<IntPtr>(_beside.Keys)) if (!NM.IsWindow(hwnd)) Detach(hwnd);
            foreach (var kv in new List<KeyValuePair<IntPtr, FollowerPane>>(_beside)) PositionBeside(kv.Key, kv.Value);
            foreach (var pane in new List<DialogInsidePane>(_inside.Values)) pane.Check();
        }

        private static string DumpChildren(IntPtr root)
        {
            var sb = new StringBuilder();
            int count = 0;
            NM.EnumChildWindows(root, (h, l) =>
            {
                sb.Append(NM.ClassOf(h)).Append(" | ");
                return ++count < 80;
            }, IntPtr.Zero);
            return sb.ToString();
        }

        private void TeardownAll()
        {
            foreach (var hwnd in new List<IntPtr>(_inside.Keys)) Detach(hwnd);
            foreach (var hwnd in new List<IntPtr>(_beside.Keys)) Detach(hwnd);
        }

        public void Dispose()
        {
            try { _sweep?.Stop(); } catch { }
            if (App.Settings != null) App.Settings.Changed -= OnSettings;
            try { _life?.Dispose(); } catch { }
            try { _loc?.Dispose(); } catch { }
            try { _fg?.Dispose(); } catch { }
            try { _press?.Dispose(); } catch { }

            // The dialogs that are still open get their strips back before the process ends.
            var open = new List<DialogInsidePane>(_inside.Values);
            TeardownAll();
            var waited = System.Diagnostics.Stopwatch.StartNew();
            foreach (var pane in open) pane.WaitForRelease(ExitWaitMs - (int)waited.ElapsedMilliseconds);
        }
    }
}
