# WindowPlace.cs

## IsOnSizingEdge

On Windows 11 the window rectangle of an Explorer window has invisible sizing borders at the left, right and bottom, outside the visible frame. The top has none, and the sizing zone is the top rows inside the frame. A band as wide as SM_CXSIZEFRAME plus SM_CXPADDEDBORDER inside the window rectangle covers all 4 (12 px at 150% on build 26100).

Measured WM_NCHITTEST answers at the points the drag test used, build 26100: top 12 (HTTOP), left 10, right 11, bottom 15, lower right corner 17.

GetSystemMetricsForDpi needs Windows 10 version 1607. Older builds use GetSystemMetrics, which reports the system DPI.

The test reads only the window's rectangle, placement and DPI. Nothing is sent to the window, and the UI thread calls it on every pointer move.
