# Changelog

## [3.13.1] - 2026-12-22

### Changed
- The installer hides Explorer's own navigation pane, and uninstalling shows it again.

### Fixed
- On Windows 11, the folder view stays beside the pane while a border of the window is dragged, with any number of tabs.
- Save and Open dialogs keep their controls beside the pane while a border is dragged and while the folder tree is hidden or shown.
- Save and Open dialogs open at the size they were closed at, with their buttons in place.
- Explorer windows keep their layout after a file dialog of an app that is not DPI aware opens, and that dialog gets the beside pane.
- Explorer windows on Windows 10 stay responsive while the pointer moves across their edges.

## [3.13.0] - 2026-12-21

### Added
- Recent has the tabs All, Folders and Files.
- Middle-clicking a folder opens it in a new tab of the same Explorer window on Windows 11, and its right-click menu has "Open in new tab".
- "Copy to profile" and "Move to profile" on a group's right-click menu.
- The sidebar width, the recents count and the SSH port can be typed in Settings.
- "Always start {app} here" on the right-click menu of pins, recent folders and drives inside a file dialog.
- Holding a dragged item at the end of a tab row scrolls the row.
- Open folder rows in the pane follow folders that are created, renamed or deleted in Explorer.
- The pane, Settings and QuickPane's other windows have the colors of a Windows contrast theme.
- Buttons, text boxes and folder rows have names for screen readers.
- The pane and Settings show a line of text when a groups folder cannot be read.
- The Files tab shows a line of text when Windows records no opened files.

### Changed
- The pane inside a Save or Open dialog takes its room from the dialog's own width.
- Recent is sorted by time.
- Folder trees in the pane follow Explorer's name order and its setting for hidden items.
- The order of Recent Apps stays the same while the pointer is over the list.
- SSH connections are made in the background, and a failed one shows the reason.

### Fixed

#### Speed
- Creating, renaming, moving and deleting groups, tabs and pins runs without freezing the pane or Explorer.
- Folders dropped on the pane are visible immediately.
- New Explorer windows open together with their pane.
- Save and Open dialogs show the pane faster.
- The pane stays responsive while a network share is offline, a large copy runs or a program is busy.
- QuickPane stays fast after many windows and dialogs have been opened and closed.
- QuickPane starts and switches profiles without a wait while a groups folder is offline.

#### Explorer windows
- On Windows 10, the folder view stays beside the pane while a border of the window is dragged.
- The folder view of every new window is placed beside the pane.
- The scroll bar of the pane can be dragged at its full width.
- The resize edge of a reserved desktop dock is free beside a maximized window.
- The gear and coffee buttons light up under the pointer.

#### Save and Open dialogs
- Dialogs open at the size they were left at.
- Save and Open dialogs are free of flicker while they are resized or folded.
- The Save, Open and Cancel buttons stay in view beside the inside pane.
- Clicking a folder in the pane navigates Select Folder dialogs.
- Dialogs that are resized, hidden and shown again, or moved to a monitor with another scale are laid out correctly with the pane inside.

#### Groups, tabs and pins
- Clicking a pinned folder opens it in the active tab of a Windows 11 Explorer window.
- A tab row stays where it was scrolled to, and a chosen or added tab is shown whole.
- Group and tab names stay intact when groups are moved quickly.
- Dragged pins and tabs are placed at the line shown.
- The active tab and the collapsed state of a group stay with it when it is moved or renamed.
- Renaming a group, tab or pin can change capitals alone.
- A pin is dimmed when its folder is deleted or renamed, until the folder is back.
- New groups are added to the profile they were made in.
- Clicking to close an open menu leaves the row or header under the pointer alone.

#### Recent, search and drives
- Recent lists files next to opened folders.
- "Remove from recents" removes items that are in Windows' own list as well.
- Folders deleted in Explorer are taken off the Recent list.
- Recent Apps leaves out installers and programs that were removed from the disk.
- The recents count follows the active profile.
- The search box filters the pane it is in, and rows added during a search.
- The drive list follows added and removed drives in every pane mode.

