# DialogPaneWatcher.cs

## A hidden dialog is not looked at

### Measured on Windows 11 24H2, build 26100.1, 150% scaling, 2026-12-22

A Save dialog that Windows had seen closed at 1300x860 opens in 2 steps. A WH_CALLWNDPROCRET hook inside the test dialog's own thread logged:

| ms | Step |
|---|---|
| 82 | WM_SIZE 925x784: the dialog is created at its early size, hidden |
| 92 | its controls get an early layout (OK 658,722 125x44) |
| 265 to 270 | 3.13.0 attaches the pane and widens the dialog to client 1198x784 |
| 274 | the dialog lays out its controls for 1279x804, the size it was closed at |
| 278 | the dialog sets its own window to 1301x860 |
| about 290 | the dialog is shown |

QuickPane attached at 265 because a file dialog comes to the foreground while it is still hidden, and OnFg looked at it. The pane's layout read the controls in between these steps. The distances it took from them belong to neither size and hold for the life of the dialog. From the second dialog of a session on, 7 of 9 dialogs had the OK and Cancel buttons and the size grip 81 px right and 20 px down, or Save at 731 and Cancel at 863 where 970 and 1120 are right. The same race made the "Hide Folders" fold fail now and then (4 of 8 runs of 3.13.0 and of early builds of this change), and widened dialogs from the early size, which made a dialog closed at 1301 px open at 1220 px.

With QuickPane stopped, every dialog had the right layout and every fold worked.

### The change

LookAt skips windows that are not visible. The dialog's EVENT_OBJECT_SHOW comes after it has the size it was closed at, and the look happens then. The retries in Look already required a visible window.

### After the change

12 of 12 dialogs opened right after an earlier one had OK at 970,747, Cancel at 1120,747 and the size grip at 1252,778. The log reads "opened 1301 px wide": the dialog keeps the size it was closed at. Hide Folders and Browse Folders worked in 3 of 3 runs.

### Rejected alternative

Reading the client size again after the dialog answers a sent message, and placing nothing when it changed. The dialog takes its final size from a posted message, and a sent message is answered before it. The check passed while the controls were at the early layout.
