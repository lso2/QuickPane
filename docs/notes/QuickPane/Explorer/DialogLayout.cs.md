# DialogLayout.cs

## The pane keeps the strip the controls were placed beside

### Measured on Windows 11 24H2, build 26100.1, 150% scaling, 2026-12-22

During a drag DialogDrawing holds the controls at their place for an earlier size, and they are placed for the new size only when the dialog has finished its own layout. 3.13.0 told the pane the strip of the new size in every pass. When a narrower dialog made the strip smaller, the pane shrank while the controls still showed beside the wider strip, and the area in between showed the dialog's background.

Arrange now tells the pane the strip the controls were last placed beside (_placedStrip). The pane takes the new width in the same pass that places the controls.

Measurements of the dialog drags with this change are in DialogDrawing.cs.md.

## Distances read during the dialog's opening

The controls kept a wrong place for the life of a dialog when the pane attached before the dialog was shown. The cause and the change are in DialogPaneWatcher.cs.md. No change in this file was needed for it.