#### Settings, log and scripts
- Settings files saved with a byte order mark are read, and an unreadable file is saved as settings-unreadable.json.
- Removing a profile leaves the active one selected, and profiles with the same name have separate groups folders.
- The text boxes in Settings, the rename window and the "Pin to Quick Pane" window have the colors of the theme.
- A groups folder can be pasted into Settings with quotes around it.
- The pane follows every change between dark and light mode.
- The desktop dock stays in place while it reserves the screen edge.
- "Restart QuickPane" in the tray menu starts the new copy every time.
- The log reports a crash only after a real one.
- Install.ps1 and Uninstall.ps1 close a running copy before they change its files.
- The installer allows Windows 11 on Arm.

## [3.12.0] - 2026-11-15

### Added
- A tab's right-click menu has "Add folder..." and "Add file..." for pinning into that tab.
- Pressing the keyboard navigation shortcut in an Explorer window focuses the pane.
- Pressing the arrow keys and Enter in the pane moves through and opens folders.
- Pinned folders appear in the navigation pane of QuickPane's own file and folder pickers.
- A unit-test project and a GitHub Actions workflow for building and testing on demand.

### Changed
- Clicking "Add folder..." or the groups folder button opens the Explorer-style folder picker.
- Deleting a tab with pins shows a confirmation, and deleted tabs are sent to the Recycle Bin.
- The Buy me a coffee buttons show a coffee cup.

### Fixed
- Every tab in a Windows 11 Explorer window is placed beside the inside pane.

### Contributors
- jprisant: the tab menu pins, the folder picker, Delete tab, the Windows 11 tabs, the pins in QuickPane's own pickers, and the tests and CI, ported from his fork.

## [3.11.0] - 2026-11-14

### Added
- Middle-clicking a folder in the pane opens it in a new Explorer window. With QTTabBar's window capture on, the window appears as a new tab.
- Clear the dialog beside list, a Troubleshooting command in the tray menu that gives every app's Save and Open dialogs the inside pane again.

### Changed
- An app whose Save and Open dialogs move their controls back over the inside pane opens later dialogs with a beside pane, across restarts.
- A session that ends when Windows shuts down is logged as a Windows shutdown.

### Fixed
- Dropping a pin, or a folder from Explorer, on a tab other than the active one places it in that tab.
- Clicking a pin to a folder with a dot in its name opens it in the same window.
- A beside pane appears for Save and Open dialogs too wide for the inside pane.
- App Folders and "Always start {app} here" appear in a dialog's beside pane after it replaces the inside pane.
- Browser rows in Recent Apps list their profiles while the browser is running.
- The Linux and Network rows expand into their folders.
- The desktop dock is pinned to every virtual desktop when that setting is on.

## [3.10.0] - 2026-09-14

### Added
- Search box at the top of the pane that filters every folder as you type.
- App Folders section, which offers the folder you set for the app whose Save or Open dialog the pane is in.
- "Always start {app} here" on a folder's right-click menu inside a file dialog.
- Recent Apps section listing the applications you have been using, where a row opens its app and its right-click menu offers the folder that app's dialog was last sent to.
- Browser rows in Recent Apps open out into that browser's profiles, where each row opens its own window.
- Setting for which apps Recent Apps lists: the ones you open, the ones whose Save and Open dialogs you use, or both.
- Keyboard shortcut that moves focus into the pane, which stays off until it is turned on under Settings, Hotkeys.
- A This PC row inside the This PC section, which opens This PC and expands to the drives beneath it.
- Files dragged from Explorer onto a pane folder move, copy, or become shortcuts, under the same Ctrl, Shift and Alt rules Explorer uses.
- Settings footer showing the running version and a Download button when a newer release is published.
- Connections tab names both components an SSH mount needs, links each download, and offers the install commands to copy.

### Changed
- Settings are grouped into tabs: Groups, Pane, Hotkeys, Connections and Backup.
- The settings Pane tab is laid out in two columns.
- Search box, App Folders and Recent Apps each have a checkbox and a place in the section order.
- The magnifier sits on the right of the pane's search field, as it does in Explorer's.
- The active profile in settings is marked by a filled Active badge.
- Larger type and more spacing on the Pane, Hotkeys, Connections and Backup tabs.
- Section headers show their expand caret at all times.
- Recent folders open out into their subfolders and line up with every other folder row in the pane.
- Programs carry the name and icon Windows shows for them, which tells side-by-side installs such as Chrome and Chrome Canary apart.
- Deleting a group sends it to the Recycle Bin.
- The mouse wheel scrolls the pane.
- A sideways swipe, a tilt wheel, or Shift with the wheel scrolls the tab strips and the settings profile columns.

