# ExplorerContent.cs

## Reserved space from the moment the pointer is on a sizing edge (GitHub issue #7)

### Measured on Windows 11 24H2, build 26100.1, 150% scaling, 2026-12-22

The 3.13.0 build switched the tabs to reserved space when EVENT_SYSTEM_MOVESIZESTART arrived for the CabinetWClass window. The event reached QuickPane about 22 ms after the button went down. Explorer laid out every tab at full width with its first size step, about 8 ms after that, and the switch finished 30 ms (1 tab) to 94 ms (3 tabs) after the event.

| 3.13.0, top border | Content under the pane | Longest stretch | Broken frames |
|---|---|---|---|
| 1 tab | 0 to 3.2% | 31 ms | 1 of 45 |
| 3 tabs | 9.8% | 94 ms | 3 of 61 |

The left, right and bottom borders and the lower right corner won the race on this PC and measured 0%.

### The change

The tabs switch to reserved space when the pointer arrives in the band along the window's edges, before the button goes down. The band is as wide as SM_CXSIZEFRAME plus SM_CXPADDEDBORDER for the window's DPI, inside the window's rectangle (WindowPlace.IsOnSizingEdge). The pointer's arrival comes from the EVENT_OBJECT_LOCATIONCHANGE hook that ExplorerWatcher already has, with idObject OBJID_CURSOR. The tabs switch back to moved when the pointer leaves the band with the button up.

The state stays as it is while the primary button is down (PointerButton). The first build of the change disarmed on every pointer event, and during a top drag the pointer runs ahead of the border by more than the band. The tabs then flipped between reserved and moved on every step: 49% under the pane with 3 tabs, and Explorer finished the drag 1.1 s after release.

The switch at EVENT_SYSTEM_MOVESIZESTART stays for a drag that starts within the 25 to 50 ms a hover switch takes.

### After the change, same PC

3 runs of each, 120 steps of 6 px every 8 ms, the pointer brought onto the border with 5 SendInput moves and resting 200 ms:

| Border | 1 tab | 3 tabs |
|---|---|---|
| Top | 0% | 0% |
| Left | 0% | 0% |
| Right | 0% | 0% |
| Bottom | 0% | 0% |
| Lower right corner | 0% | 0% |

Every tab was reserved for 100% of each drag. The filmed top drags had 0 frames that differ from the frame before the drag (64 frames with 1 tab, 52 with 3 tabs, every frame Desktop Duplication composed).

On the final build, with the dialog changes in, 1 more run each: every edge 0% with 1 and with 3 tabs, every tab reserved for 100% of each drag, 0 differing frames in the filmed top drags (69 frames with 1 tab, 74 with 3 tabs). MOVESIZESTART reached QuickPane 18 to 19 ms after the button went down, and MOVESIZEEND 35 to 159 ms after release.

Hover alone, 3 tabs: all tabs reserved 25 to 53 ms after the pointer arrives, all moved again 46 to 52 ms after it leaves.

### Rejected alternatives

- Reserved space at all times. Explorer ends the reservation with every folder change, and the content would be under the pane after each navigation until it is reserved again.
- A low-level mouse hook (WH_MOUSE_LL) to switch before the button-down reaches Explorer. It delays every mouse event of the whole system while the switch runs.
- Disarming on every pointer event during a drag. See above.

### Note on SendInput

A single long SendInput jump sometimes brings no cursor location event (1 of 4 single jumps in a test). A hand on a mouse moves in small steps, each with an event. A window left armed by a lost event stays in reserved space, which shows the content at the same place, until the next pointer move.
