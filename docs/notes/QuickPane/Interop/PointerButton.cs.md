# PointerButton.cs

GetAsyncKeyState reads the physical mouse buttons. With the buttons swapped in Settings (SM_SWAPBUTTON), the primary button is VK_RBUTTON.

ExplorerWatcher reads it on every cursor location event. While the button is down, no Explorer window changes between reserved space and moved content. During a drag of a border the pointer runs ahead of the border, and the band test in WindowPlace.IsOnSizingEdge reads it as off the edge. See docs/notes/QuickPane/Explorer/ExplorerContent.cs.md for the measurements.