### Fixed
- The pane's search box takes the keyboard when it is clicked.
- The search box filters pinned folders and tree rows.
- A heading disappears along with the rows beneath it while a filter is active.

## [3.8.7] - 2026-09-14

### Fixed
- Save and Open dialogs lay out correctly, with the file list, filename box and Save and Cancel buttons in place.
- Save and Open dialogs open faster, with the pane following sooner behind them.
- The pane appears in Save and Open dialogs reliably, including after QuickPane has been running for days.
- Save and Open dialogs keep the size you left them at, instead of growing each time they open.
- The pane is reachable when a dialog opens against the left edge of the screen, and the dialog moves over to make room.
- Ordinary Windows Open and Save dialogs use the pane mode you chose in settings.
- The pane shows up for apps that use the older style of Save dialog, such as IrfanView and Photoshop, sitting against the dialog's left edge.
- Word's Save and Publish dialogs keep their file list and controls visible, with the pane moving to the dialog's left edge.
- Resizing a Save or Open dialog leaves its file list clean, with no leftover pane text painted across the rows.
- The Network section opens Network when you click it.
- Resizing a Save or Open dialog leaves its buttons and bottom row in place, with the pane moving to the dialog's edge.
- Clicking a drive letter in the pane navigates the dialog instead of closing it, and the pane keeps working in that app afterwards.
- Panes sit in the right place and at the right size on a second monitor and on screens at a different scale.
- The group picker opens on the screen you are working on.
- Clicking a folder reaches an Explorer window that is mid-operation.
- QuickPane keeps noticing dialogs and Explorer windows for the whole session.
- Memory use stays steady over a long session.
- The log keeps a month of history without filling up with one repeated line.

## [3.7.0] - 2026-08-13

### Added
- Crash detection with automatic restart, capped at three restarts in ten minutes.
- Start menu shortcut, an optional desktop shortcut, and a "Create desktop shortcut" tray item.
- Troubleshooting submenu in the tray menu, with "Open log folder" and "Restart QuickPane".
- `events.log`, a journal of crashes, restarts, and dialog problems that accumulates across sessions in `%APPDATA%\QuickPane\Logs`.
- Background thread and unobserved task exceptions are recorded.

### Fixed
- Closing QuickPane from the tray menu counted as a crash.
- Save As navigation could report success when the dialog had not moved.
- Clicking a folder did nothing in a Save or Open dialog that exposes no address bar.

## [3.5.1] - 2026-07-11

### Fixed
- Groups could not be reordered within a profile's own list on the settings page, in either the tray window or the sidebar's embedded copy. Dragging a group's grip picked it up and showed a valid drop cursor, but dropping it back into the same list did nothing, because the drop handler only ever moved a group to a different profile column and silently ignored a same-profile drop. Each group row now accepts the drop itself and reorders in place; moving a group to another profile column is unchanged.

### Changed
- The sidebar's gear button now opens the same Settings window the tray icon opens, instead of sliding a second, cramped copy of the settings UI into the sidebar itself. The compact single-column settings layout introduced in 3.1.0 for that embedded copy is removed along with it, since nothing uses it anymore.

## [3.4.1] - 2026-07-06

