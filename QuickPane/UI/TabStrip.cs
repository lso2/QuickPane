// TabStrip.cs
// Purpose: a row of tabs that scrolls sideways. It opens at the position it was left at and shows a chosen or added tab whole.
// Reason: the tabs of a group and the profile tabs scroll by the same rules.
// Defines: TabStrip.
// Doc: docs/notes/QuickPane/UI/TabStrip.cs.md
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using QuickPane.Services;

namespace QuickPane.UI
{
    /// <summary>
    /// Every scroll goes through ScrollBy, which remembers the new position under Key, and a strip built
    /// later starts there. The strip moves by itself in 2 cases: to show a tab whole, and while something is
    /// dragged over one of its ends.
    /// </summary>
    internal sealed class TabStrip : ScrollViewer
    {
        private const double EndWidth = 24;      // where a drag scrolls the strip
        private const double DragStep = 12;
        private const int DragWaitMs = 250;      // a drag that only passes over an end leaves the strip alone
        private const int DragStepMs = 30;

        private int _end;                        // the end a drag is over: -1 left, 1 right, 0 neither
        private int _endSince, _steppedAt;

        /// <summary>What the position is remembered under in UiState.</summary>
        public string Key { get; set; }

        public TabStrip()
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            Focusable = false;
            DragLeave += (s, e) => _end = 0;
            Drop += (s, e) => _end = 0;
        }

        /// <summary>Start at a position, or at the remembered one when that is null. False when there is neither.</summary>
        public bool StartAt(double? position)
        {
            position = position ?? UiState.GetPosition(Key);
            if (position == null) return false;
            ScrollToHorizontalOffset(position.Value);
            return true;
        }

        /// <summary>Move the strip by a pixel amount and remember where it is then. False when it has nowhere
        /// left to go that way.</summary>
        public bool ScrollBy(double pixels)
        {
            double target = Math.Max(0, Math.Min(ScrollableWidth, HorizontalOffset + pixels));
            if (Math.Abs(target - HorizontalOffset) < 0.5) return false;
            ScrollToHorizontalOffset(target);
            UiState.SetPosition(Key, (int)Math.Round(target));
            return true;
        }

        /// <summary>Scroll as far as it takes to show a tab whole. This waits for the next layout, which gives a
        /// tab that was just added, renamed or marked its width.</summary>
        public void Reveal(FrameworkElement tab)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ViewportWidth <= 0 || !IsAncestorOf(tab)) return;
                double left = tab.TranslatePoint(new Point(0, 0), this).X;
                double past = left + tab.ActualWidth - ViewportWidth;
                if (left < 0) ScrollBy(left);
                else if (past > 0) ScrollBy(Math.Min(left, past));
            }), DispatcherPriority.Loaded);
        }

        /// <summary>Holding a dragged item over an end of the strip brings the tabs beyond it into reach.</summary>
        public void ScrollForDrag(DragEventArgs e)
        {
            double x = e.GetPosition(this).X;
            int end = x < EndWidth ? -1 : x > ActualWidth - EndWidth ? 1 : 0;
            int now = Environment.TickCount;
            if (end != _end) { _end = end; _endSince = now; }
            if (end == 0 || now - _endSince < DragWaitMs || now - _steppedAt < DragStepMs) return;
            _steppedAt = now;
            ScrollBy(end * DragStep);
        }
    }
}
