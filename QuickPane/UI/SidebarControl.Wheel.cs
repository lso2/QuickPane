// SidebarControl.Wheel.cs
// Purpose: what the mouse wheel moves in the pane: the pane itself, or the tab strip under the pointer.
// Reason: WPF does not route sideways wheel input, and 1 place decides for every kind of wheel.
// Defines: SidebarControl (partial): OnWheel, HookHWheel, UnhookHWheel.
// Doc: docs/notes/QuickPane/UI/SidebarControl.Wheel.cs.md
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace QuickPane.UI
{
    public partial class SidebarControl
    {
        // ---- wheel routing --------------------------------------------
        //
        // Every wheel event in the pane arrives here, whichever device produced it, so there is one
        // place that decides what moves and one rule per direction:
        //
        //   vertical wheel              -> the pane scrolls up and down, always
        //   Shift + vertical wheel      -> the tab strip under the cursor moves sideways
        //   horizontal wheel            -> the tab strip under the cursor moves sideways
        //
        // A tab strip is reached by sideways input only. Mapping a plain vertical wheel onto sideways
        // movement means inventing a direction the system has no convention for, and whichever way it
        // is chosen it reads as backwards to half the people using it.

        private const double WheelStep = 48;   // pixels per notch, matching Explorer's nav pane

        private void OnWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (e.Delta == 0) return;

            bool shift = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0;
            if (shift)
            {
                // Shift + wheel away from you goes left, the same as every browser and file manager.
                var strip = StripUnderCursor();
                if (strip != null && strip.ScrollBy(-StepOf(e.Delta))) e.Handled = true;
                return;
            }

            e.Handled = true;
            Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - StepOf(e.Delta));
        }

        // Horizontal wheel: a trackpad's two-finger sideways swipe and a tilt wheel both arrive as
        // WM_MOUSEHWHEEL, which WPF does not route at all, so the pane's own window has to read it.
        private const int WM_MOUSEHWHEEL = 0x020E;

        private HwndSource _hwheelSrc;

        private void HookHWheel()
        {
            var src = PresentationSource.FromVisual(this) as HwndSource;
            if (_detached || src == null || ReferenceEquals(src, _hwheelSrc)) return;
            UnhookHWheel();
            _hwheelSrc = src;
            src.AddHook(HWheelProc);
        }

        private void UnhookHWheel()
        {
            if (_hwheelSrc == null) return;
            try { _hwheelSrc.RemoveHook(HWheelProc); } catch { }
            _hwheelSrc = null;
        }

        private IntPtr HWheelProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_MOUSEHWHEEL) return IntPtr.Zero;
            // Positive means the wheel went right, and Windows has already applied whatever scrolling
            // direction the person set, so following the sign as given is what makes a swipe land the
            // way their system says it should.
            int delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
            var strip = StripUnderCursor();
            if (strip != null && strip.ScrollBy(StepOf(delta))) handled = true;
            return IntPtr.Zero;
        }

        private static double StepOf(int wheelDelta) { return (wheelDelta / 120.0) * WheelStep; }

        /// <summary>The tab strip the pointer is inside, or null when it is over anything else.</summary>
        private static TabStrip StripUnderCursor()
        {
            var d = System.Windows.Input.Mouse.DirectlyOver as DependencyObject;
            while (d != null)
            {
                var strip = d as TabStrip;
                if (strip != null) return strip;
                DependencyObject parent = null;
                try { parent = VisualTreeHelper.GetParent(d); } catch { }
                if (parent == null && d is FrameworkElement fe) parent = fe.Parent;
                d = parent;
            }
            return null;
        }
    }
}
