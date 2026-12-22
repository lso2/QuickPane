# Installer.iss

## Hiding Explorer's navigation pane

Explorer keeps the navigation pane's width and whether it is shown in the binary value PageSpaceControlSizer under HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Modules\GlobalSettings\Sizer. Bytes 1 to 4 are the width, and byte 5 is 1 when the pane is shown and 0 when it is hidden. New Explorer windows read it. Windows that are open keep their pane until they are closed. The value is not documented by Microsoft.

Measured on Windows 11 24H2, build 26100.1, 2026-12-22: the value was 3c 00 00 00 01 00 00 00 00 00 00 00 29 02 00 00. A new Explorer window had a visible SysTreeView32. With byte 5 set to 0, a new window had none.

The installer sets byte 5 to 0 only when it is 1, and then writes navpane-hidden.txt in the install folder. The uninstaller sets byte 5 back to 1 only when that file is there. A person who had the pane hidden before keeps it hidden after an uninstall. Install.ps1 and Uninstall.ps1 do the same. A missing value is written as Explorer's default for a new profile with byte 5 at 0.

## Tested on the same PC

| Run | After install | After uninstall |
|---|---|---|
| Setup, 2 rounds | byte 5 = 0, marker written, no tree in a new window | byte 5 = 1, marker gone |
| Setup, pane hidden before | byte 5 = 0, no marker | byte 5 = 0 |
| Install.ps1 and Uninstall.ps1, 7 rounds | byte 5 = 0 | byte 5 = 1 |

Inno's uninstaller hands over to a copy of itself in the temp folder. A test that waits only for unins000.exe starts the next step while the uninstall is still running.