### Fixed
- System-wide input lag while navigating. Everything that can touch a slow disk, the network, or cross-process COM now runs on one background worker (`WorkQueue`) instead of the UI thread, which shares Explorer's input queue in Inside mode, so a dead network target or a busy Explorer can no longer freeze input across the desktop while CPU sits idle. This covers shortcut resolution, Shell.Application navigation and path queries, the Windows Recent scan, drive detail queries, existence probes, shell file operations from drops, and slow icon extraction.
- Recent tracking no longer installs a global NAMECHANGE hook. That hook fired for nearly every control text change on the desktop and answered each with a cross-process COM enumeration; activation events plus a slow poll now do the same job for a fraction of the cost.
- The Windows Recent folder is scanned newest-first with a resolution budget, so a Recent folder holding hundreds of shortcuts costs only as much as the visible list.
- Pin, group, and recent rows never probe the disk while building. Existence and file-vs-folder facts come from a background probe cache (`PathStatus`); unknown targets render optimistically and correct themselves moments later, dimming exactly like Explorer does when a share is gone.
- Save/Open dialog panes no longer glitch after the dialog is dragged. A pure move fires a location event per pixel but needs no relayout (controls live in client coordinates), and those events used to trip the relayout back-off and permanently stop pane maintenance for that dialog. Back-off now also resets when the dialog really resizes.
- Dialog detection results are cached per window. Foreground changes and sweep passes no longer re-enumerate the child tree of every open dialog in every app (Photoshop's dialogs were enumerated on every focus change), and an unfamiliar picker is logged once instead of every time it takes focus.
- Every message sent into another app's dialog (navigation text, Enter, OK clicks) uses a timeout, so a host app that is busy saving can never hang QuickPane and, through the shared input queue, the shell.
- Unhandled exceptions are now logged to debug.log and dispatcher exceptions are contained, so crashes are visible and one bad event no longer silently kills the tray app. Missed window-destroy events are swept up, so lost hooks no longer leak panes.
- Group reorders are crash-safe. A reorder interrupted midway (locked folder, antivirus, crash) rolls back instead of stranding groups under temp names, and any temp names left by a hard crash are recovered on the next scan.
- Recents and groups change events always arrive on the UI thread, removing a race between the FileSystemWatcher thread and the pane.
- A navigation no longer rebuilds every section of every open sidebar; each section rebuilds only on its own data, coalesced to one rebuild per change burst.
- Settings saves no longer reload the group store (and its FileSystemWatcher) unless the groups folder actually changed.
- Drag-over highlight sticks no more: rows track the active drop target centrally, so highlight always clears when the drag moves on, drops, or leaves the pane.

### Added
- File pins. Files can be pinned everywhere folders can: drop a file on a group, between pins, or on empty section space, or use the new "Add file..." menu item. File pins open the file on click, offer "Open containing folder", and show the file's own icon; recent files can be pinned directly as file pins.
- Drop-intent menu. Dropping a folder (no modifier) onto a pinned folder now asks: Move into, Copy into, Create shortcut inside, Pin to the group, or Cancel, because a silent default was moving folders people meant to pin. Files keep Explorer's silent semantics (move on same drive, copy across), and modifiers always act silently exactly like Explorer: Ctrl copies, Shift moves, Alt or Ctrl+Shift links.
- Dropping files or folders on empty Groups-section space pins them to the last group (creating a "Pinned" group when none exists), and the drag cursor shows the shortcut arrow wherever a drop will pin rather than move.

### Changed
- Drive details (labels, free space, readiness) load from a cached snapshot and refresh in the background on device changes, so an unreachable mapped drive cannot stall pane rebuilds.
- Expanding a folder row enumerates its children on the worker and fills the subtree when ready, so expanding a slow or dead folder cannot freeze input.

## [3.2.15] - 2026-07-05

### Fixed
- White pane on load and toolbar overlap, fixed with a readiness gate: nothing is shifted and the pane stays hidden until the Explorer window is genuinely presented and its toolbar has laid out, with a five-second fallback for windows that never report one.
- Resize lag, fixed by replacing the perpetual 250 Hz enforcer poll with short bursts triggered only when a window first shows its strip, is activated, or attaches; resizes are held purely by location events with nothing polling against them.
- Two regressions were reverted along the way: hand-driving Measure/Arrange/UpdateLayout on the pane's visual root (corrupted the host's layout pipeline), and `SWP_ASYNCWINDOWPOS` on content-host moves (ignored because the reparent attaches input queues, and it broke the move dedup guards).

## [3.1.1] - 2026-06-01

### Added
- Persistent expand/collapse memory. Section headers, groups, and folder subtrees now remember whether they are open, keyed by section type, group folder, and tree path, so the state survives pane rebuilds, profile switches, window switches, and restarts. State is stored in `uistate.txt` in the QuickPane data folder.
- Horizontal scrolling for the profile tab row, so extra profiles stay reachable instead of clipping, using the same wheel handling as the group tabs.

## [3.1.0] - 2026-06-01

### Fixed
- Critical stability fix. File dialog detection now requires the dialog window class (`#32770`). The Windows desktop (Progman/WorkerW) also hosts a `SHELLDLL_DefView`, so the earlier broad match reparented and resized the desktop, which corrupted explorer.exe and took down every Explorer window at once.
- Empty profile columns accept dropped groups, because the card now has a solid fill and is a valid drop target.
- Group rows in the settings page drag from anywhere on the row rather than only the small grip, and the row's delete button is excluded from the drag.

