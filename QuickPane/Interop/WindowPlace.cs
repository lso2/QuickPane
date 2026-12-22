// WindowPlace.cs
// Purpose: where a window is inside another one, and whether a point is on a border that sizes a window.
// Reason: the layout of Explorer windows and of file dialogs reads both, and a wrong reading would be laid out for.
// Defines: WindowPlace.
// Doc: docs/notes/QuickPane/Interop/WindowPlace.cs.md
using System;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Interop
{
    internal static class WindowPlace
    {
        private const int Tries = 6;
        private const int HitTestMs = 500;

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
    }
}
