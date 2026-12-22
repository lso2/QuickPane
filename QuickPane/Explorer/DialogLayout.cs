// DialogLayout.cs
// Purpose: clears a strip at the left of a Save or Open dialog, inside the dialog's own width, and keeps it clear.
// Reason: Windows stores the size a dialog is closed at and opens the next one with it. A dialog that is wide enough is never made wider.
// Defines: DialogLayout.
// Doc: docs/notes/QuickPane/Explorer/DialogLayout.cs.md
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using QuickPane.Interop;
using QuickPane.Services;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Explorer
{
    /// <summary>
    /// A file dialog keeps each edge of a control at a fixed distance from 1 side of the dialog. Edges that go with
    /// the left side move right by the width of the strip, and edges that go with the right side stay. Everything
    /// here runs on the dialog's own WindowWorker thread.
    /// </summary>
    internal sealed class DialogLayout
    {
        private const int SmallestStrip = 160;
        private const int SmallestContent = 600;  // at 100% scale, for a dialog that names a smaller size or none
        private const int Slack = 3;              // rounding in dialogs that Windows enlarges
        private const int AnswerMs = 10000;
        private const int PutBackLimit = 8, PutBackWindowMs = 3000;
        private const int HoldMs = 20;            // a pass during a new size has the next ones follow for this long

        private readonly IntPtr _dialog;
        private readonly WindowWorker _worker;
        private readonly Action<int, int> _strip;
        private readonly Action<string, bool> _gaveUp;
        private readonly Dictionary<IntPtr, Part> _parts = new Dictionary<IntPtr, Part>();
        private readonly int _ownProcess = System.Diagnostics.Process.GetCurrentProcess().Id;
        private DialogLayout _before;             // it may still be giving its strip back
        private volatile int _wanted;             // width of the strip a person set
        private bool _roomMade, _stopped;
        private int _smallest, _dpi;              // the client width the dialog's own controls need, at this scale
        private NM.RECT _opened, _widened;        // outer bounds before and after making room
        private int _clientW, _clientH;           // of the last pass
        private int _placedStrip;                 // the strip the controls were last placed beside
        private int _sizedAt;                     // when it got this size
        private readonly DialogDrawing _drawing;
        private volatile int _toldW = -1, _toldH = -1;
        private int _telling;                     // 1 while the UI thread is about to take the size of the strip
        private int _putBacks, _putBackSince;

        /// <param name="strip">Told the width and height of the clear strip on the UI thread. Width 0 means
        /// there is no room for one.</param>
        /// <param name="gaveUp">Told on the UI thread why the dialog cannot have a strip, and whether the app
        /// itself kept putting its controls back.</param>
        /// <param name="before">The layout of the pane that was in this dialog before, or null.</param>
        public DialogLayout(IntPtr dialog, int width, Action<int, int> strip, Action<string, bool> gaveUp, DialogLayout before)
        {
            _dialog = dialog;
            _before = before;
            _wanted = width;
            _strip = strip;
            _gaveUp = gaveUp;
            _drawing = new DialogDrawing(dialog);
            _worker = new WindowWorker("QuickPane dialog " + dialog.ToString("X"), Arrange, GiveBack);
        }

        /// <summary>Something in the dialog may have moved.</summary>
        public void Check() { _worker.Ask(); }

        /// <summary>A person took hold of the dialog, by its title bar or by one of its borders, or let go of
        /// it.</summary>
        public void Dragged(bool started) { _drawing.Dragged(started); _worker.Ask(); }

        /// <summary>The pointer moved onto a sizing edge of the dialog, or off it.</summary>
        public void Pointed(bool onEdge) { if (_drawing.Pointed(onEdge)) _worker.Ask(); }

        /// <summary>The button that shows and hides the folders went down or up.</summary>
        public void FoldPressed(bool down) { _drawing.FoldPressed(down); _worker.Ask(); }

        public void SetWidth(int width)
        {
            if (width == _wanted) return;
            _wanted = width;
            _worker.Ask();
        }

        /// <summary>Give the strip back to the dialog, in the background.</summary>
        public void Release() { _worker.End(); }

        public void WaitForRelease(int ms) { _worker.WaitForEnd(ms); }

        // ---- a control of the dialog -----------------------------------------

        /// <summary>
        /// What is known of a control: the distance of each of its edges to the side of the dialog it goes with, in the
        /// dialog's own layout. The dialog answers a new size by moving some controls from where they are, by the
        /// difference, and by giving others a place of its own choice. It can do so after the control was already put
        /// at its place for the new size, and a control is then moved twice or stands at its place for an earlier size.
        /// The size each layout of the dialog was made for tells these from a change of the distance.
        /// </summary>
        private sealed class Part
        {
            private const int SureMs = 1000, IdleMs = 10000;

            // The edges that go with the right or bottom side of the dialog. Each edge goes with the closer one.
            private readonly bool _leftFar, _rightFar, _topFar, _bottomFar;
            private NM.RECT _own;            // the distances
            private bool _sure;              // the dialog has been at rest with them
            private int _madeW, _madeH;      // the size the dialog's last layout of this control was made for
            private NM.RECT _put;            // where it was put for the strip
            private int _putW, _putH, _strip;
            private int _dpi;                // scale of the monitor for all of these

            public Part(NM.RECT place, int w, int h, int dpi)
            {
                _leftFar = 2 * place.Left >= w;
                _rightFar = 2 * place.Right > w;
                _topFar = 2 * place.Top >= h;
                _bottomFar = 2 * place.Bottom > h;
                _own = new NM.RECT
                {
                    Left = place.Left - (_leftFar ? w : 0), Right = place.Right - (_rightFar ? w : 0),
                    Top = place.Top - (_topFar ? h : 0), Bottom = place.Bottom - (_bottomFar ? h : 0)
                };
                _madeW = w;
                _madeH = h;
                _dpi = dpi;
                PlaceBeside(0, w, h);
            }

            public bool GoesWithLeft { get { return !_leftFar; } }

            /// <summary>Take in where the control is now. Returns true when the dialog moved it at a time when no
            /// layout of it was due.</summary>
            /// <param name="restMs">How long the dialog has had this size.</param>
            public bool See(NM.RECT now, int w, int h, int restMs, int dpi)
            {
                // A control can be read before Windows has scaled it.
                if (dpi != _dpi && !Near(now, _put) && !Near(now, Moved(w, h)))
                {
                    Scale((double)dpi / _dpi);
                    _dpi = dpi;
                }
                _sure |= restMs > SureMs;
                if (restMs > IdleMs) { _madeW = _putW; _madeH = _putH; }
                bool due = w != _putW || h != _putH || !Close(_madeW, _putW) || !Close(_madeH, _putH);
                bool moved = !Near(now, _put);

                // Without the strip in its left edge, it is at a place of the dialog's choice.
                bool chosen = !_leftFar && !Close(now.Left, _put.Left);
                int strip = chosen ? 0 : _strip;
                if (_rightFar) ReadFar(now.Right, w, _put.Right, chosen, due, ref _madeW, ref _own.Right);
                else ReadNear(now.Right - strip, ref _own.Right);
                if (!_leftFar) ReadNear(now.Left - strip, ref _own.Left);
                else if (!Close(now.Width, _put.Width)) _own.Left = _own.Right - now.Width;

                if (_bottomFar) ReadFar(now.Bottom, h, _put.Bottom, chosen, due, ref _madeH, ref _own.Bottom);
                else ReadNear(now.Bottom, ref _own.Bottom);
                if (!_topFar) ReadNear(now.Top, ref _own.Top);
                else if (!Close(now.Height, _put.Height)) _own.Top = _own.Bottom - now.Height;
                return moved && !due;
            }

            private static void ReadNear(int edge, ref int own)
            {
                if (!Close(edge, own)) own = edge;
            }

            private void ReadFar(int edge, int size, int put, bool chosen, bool due, ref int made, ref int own)
            {
                int madeFor = chosen ? edge - own : made + edge - put;
                if (Close(madeFor, size)) made = size;
                else if (due && (_sure || !chosen)) made = madeFor; // an earlier size, and the layout for this one follows
                else { own = edge - size; made = size; }
            }

            // Where it was put, moved along with the sides of the dialog.
            private NM.RECT Moved(int w, int h)
            {
                var place = _put;
                if (_leftFar) place.Left += w - _putW;
                if (_rightFar) place.Right += w - _putW;
                if (_topFar) place.Top += h - _putH;
                if (_bottomFar) place.Bottom += h - _putH;
                return place;
            }

            // On a monitor with another scale, everything in the dialog has another size.
            private void Scale(double by)
            {
                _own = Scaled(_own, by);
                _put = Scaled(_put, by);
                _putW = Scaled(_putW, by);
                _putH = Scaled(_putH, by);
                _madeW = Scaled(_madeW, by);
                _madeH = Scaled(_madeH, by);
                _strip = Scaled(_strip, by);
            }

            private static int Scaled(int value, double by) { return (int)Math.Round(value * by); }

            private static NM.RECT Scaled(NM.RECT r, double by)
            {
                return new NM.RECT { Left = Scaled(r.Left, by), Top = Scaled(r.Top, by), Right = Scaled(r.Right, by), Bottom = Scaled(r.Bottom, by) };
            }

            /// <summary>Its place next to a strip in a dialog of this size. A strip of 0 is the dialog's own
            /// layout.</summary>
            public NM.RECT PlaceBeside(int strip, int w, int h)
            {
                _put = new NM.RECT
                {
                    Left = _own.Left + (_leftFar ? w : strip), Right = _own.Right + (_rightFar ? w : strip),
                    Top = _own.Top + (_topFar ? h : 0), Bottom = _own.Bottom + (_bottomFar ? h : 0)
                };
                _putW = w;
                _putH = h;
                _strip = strip;
                return _put;
            }

            private static bool Close(int a, int b) { return Math.Abs(a - b) <= Slack; }

            public static bool Near(NM.RECT a, NM.RECT b)
            {
                return Close(a.Left, b.Left) && Close(a.Right, b.Right) && Close(a.Top, b.Top) && Close(a.Bottom, b.Bottom);
            }
        }

        // ---- arranging -------------------------------------------------------

        private void Arrange()
        {
            if (_before != null) { _before.WaitForRelease(AnswerMs); _before = null; }
            if (_stopped || !Answers()) return;
            if (!_roomMade && !MakeRoom()) return;

            NM.RECT client;
            if (!NM.GetClientRect(_dialog, out client) || client.Width <= 0 || client.Height <= 0) return;
            bool sameSize = client.Width == _clientW && client.Height == _clientH;
            SeeSize(client.Width, client.Height);
            if (NM.MonitorDpi(_dialog) != _dpi) MeasureSmallest();

            int strip = StripIn(client.Width), putBack = 0;
            var controls = VisibleControls();
            if (_drawing.Begin(client, controls)) _drawing.Show(strip, () => putBack = PlaceControls(controls, strip));
            if (_stopped) return;
            // While the controls keep the picture of an earlier size, the pane keeps the width they were placed beside.
            Tell(_placedStrip, client.Height);
            if (_drawing.End()) _worker.Hold(HoldMs);
            if (sameSize && putBack > 0 && KeepsPuttingBack())
                GiveUp("put " + putBack + " of its controls back over the inside pane " + _putBacks + " times at the same size", true);
        }

        private void SeeSize(int w, int h)
        {
            if (w == _clientW && h == _clientH) return;
            _clientW = w;
            _clientH = h;
            _sizedAt = Environment.TickCount;
        }

        // Returns how many of them the dialog had moved at a time when no layout of it was due.
        private int PlaceControls(List<IntPtr> controls, int strip)
        {
            int putBack = 0;
            foreach (var control in controls)
            {
                NM.RECT now;
                if (!WindowPlace.In(_dialog, control, out now) || now.Width <= 0 || now.Height <= 0) continue;
                Part part;
                if (!_parts.TryGetValue(control, out part))
                {
                    _parts[control] = part = new Part(now, _clientW, _clientH, _dpi);
                    if (part.GoesWithLeft) StopDrawingOverPane(control);
                }
                bool byDialog = part.See(now, _clientW, _clientH, Environment.TickCount - _sizedAt, _dpi);
                var place = part.PlaceBeside(strip, _clientW, _clientH);
                if (Part.Near(now, place)) continue;
                if (byDialog) putBack++;
                _drawing.Moving();
                if (!NM.SetWindowPos(control, IntPtr.Zero, place.Left, place.Top, Math.Max(0, place.Width), place.Height,
                        NM.SWP_NOZORDER | NM.SWP_NOACTIVATE) && NM.IsWindow(control))
                {
                    GiveUp("does not let its controls be moved (Windows error " + Marshal.GetLastWin32Error() + ")", false);
                    break;
                }
            }
            _placedStrip = strip;
            return putBack;
        }

        // The controls have no neighbor on top of them in the dialog's own layout, and most lack this style. Without it, a
        // control draws over the pane as long as it is at the dialog's own place.
        private static void StopDrawingOverPane(IntPtr control)
        {
            long style = NM.GetWindowLongPtr(control, NM.GWL_STYLE).ToInt64();
            if ((style & NM.WS_CLIPSIBLINGS) == 0)
                NM.SetWindowLongPtr(control, NM.GWL_STYLE, new IntPtr(style | NM.WS_CLIPSIBLINGS));
        }

        // The pane is a child of the dialog as well. It belongs to this process. The controls of a hidden
        // dialog count: it can be shown again.
        private List<IntPtr> VisibleControls()
        {
            var found = new List<IntPtr>();
            NM.EnumChildWindows(_dialog, (h, l) =>
            {
                uint process;
                NM.GetWindowThreadProcessId(h, out process);
                if (NM.GetParent(h) == _dialog && process != _ownProcess && (DialogDrawing.IsShown(h) || _drawing.Holds(h))) found.Add(h);
                return true;
            }, IntPtr.Zero);
            return found;
        }

        // Waits until the dialog has finished what it is doing. Its controls are read in between 2 layouts of its own then.
        private bool Answers()
        {
            IntPtr result;
            return NM.SendMessageTimeout(_dialog, 0, IntPtr.Zero, IntPtr.Zero, NM.SMTO_NORMAL, AnswerMs, out result) != IntPtr.Zero;
        }

        // ---- room ------------------------------------------------------------

        // The dialog's own controls come first. A narrow dialog gets a narrower strip, and then none.
        private int StripIn(int clientWidth)
        {
            int strip = Math.Min(_wanted, clientWidth - _smallest);
            return strip < SmallestStrip ? 0 : strip;
        }

        // Done once, when the dialog opens. A dialog narrower than its smallest width and the strip together
        // is widened to that. Windows stores the new width, and later dialogs open with it.
        private bool MakeRoom()
        {
            if (!NM.GetWindowRect(_dialog, out _opened)) return false;
            _drawing.Open();
            int frame = MeasureSmallest();
            var area = NM.WorkAreaFor(_dialog);
            int width = Math.Max(_opened.Width, Math.Min(area.Width, _smallest + _wanted + frame));
            if (StripIn(width - frame) == 0)
            {
                GiveUp("needs " + _smallest + " px for its own controls and the screen is " + area.Width + " px wide", false);
                return false;
            }
            _roomMade = true;

            // Windows 10 and 11 count an invisible border on both sides into the bounds of a window.
            int left = Math.Min(_opened.Left, area.Right + frame / 2 - width);
            left = Math.Max(left, area.Left - frame / 2);
            _widened = new NM.RECT { Left = left, Top = _opened.Top, Right = left + width, Bottom = _opened.Bottom };
            if (left != _opened.Left || width != _opened.Width)
                NM.SetWindowPos(_dialog, IntPtr.Zero, left, _opened.Top, width, _opened.Height, NM.SWP_NOZORDER | NM.SWP_NOACTIVATE);
            Log.Info("dialog " + _dialog.ToString("X") + " opened " + _opened.Width + " px wide, its own controls need " +
                (_smallest + frame) + " px, and it is " + width + " px wide with the pane inside.");
            return true;
        }

        // Windows asks a window for its smallest size with this message before a person can resize it. A file
        // dialog answers with the size its controls need. Returns the width of the dialog's borders.
        private int MeasureSmallest()
        {
            NM.RECT outer, client;
            NM.GetWindowRect(_dialog, out outer);
            NM.GetClientRect(_dialog, out client);
            int frame = outer.Width - client.Width;
            _dpi = NM.MonitorDpi(_dialog);
            var info = new NM.MINMAXINFO();
            IntPtr result;
            NM.SendMessageTimeoutMinMax(_dialog, NM.WM_GETMINMAXINFO, IntPtr.Zero, ref info, NM.SMTO_ABORTIFHUNG, AnswerMs, out result);
            int smallest = Math.Max(info.MinTrackSize.X, SmallestContent * NM.DpiForWindow(_dialog) / 96);
            _smallest = (int)Math.Round(NM.ScaleOf(_dialog) * smallest) - frame;
            return frame;
        }

        // ---- telling the pane ------------------------------------------------

        private void Tell(int width, int height)
        {
            if (width == _toldW && height == _toldH) return;
            _toldW = width;
            _toldH = height;
            // A drag has more sizes than the pane can be drawn in, and only the newest one is taken.
            if (Interlocked.Exchange(ref _telling, 1) == 1) return;
            WorkQueue.PostUI(() =>
            {
                Interlocked.Exchange(ref _telling, 0);
                _strip(_toldW, _toldH);
            });
        }

        private bool KeepsPuttingBack()
        {
            int now = Environment.TickCount;
            if (now - _putBackSince > PutBackWindowMs) { _putBackSince = now; _putBacks = 0; }
            return ++_putBacks > PutBackLimit;
        }

        private void GiveUp(string why, bool appFought)
        {
            _stopped = true;
            WorkQueue.PostUI(() => _gaveUp(why, appFought));
        }

        // The dialog looks as it did before the pane, at the size it has now. The width added when it opened
        // goes again unless the dialog was resized since.
        private void GiveBack()
        {
            NM.RECT client, outer;
            if (_roomMade && NM.IsWindow(_dialog) && Answers() && NM.GetClientRect(_dialog, out client) && NM.GetWindowRect(_dialog, out outer))
            {
                SeeSize(client.Width, client.Height);
                var controls = VisibleControls();
                _drawing.Begin(client, controls);
                PlaceControls(controls, 0);
                _drawing.LetGo();
                if (outer.Width == _widened.Width && _widened.Width != _opened.Width)
                    NM.SetWindowPos(_dialog, IntPtr.Zero, outer.Left == _widened.Left ? _opened.Left : outer.Left, outer.Top,
                        _opened.Width, outer.Height, NM.SWP_NOZORDER | NM.SWP_NOACTIVATE);
            }
            _drawing.Dispose();
        }
    }
}
