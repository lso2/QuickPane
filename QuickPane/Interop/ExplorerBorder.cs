// ExplorerBorder.cs
// Purpose: asks Explorer to keep space free at the left border of the tabs of 1 window, for the pane.
// Reason: Explorer lays out its content next to that space by itself, with every size the window gets.
// Defines: ExplorerBorder.
// Doc: docs/notes/QuickPane/Interop/ExplorerBorder.cs.md
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using QuickPane.Services;

namespace QuickPane.Interop
{
    /// <summary>
    /// Each tab of an Explorer window has a browser object, and that object has OLE's interface for a frame that
    /// gives border space to someone else. Explorer ends the reservation itself with the next navigation in the
    /// tab.
    ///
    /// For 1 background thread. Every call waits for Explorer.
    /// </summary>
    internal sealed class ExplorerBorder : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct BORDERWIDTHS { public int Left, Top, Right, Bottom; }

        [ComImport, Guid("00000115-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IOleInPlaceUIWindow
        {
            [PreserveSig] int GetWindow(out IntPtr hwnd);
            [PreserveSig] int ContextSensitiveHelp(bool enterMode);
            [PreserveSig] int GetBorder(out BORDERWIDTHS border);
            [PreserveSig] int RequestBorderSpace(ref BORDERWIDTHS widths);
            [PreserveSig] int SetBorderSpace(ref BORDERWIDTHS widths);
        }

        private readonly Dictionary<IntPtr, object> _browsers = new Dictionary<IntPtr, object>();   // by tab

        /// <summary>Find the browser objects of a window's tabs.</summary>
        public ExplorerBorder(IntPtr topLevelHwnd)
        {
            try { ExplorerNavigator.CollectBrowsers(topLevelHwnd, _browsers); }
            catch (Exception ex) { Log.Error("the browser objects of Explorer window " + topLevelHwnd.ToString("X"), ex); }
        }

        /// <summary>True when the browser object of a tab was found.</summary>
        public bool Knows(IntPtr tab) { return _browsers.ContainsKey(tab); }

        /// <summary>Keep this many pixels free at the left border of a tab. False when Explorer did not take the
        /// request.</summary>
        public bool Reserve(IntPtr tab, int pixels)
        {
            object browser;
            if (!_browsers.TryGetValue(tab, out browser)) return false;
            var window = browser as IOleInPlaceUIWindow;
            if (window == null) return false;
            var widths = new BORDERWIDTHS { Left = pixels };
            return window.RequestBorderSpace(ref widths) == 0 && window.SetBorderSpace(ref widths) == 0;
        }

        /// <summary>Leave a tab alone from here on, with nothing reserved in it.</summary>
        public void GiveUp(IntPtr tab)
        {
            object browser;
            Reserve(tab, 0);
            if (!_browsers.TryGetValue(tab, out browser)) return;
            _browsers.Remove(tab);
            Marshal.ReleaseComObject(browser);
        }

        public void Dispose()
        {
            foreach (var browser in _browsers.Values) Marshal.ReleaseComObject(browser);
            _browsers.Clear();
        }
    }
}
