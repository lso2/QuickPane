// WindowPlace.cs
// Purpose: where a window is inside another one, and whether a point is on a border that sizes a window.
// Reason: the layout of Explorer windows and of file dialogs reads both, and a wrong reading would be laid out for.
// Defines: WindowPlace.
// Doc: docs/notes/QuickPane/Interop/WindowPlace.cs.md
using System;
using System.Runtime.InteropServices;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Interop
{
    internal static class WindowPlace
    {
        private const int Tries = 6;
        private const int HitTestMs = 500;
        private const int SM_CXSIZEFRAME = 32;
        private const int SM_CXPADDEDBORDER = 92;

        [DllImport("user32.dll")]
        private static extern int GetSystemMetricsForDpi(int index, uint dpi);

        private static bool _noMetricsForDpi;   // Windows before 10 version 1607

        /// <summary>Read the place of a window. The outer window can move between 2 readings, and a place put
        /// together from both would look wrong. The readings are repeated then.</summary>
        public static bool In(IntPtr outer, IntPtr hwnd, out NM.RECT place)
        {
            for (int i = 1; ; i++)
            {
                NM.POINT before = new NM.POINT(), after = new NM.POINT();
                NM.ScreenToClient(outer, ref before);
                if (!NM.GetWindowRect(hwnd, out place)) return false;
                NM.ScreenToClient(outer, ref after);
                if ((before.X != after.X || before.Y != after.Y) && i < Tries) continue;
                place = new NM.RECT
                {
                    Left = place.Left + after.X, Top = place.Top + after.Y,
                    Right = place.Right + after.X, Bottom = place.Bottom + after.Y
                };
                return true;
            }
        }

        /// <summary>Ask a window whether a point of the screen is on a border that sizes it.</summary>
        public static bool IsOnBorder(IntPtr window, NM.POINT at)
        {
            IntPtr part;
            var where = new IntPtr((at.Y << 16) | (at.X & 0xFFFF));
            return NM.SendMessageTimeout(window, NM.WM_NCHITTEST, IntPtr.Zero, where, NM.SMTO_ABORTIFHUNG, HitTestMs, out part) != IntPtr.Zero &&
                part.ToInt64() >= NM.HTLEFT && part.ToInt64() <= NM.HTBOTTOMRIGHT;
        }

        /// <summary>True when a point is in the band along the edges of a window that is as wide as Windows' sizing
        /// frame: the invisible borders at the left, right and bottom, and the top rows. Read from the window's
        /// rectangle alone. Nothing is sent to the window, and the UI thread can call this on every pointer move.</summary>
        public static bool IsOnSizingEdge(IntPtr window, NM.POINT at)
        {
            NM.RECT r;
            if (NM.IsZoomed(window) || NM.IsIconic(window) || !NM.GetWindowRect(window, out r)) return false;
            if (at.X < r.Left || at.X >= r.Right || at.Y < r.Top || at.Y >= r.Bottom) return false;
            int band = SizingBand(NM.DpiForWindow(window));
            return at.X < r.Left + band || at.X >= r.Right - band || at.Y < r.Top + band || at.Y >= r.Bottom - band;
        }

        // The sizing frame and its padding, in pixels of a monitor with this many pixels per inch.
        private static int SizingBand(int dpi)
        {
            if (!_noMetricsForDpi)
            {
                try { return GetSystemMetricsForDpi(SM_CXSIZEFRAME, (uint)dpi) + GetSystemMetricsForDpi(SM_CXPADDEDBORDER, (uint)dpi); }
                catch (EntryPointNotFoundException) { _noMetricsForDpi = true; }
            }
            return NM.GetSystemMetrics(SM_CXSIZEFRAME) + NM.GetSystemMetrics(SM_CXPADDEDBORDER);
        }
    }
}
