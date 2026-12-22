# DpiContext.cs

## A dialog with another DPI awareness gets the beside pane

### Measured on Windows 11 24H2, build 26100.1, 150% scaling, 2026-12-22

In 3.13.0 an inside pane is a WPF HwndSource created as a child of the file dialog. A child window takes the DPI awareness of its parent. In a dialog of a DPI-unaware app, creating the pane left QuickPane's process DPI-unaware: GetProcessDpiAwareness returned 0 afterwards. From then on the worker threads of every Explorer window placed the tabs at 1.5 times the right values. A new Explorer window had its tab top at 1092 px, where 215 is right, and existing windows drifted with every layout (215, 323, 485, 1092, 0).

The original 3.13.0 build from the release tag shows the same with the test dialog host started DPI-unaware.

### The change

DialogPaneWatcher.BesideReason compares the dialog's DPI awareness context with QuickPane's own thread context (GetWindowDpiAwarenessContext, GetThreadDpiAwarenessContext, AreDpiAwarenessContextsEqual). A dialog with another context gets the beside pane, which is a top-level window of QuickPane's own.

The 3 functions need Windows 10 version 1607. On older builds every dialog counts as the same as QuickPane's.

### After the change

With a DPI-unaware test dialog open, the log reads "gets a beside pane (the app scales for the screen another way than QuickPane)". New Explorer windows opened during and after that dialog had their tab top at 215.

### Rejected alternative

Setting the thread DPI awareness to per-monitor v2 around every call on the worker threads, and around building the pane. It kept Explorer right, but the controls of DPI-aware dialogs were then placed at the wrong scale at rest.