### Added
- Profile tab row beneath the QuickPane title that switches the shown profile, with a "Show profiles tab row" setting and an "Auto-hide (slide out on hover)" setting that mirrors the desktop dock behavior.
- Compact single-column settings layout for the narrow embedded pane, kept separate from the wide multi-column layout used in the tray settings window.
- Profile columns drawn as cards a step lighter than the panel, each with a clear Activate button and an Active label on the shown profile.

## [3.0.0] - 2026-05-31

### Added
- Profiles. Each profile is an independent workspace with its own groups folder, recents count, and sidebar width, and the active profile's values mirror into the live settings the rest of the app reads.
- Profile switching from the tray icon's right-click menu, with a check on the active profile.
- Multi-column profile management in the settings window, with add, remove, and rename for each profile.
- Dragging a group between profile columns to move it, with Ctrl held to drop a copy so the same group can live in more than one profile.
- Resizable settings window.

### Changed
- A settings file from before profiles migrates automatically into "Profile 1" on first load.

## [2.4.0] - 2026-05-30

### Added
- QuickPane attaches to file Open and Save dialogs and honors the selected pane mode. Inside mode shifts every one of the dialog's controls and widens the dialog so nothing overlaps the pane, and beside mode floats a pane against the dialog's edge.
- Dialog navigation by writing the folder path into the File name box and submitting, working with both the classic dialog and the modern common item dialog.

## [2.3.0] - 2026-05-28

### Changed
- The beside-window pane is now an owned window of its Explorer window, so Windows keeps it at that window's z-level, on that window's virtual desktop, and never forces it above other windows. It stays visible when the window loses focus and hides only when the window is minimized or moves to another desktop.

### Added
- Horizontal wheel input scrolls a tab row left and right, while the vertical wheel only ever scrolls the pane.
- All-desktops dock pinning retries after the window has rendered so the pin reliably takes effect.

### Fixed
- Recent reflects folders browsed directly in Explorer, captured through window activation, title changes, and a light periodic check, with a location-URL fallback when the shell folder object returns nothing.

## [2.2.0] - 2026-05-25

### Added
- Native file drag operations. Dragging files from Explorer onto a folder moves on the same drive and copies across drives, with Ctrl to copy, Shift to move, and Alt to create a shortcut, using the shell so progress, conflicts, and undo behave normally.
- Title header with the QuickPane logo and a chevron that collapses or expands the pane in the window modes and toggles auto-hide on the desktop dock.

### Changed
- Helper windows and the dock are tool windows, so QuickPane no longer appears as a blank entry in Alt+Tab.
- The support button reads "Buy me a coffee".

## [2.1.0] - 2026-05-23

### Added
- Optional desktop dock at the left screen edge, registered as an AppBar and independent of the window pane.
- Dock auto-hide that collapses to a thin strip and slides out on hover.
- Setting to show the dock on every virtual desktop.
- Dock clicks navigate the active Explorer window and bring it forward, or open a new window when none is open.

## [2.0.0] - 2026-05-21

### Added
- Beside-window mode that floats a follower pane at the left of each Explorer window without shifting its content, alongside the original inside mode that reparents the pane.
- Off mode for dock-only use.
- Pane mode selector in settings.

## [1.2.0] - 2026-05-18

### Added
- Network and Linux (WSL) as their own sections, each with a visibility checkbox and a proper icon.
- Expandable drives under This PC and expandable folder subtrees throughout, enumerated lazily like the native Explorer tree.

## [1.1.0] - 2026-05-15

### Added
- Group, tab, and pin management with create, rename, and delete.
- Drag to reorder groups, tabs, and pins with a visible drop line, plus a semi-transparent placeholder when reordering tabs.
- Dragging a group onto another merges its tabs, and dragging a tab to empty space makes it a new group.
- A seeded default group on first run so the pane is never empty.

### Changed
- All text entry goes through top-level prompt windows, because the embedded pane cannot take keyboard focus.

## [1.0.0] - 2026-05-12

### Added
- First usable version. A sidebar that reparents into each Explorer window and shifts the window's content to make room.
- Pinned folder groups with horizontally scrollable tabs, where a single-tab group renders like a plain group.
- This PC and Recent sections.
- Settings panel, tray icon, and a "Pin to Quick Pane" folder context-menu verb.
- One-click Inno Setup installer that runs without administrator rights.
