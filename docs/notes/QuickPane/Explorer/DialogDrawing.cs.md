# DialogDrawing.cs

## Measured on Windows 11 24H2, build 26100.1, 150% scaling, 2026-12-22

Save dialog of a DPI-aware test program, 1300x860, pane 282 px. Each border and the lower right corner dragged 120 steps of 6 px, 1 every 8 ms. A sampler read every control of the dialog about every 2 ms. The numbers are the share of samples with a shown control of the dialog under the pane.

| 3.13.0 | Under the pane | Longest stretch |
|---|---|---|
| Right border | 58.1% | 220 ms |
| Left border | 58.9% | |
| Bottom border | 91.1% | |
| Top border | 93.8% | |
| Lower right corner | 54.9% | |
| Hide Folders | 29.9% | |
| Browse Folders | 32.3% | |

The film of the right border drag had 44 frames with a control drawn over the pane. 3 causes showed in the samples:

- The dialog lays out its controls for the first size of a drag before EVENT_SYSTEM_MOVESIZESTART reaches QuickPane, and that first layout was drawn.
- The "Hide Folders" button is a ToolbarWindow32 directly in the dialog. It handles WM_SETREDRAW itself and keeps WS_VISIBLE, so it drew at the dialog's own place under the pane while the other controls were held.
- While the controls were held at an earlier size, the pane was already told the strip of the new size. See DialogLayout.cs.md.

## The changes

- The drawing is held from the moment the pointer arrives on a sizing edge (Pointed, HoldForEdge), with the same band as Explorer windows (WindowPlace.IsOnSizingEdge). The picture that is due is drawn first. The hold ends when the pointer leaves the edge with the button up.
- Allow takes WS_VISIBLE off a control that still has it after WM_SETREDRAW FALSE and puts it back on WM_SETREDRAW TRUE. A window property marks the controls whose style was taken off here.
- During a series of sizes, controls that the dialog shows again at its own place are held again.

## After the changes, same PC

3 Save runs and 2 Open runs on the final build:

| Drag | Under the pane |
|---|---|
| Right, left, bottom, top border | 0.0% in every run, during the drag and 1 s after release |
| Lower right corner | 0.0% in every run |
| Hide Folders | 0.0% in 3 of 3 runs |
| Browse Folders | 0.1% to 0.7%, longest 10 ms (DUIViewWndClassName) |

The films of the right border drag differ from their first frame only right of the pane: the file list redraws as the dialog gets wider. A run with QuickPane stopped shows the same region changing.

## Rejected alternative

Placing the controls that the dialog shows during a held series at the strip's place at once. The DUIView then appeared at x 0 for a moment, under the pane.
