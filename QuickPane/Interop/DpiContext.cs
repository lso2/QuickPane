// DpiContext.cs
// Purpose: whether a window of another program scales itself for the screen the way QuickPane does.
// Reason: a pane made a child of a window with another DPI awareness turns all of QuickPane DPI-unaware, and every pane and Explorer window is then off by the scale of the screen.
// Defines: DpiContext.
// Doc: docs/notes/QuickPane/Interop/DpiContext.cs.md
using System;
using System.Runtime.InteropServices;

namespace QuickPane.Interop
{
    internal static class DpiContext
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetThreadDpiAwarenessContext();

        [DllImport("user32.dll")]
        private static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);

        /// <summary>True when the window has the DPI awareness of the calling thread. Windows before 10 version 1607
        /// have no awareness per window, and true is returned there.</summary>
        public static bool IsSameAsOwn(IntPtr window)
        {
            try { return AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(window), GetThreadDpiAwarenessContext()); }
            catch (EntryPointNotFoundException) { return true; }
        }
    }
}
