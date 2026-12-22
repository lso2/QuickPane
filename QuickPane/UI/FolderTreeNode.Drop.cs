// FolderTreeNode.Drop.cs
// Purpose: files and folders dropped from Explorer or another app onto a folder row: the highlight, the question and the operation.
// Reason: a drop on a row follows Explorer's own rules for Ctrl, Shift and Alt, and it asks before it moves a whole folder.
// Defines: FolderTreeNode (partial): AcceptDrops, HighlightDropRow, ClearDropHighlight.
// Doc: docs/notes/QuickPane/UI/FolderTreeNode.Drop.cs.md
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using QuickPane.Services;

namespace QuickPane.UI
{
    internal sealed partial class FolderTreeNode
    {
        private void AcceptDrops()
        {
            _row.AllowDrop = true;
            _row.DragOver += OnFileDragOver;
            _row.DragLeave += OnFileDragLeave;
            _row.Drop += OnFileDrop;
        }

        // One row holds the drop highlight at a time. WPF raises DragLeave after the next row's DragEnter,
        // or skips it when the pointer jumps rows, and the shared field clears the previous row either way.
        private static Border _dropHighlightRow;

        /// <summary>Light one drop target (a folder row or a tab button) and unlight the previous one.</summary>
        internal static void HighlightDropRow(Border row)
        {
            if (_dropHighlightRow != null && !ReferenceEquals(_dropHighlightRow, row))
                _dropHighlightRow.Background = Brushes.Transparent;
            _dropHighlightRow = row;
            if (row != null) row.Background = UiHelpers.AppBrush("ItemActiveBackground");
        }

        /// <summary>Clear any lingering drag-over highlight (safe to call any time).</summary>
        internal static void ClearDropHighlight()
        {
            if (_dropHighlightRow != null) _dropHighlightRow.Background = Brushes.Transparent;
            _dropHighlightRow = null;
        }

        private void OnFileDragOver(object sender, DragEventArgs e)
        {
            // Internal pane drags (pins, groups, tabs) bubble up to the section's handlers.
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var sources = e.Data.GetData(DataFormats.FileDrop) as string[];
            e.Effects = FileDropOps.ComputeEffect(e.AllowedEffects, e.KeyStates, sources, _path);
            if (e.Effects == DragDropEffects.None) ClearDropHighlight();
            else HighlightDropRow(_row);
            e.Handled = true;
        }

        private void OnFileDragLeave(object sender, DragEventArgs e)
        {
            if (ReferenceEquals(_dropHighlightRow, _row)) ClearDropHighlight();
        }

        private void OnFileDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Handled = true;
            ClearDropHighlight();
            _row.Background = Brushes.Transparent;

            var sources = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (sources == null || sources.Length == 0) return;
            var effect = FileDropOps.ComputeEffect(e.AllowedEffects, e.KeyStates, sources, _path);

            // The pane carries out the move itself. A source app that is told "moved" deletes its own copy.
            e.Effects = effect == DragDropEffects.Move ? DragDropEffects.Copy : effect;

            // Ctrl, Shift and Alt act silently, as in Explorer. Files without a key do too: they move on the
            // same drive and copy across drives. A dropped folder without a key could mean "move it in here"
            // or "pin it", and a small menu asks. Telling files from folders reads the disk.
            bool key = (e.KeyStates & (DragDropKeyStates.ControlKey | DragDropKeyStates.ShiftKey | DragDropKeyStates.AltKey)) != 0;
            if (key) { Perform(sources, effect); return; }
            PathStatus.PostCheck(sources[0], () =>
            {
                bool anyFolder = sources.Any(Directory.Exists);
                WorkQueue.PostUI(() =>
                {
                    if (anyFolder) AskAboutFolder(sources);
                    else Perform(sources, effect);
                });
            });
        }

        private void Perform(string[] sources, DragDropEffects effect)
        {
            var into = _path;
            WorkQueue.RunFileOperation(() =>
            {
                FileDropOps.Perform(sources, into, effect);
                ShellChanges.Report(into);
                foreach (var from in sources.Select(Path.GetDirectoryName).Distinct()) ShellChanges.Report(from);
            });
        }

        private void AskAboutFolder(string[] sources)
        {
            var leaf = Path.GetFileName(_path.TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(leaf)) leaf = _path;

            var menu = new ContextMenu();
            var move = MakeItem("Move into \"" + leaf + "\"", () => Perform(sources, DragDropEffects.Move));
            move.FontWeight = FontWeights.SemiBold; // what Explorer does without asking
            menu.Items.Add(move);
            menu.Items.Add(MakeItem("Copy into \"" + leaf + "\"", () => Perform(sources, DragDropEffects.Copy)));
            menu.Items.Add(MakeItem("Create shortcut inside \"" + leaf + "\"", () => Perform(sources, DragDropEffects.Link)));
            if (_pinContext != null && _pinContext.PinHere != null)
                menu.Items.Add(MakeItem("Pin to \"" + _pinContext.GroupName + "\"", () => _pinContext.PinHere(sources)));
            menu.Items.Add(new Separator());
            menu.Items.Add(MakeItem("Cancel", () => { }));

            SidebarControl.SuppressAutoHide = true; // keep the dock open while the menu is up
            menu.Closed += (s, e) => SidebarControl.SuppressAutoHide = false;
            menu.PlacementTarget = _row;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            menu.IsOpen = true;
        }
    }
}
