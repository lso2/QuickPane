// DialogDrawing.cs
// Purpose: shows the controls of a Save or Open dialog only at their finished places while its size changes.
// Reason: the dialog draws its own layout in each step, over its whole width, and the controls are put beside the pane after that.
// Defines: DialogDrawing.
// Doc: docs/notes/QuickPane/Explorer/DialogDrawing.cs.md
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using QuickPane.Interop;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Explorer
{
    /// <summary>
    /// The drawing of all controls is held from the first sign of a new size until the dialog has kept one for a
    /// moment. The last picture stays on the screen, and the next one is drawn in one go when the size rests. Windows
    /// holds the drawing of a control with WM_SETREDRAW: it takes the WS_VISIBLE style off, and the control still takes
    /// every place and size it is given. Dragged and FoldPressed are for the UI thread, the rest is for the thread that
    /// places the controls.
    /// </summary>
    internal sealed class DialogDrawing : IDisposable
    {
        private const int PauseMs = 40;    // a series of sizes that rests for this long gets a new picture
        private const int SeriesMs = 100;  // 2 sizes within this time are a series
        private const int DoneMs = 120;    // the dialog can lay its controls out again for this long after its last size
        private const string HeldMark = "QuickPane.DrawingHeld"; // on a control as long as its drawing is held
        private const string StyleMark = "QuickPane.StyleHeld";  // on a control whose WS_VISIBLE style was taken off here

        private readonly IntPtr _dialog;
        private readonly List<IntPtr> _held = new List<IntPtr>();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private DialogMeeting _meeting;
        private List<IntPtr> _controls;    // of the present pass
        private NM.RECT _size;             // of the present pass
        private long _since;               // the last new size, or the press or release it can follow
        private bool _sizing, _series;     // the size is changing, and more sizes are expected
        private bool _late;                // a size was drawn before the drawing was held
        private bool _drawn = true;        // the screen shows the controls where they are

        // Written on the UI thread.
        private volatile bool _grabbed, _letGo, _pressed, _released;
        private volatile bool _armed, _arrived;   // the pointer is on a sizing edge, and came there since the last pass
        private NM.POINT _grabbedAt;
        private bool _armHeld;             // the drawing is held for the pointer on the edge, before any drag

        public DialogDrawing(IntPtr dialog) { _dialog = dialog; }

        /// <summary>Before the first pass, on the thread that places the controls.</summary>
        public void Open()
        {
            _meeting = new DialogMeeting(_dialog);
            // A QuickPane that ended during a new size has left its marks.
            for (var c = NM.FindWindowEx(_dialog, IntPtr.Zero, null, null); c != IntPtr.Zero; c = NM.FindWindowEx(_dialog, c, null, null))
                if (GetProp(c, HeldMark) != IntPtr.Zero) _held.Add(c);
            _drawn = _held.Count == 0;
            LetGo();
        }

        /// <summary>A person took hold of the dialog, by its title bar or by one of its borders, or let go of
        /// it.</summary>
        public void Dragged(bool started)
        {
            if (started) NM.GetCursorPos(out _grabbedAt);
            _grabbed = started;
            _letGo = !started;
        }

        /// <summary>The button that shows and hides the folders went down or up. The dialog changes its size right
        /// after the button goes up.</summary>
        public void FoldPressed(bool down)
        {
            _pressed = down;
            _released = !down;
        }

        /// <summary>The pointer moved onto a sizing edge of the dialog, or off it. True when that is a change. The
        /// dialog lays its controls out for the first step of a drag before the drag's event comes, and the drawing is
        /// held from the pointer's arrival.</summary>
        public bool Pointed(bool onEdge)
        {
            if (onEdge == _armed) return false;
            if (onEdge) _arrived = true;
            _armed = onEdge;
            return true;
        }

        /// <summary>True for a control that has no WS_VISIBLE style only as long as its drawing is held.</summary>
        public bool Holds(IntPtr control) { return _held.Contains(control); }

        /// <summary>The start of a pass. True when it is time to place the controls. During a series of sizes it is not:
        /// the dialog lays them out again in the next step.</summary>
        public bool Begin(NM.RECT client, List<IntPtr> controls)
        {
            long now = _clock.ElapsedMilliseconds;
            bool resized = _size.Width > 0 && !SameSize(client, _size);
            _size = client;
            _controls = controls;

            // A button that is held down has the mouse capture.
            if (_pressed && ReadThread().hwndCapture == IntPtr.Zero) FoldPressed(false);
            bool pressed = _pressed, released = _released, letGo = _letGo;
            bool grabbed = _grabbed && (_armHeld || WindowPlace.IsOnBorder(_dialog, _grabbedAt));
            _grabbed = _letGo = _released = false;
            if (grabbed || pressed || released || (resized && (now - _since < SeriesMs || IsInSizeLoop()))) _series = true;
            if (letGo) _series = false;
            if (grabbed || pressed || released || resized || (letGo && _sizing))
            {
                _since = now;
                _sizing = true;
            }
            if (resized) _drawn = false;
            if (!_sizing) return !HoldForEdge(controls);

            bool start = _held.Count == 0;
            Hold(controls);
            // The dialog shows some held controls again at its own place while its size changes, under the pane.
            foreach (var control in _held) if (IsShown(control)) Allow(control, false);
            if (start) _late = resized || HasNewSize();
            if (!pressed && (!_series || _late || now - _since > PauseMs)) return true;
            // The area a larger dialog has gained is black until the dialog fills it.
            if (resized) NM.RedrawWindow(_dialog, IntPtr.Zero, IntPtr.Zero, NM.RDW_UPDATENOW | NM.RDW_NOCHILDREN);
            return false;
        }

        // Before any drag. True while the drawing is held for the pointer on the edge. A picture that is still due is
        // drawn before the hold.
        private bool HoldForEdge(List<IntPtr> controls)
        {
            if (_arrived)
            {
                _arrived = false;
                if (_armed && !_armHeld)
                {
                    NM.RedrawWindow(_dialog, IntPtr.Zero, IntPtr.Zero, NM.RDW_UPDATENOW | NM.RDW_ALLCHILDREN);
                    Hold(controls);
                    _armHeld = true;
                }
            }
            else if (_armHeld && !_armed) LetGo();
            return _armHeld;
        }

        /// <summary>Have the controls placed, and drawn when the screen does not show them at these places.</summary>
        /// <param name="strip">Width of the pane.</param>
        public void Show(int strip, Action place)
        {
            if (!_sizing) { place(); return; }
            Action work = () =>
            {
                if (HasNewSize()) return; // that one is for the next pass
                place();
                if (!_drawn) DrawNow(strip);
            };
            if (!_meeting.Run(work)) work();
        }

        /// <summary>A control is about to be moved. The controls go to their places one after the other, and the
        /// screen shows none of the steps in between.</summary>
        public void Moving()
        {
            _drawn = false;
            Hold(_controls);
        }

        /// <summary>The end of a pass. True when the next one is due in a moment.</summary>
        public bool End()
        {
            if (!_sizing) { if (!_armHeld) LetGo(); return false; }
            if (_clock.ElapsedMilliseconds - _since <= DoneMs || !_drawn) return true;
            if (_pressed || IsInSizeLoop()) return false; // the next size or the release raises an event
            LetGo();
            return false;
        }

        /// <summary>Let the controls draw by themselves again.</summary>
        public void LetGo()
        {
            _sizing = _series = _armHeld = false;
            if (_held.Count == 0) return;
            foreach (var control in _held)
            {
                Allow(control, true);
                RemoveProp(control, HeldMark);
            }
            _held.Clear();
            // Whatever a control changed in itself since the last picture was not drawn.
            NM.RedrawWindow(_dialog, IntPtr.Zero, IntPtr.Zero,
                NM.RDW_INVALIDATE | NM.RDW_ALLCHILDREN | (_drawn ? 0 : NM.RDW_ERASE | NM.RDW_FRAME));
            _drawn = true;
        }

        public void Dispose()
        {
            if (_meeting != null) _meeting.Dispose();
        }

        /// <summary>The control's own style. IsWindowVisible is false for everything in a control whose drawing is
        /// held.</summary>
        public static bool IsShown(IntPtr control)
        {
            return (NM.GetWindowLongPtr(control, NM.GWL_STYLE).ToInt64() & NM.WS_VISIBLE) != 0;
        }

        private void Hold(List<IntPtr> controls)
        {
            foreach (var control in controls)
            {
                if (_held.Contains(control)) continue;
                _held.Add(control);
                SetProp(control, HeldMark, new IntPtr(1));
                Allow(control, false);
            }
        }

        // A toolbar handles WM_SETREDRAW itself and keeps its WS_VISIBLE style. It still draws when the dialog moves it,
        // and the dialog paints its background where it was. Its style is taken off and put back here, as DefWindowProc
        // does for the other controls. The mark stays on it across a QuickPane that ended in between.
        private static void Allow(IntPtr control, bool drawing)
        {
            NM.SendMessage(control, NM.WM_SETREDRAW, new IntPtr(drawing ? 1 : 0), IntPtr.Zero);
            long style = NM.GetWindowLongPtr(control, NM.GWL_STYLE).ToInt64();
            if (!drawing && (style & NM.WS_VISIBLE) != 0)
            {
                SetProp(control, StyleMark, new IntPtr(1));
                NM.SetWindowLongPtr(control, NM.GWL_STYLE, new IntPtr(style & ~NM.WS_VISIBLE));
            }
            else if (drawing && RemoveProp(control, StyleMark) != IntPtr.Zero)
                NM.SetWindowLongPtr(control, NM.GWL_STYLE, new IntPtr(style | NM.WS_VISIBLE));
        }

        // The picture is finished when this returns. Without RDW_UPDATENOW, the dialog would draw it when it has nothing
        // else to do, and that can be after the next size. The pane draws itself on its own thread.
        private void DrawNow(int strip)
        {
            var content = _size;
            content.Left = strip;
            foreach (var control in _held) Allow(control, true);
            NM.RedrawWindow(_dialog, ref content, IntPtr.Zero,
                NM.RDW_INVALIDATE | NM.RDW_ERASE | NM.RDW_FRAME | NM.RDW_ALLCHILDREN | NM.RDW_UPDATENOW);
            foreach (var control in _held) Allow(control, false);
            _drawn = true;
            _late = false;
        }

        private bool HasNewSize()
        {
            NM.RECT client;
            return NM.GetClientRect(_dialog, out client) && !SameSize(client, _size);
        }

        private static bool SameSize(NM.RECT a, NM.RECT b) { return a.Width == b.Width && a.Height == b.Height; }

        // True while a person drags the dialog or one of its borders.
        private bool IsInSizeLoop() { return (ReadThread().flags & NM.GUI_INMOVESIZE) != 0; }

        private NM.GUITHREADINFO ReadThread()
        {
            uint process;
            var info = new NM.GUITHREADINFO { cbSize = Marshal.SizeOf(typeof(NM.GUITHREADINFO)) };
            NM.GetGUIThreadInfo(NM.GetWindowThreadProcessId(_dialog, out process), ref info);
            return info;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SetProp(IntPtr hWnd, string name, IntPtr value);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetProp(IntPtr hWnd, string name);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr RemoveProp(IntPtr hWnd, string name);
    }
}
