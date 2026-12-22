// DialogMeeting.cs
// Purpose: has a dialog of another program wait while its controls are placed and drawn.
// Reason: the dialog takes the next mouse move of a drag as soon as it can, and lays its controls out again in the middle of that.
// Defines: DialogMeeting.
// Doc: docs/notes/QuickPane/Explorer/DialogMeeting.cs.md
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using QuickPane.Services;
using MSG = System.Windows.Interop.MSG;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Explorer
{
    /// <summary>
    /// Windows passes WM_UPDATEUISTATE on to every child window of the window it is sent to, one after the other, and
    /// waits for each of them. This is one of the dialog's child windows. It has no size and is never shown. While it
    /// handles the message, the dialog still answers messages that are sent to its controls, and takes no input.
    /// Everything here is for the 1 thread that creates it, and that thread has to handle messages when it waits.
    /// </summary>
    internal sealed class DialogMeeting : NativeWindow, IDisposable
    {
        private const int WaitMs = 250;
        private const int WM_UPDATEUISTATE = 0x0128, WM_QUERYUISTATE = 0x0129;
        private const int UIS_SET = 1, UIS_CLEAR = 2;
        private const int UISF_HIDEFOCUS = 1, UISF_HIDEACCEL = 2;
        private const uint QS_SENDMESSAGE = 0x0040;

        private readonly IntPtr _dialog;
        private Action _work;      // what the next meeting is for
        private bool _done;

        public DialogMeeting(IntPtr dialog)
        {
            _dialog = dialog;
            var hidden = new CreateParams
            {
                Parent = dialog,
                Style = unchecked((int)NM.WS_CHILD),
                ExStyle = unchecked((int)(NM.WS_EX_NOACTIVATE | NM.WS_EX_NOPARENTNOTIFY))
            };
            try { CreateHandle(hidden); }
            catch (Exception ex) { Log.Error("no window for meetings in dialog " + dialog.ToString("X"), ex); }
        }

        /// <summary>Do some work while the dialog waits. False when the dialog did not come in time, and nothing was
        /// done.</summary>
        public bool Run(Action work)
        {
            IntPtr state;
            if (Handle == IntPtr.Zero || NM.SendMessageTimeout(_dialog, WM_QUERYUISTATE, IntPtr.Zero, IntPtr.Zero,
                    NM.SMTO_NORMAL, WaitMs, out state) == IntPtr.Zero) return false;
            // The dialog gets the state it has already. Windows passes the message on when it names any part of the state.
            const int both = UISF_HIDEFOCUS | UISF_HIDEACCEL;
            int hidden = (int)state.ToInt64() & both;
            int same = hidden != 0 ? UIS_SET | hidden << 16 : UIS_CLEAR | both << 16;

            _done = false;
            _work = work;
            var waited = Stopwatch.StartNew();
            SendNotifyMessage(_dialog, WM_UPDATEUISTATE, new IntPtr(same), IntPtr.Zero);
            while (!_done && waited.ElapsedMilliseconds < WaitMs)
            {
                MSG none;
                MsgWaitForMultipleObjects(0, IntPtr.Zero, false, (uint)(WaitMs - waited.ElapsedMilliseconds + 1), QS_SENDMESSAGE);
                PeekMessage(out none, IntPtr.Zero, 0, 0, QS_SENDMESSAGE << 16); // hands sent messages to WndProc
            }
            _work = null;
            return _done;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg != WM_UPDATEUISTATE) { base.WndProc(ref m); return; }
            var work = _work;
            _work = null;
            if (work == null) return; // from Windows itself, or later than Run waited for
            try { work(); }
            catch (Exception ex) { Log.Error("work on dialog " + _dialog.ToString("X"), ex); }
            _done = true;
        }

        public void Dispose() { DestroyHandle(); }

        [DllImport("user32.dll")]
        private static extern bool SendNotifyMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint MsgWaitForMultipleObjects(uint count, IntPtr handles, bool all, uint ms, uint wakeMask);

        [DllImport("user32.dll")]
        private static extern bool PeekMessage(out MSG msg, IntPtr hWnd, uint first, uint last, uint flags);
    }
}
