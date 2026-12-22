// GroupSection.Menus.cs
// Purpose: right-click menus and the prompts they open for groups, tabs and pins in the Groups section.
// Reason: menu commands are one responsibility, separate from building rows and from drag and drop.
// Defines: GroupSection (partial): FillGroupMenu, FillTabMenu, FillPinMenu and their helpers.
// Doc: docs/notes/QuickPane/UI/GroupSection.Menus.cs.md
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using WinForms = System.Windows.Forms;
using QuickPane.Models;
using QuickPane.Services;

namespace QuickPane.UI
{
    public partial class GroupSection
    {
        private void FillGroupMenu(ContextMenu menu, GroupBlock block)
        {
            menu.Items.Add(Item("Rename", () => RenameGroup(block)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Add tab", () =>
            {
                var v = TextPrompt.Ask("New tab name", "");
                if (v != null) App.Groups.AddTab(block.Group, v);
            }));
            menu.Items.Add(Item("Add group below", () => AskForGroupAfter(block)));
            menu.Items.Add(Item("Add folder...", () => PinPicked(PickFolder(), block.Tab)));
            menu.Items.Add(Item("Add file...", () => PinPicked(PickFile(), block.Tab)));
            menu.Items.Add(Item("Move up", () => App.Groups.MoveGroup(block.Group, -1)));
            menu.Items.Add(Item("Move down", () => App.Groups.MoveGroup(block.Group, +1)));
            menu.Items.Add(ProfilesItem("Copy to profile", root => App.Groups.CopyGroupTo(block.Group, root)));
            menu.Items.Add(ProfilesItem("Move to profile", root => App.Groups.MoveGroupTo(block.Group, root)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Delete group", () => ConfirmDeleteGroup(block.Group)));
        }

        // An item for each profile with a groups folder of its own. The item is gray when there is no other one.
        private static MenuItem ProfilesItem(string header, Action<string> act)
        {
            var item = new MenuItem { Header = header };
            foreach (var profile in App.Settings.Current.Profiles)
            {
                var root = App.Settings.ExpandedGroupsPathFor(profile);
                if (!App.Groups.IsRoot(root)) item.Items.Add(Item(profile.Name, () => act(root)));
            }
            item.IsEnabled = item.Items.Count > 0;
            return item;
        }

        private void FillTabMenu(ContextMenu menu, GroupBlock block, PinnedTab tab)
        {
            menu.Items.Add(Item("Rename tab", () => RenameTab(tab)));
            menu.Items.Add(new Separator());
            // Pins from these 2 items go into the right-clicked tab. The group menu adds to the tab on
            // screen, and in a group with several tabs it opens from the strip past the last tab.
            menu.Items.Add(Item("Add folder...", () => PinPicked(PickFolder(), tab)));
            menu.Items.Add(Item("Add file...", () => PinPicked(PickFile(), tab)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Move tab left", () => App.Groups.MoveTab(tab, -1)));
            menu.Items.Add(Item("Move tab right", () => App.Groups.MoveTab(tab, +1)));
            menu.Items.Add(Item("Make tab its own group", () => App.Groups.MoveTabToNewGroup(tab)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Delete tab", () => ConfirmDeleteTab(block.Group, tab)));
        }

        private void FillPinMenu(ContextMenu menu, GroupBlock block, FolderTreeNode row, bool isFile)
        {
            var pin = block.Pins[row];
            if (isFile)
            {
                menu.Items.Add(Item("Open file", () => FolderActions.OpenFile(pin.TargetPath)));
                menu.Items.Add(Item("Open containing folder", () => _navigate(Path.GetDirectoryName(pin.TargetPath))));
            }
            else
            {
                FolderActions.AddTo(menu, row, pin.TargetPath, () => { if (PathStatus.IsAlive(pin.TargetPath)) _navigate(pin.TargetPath); });
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Rename", () =>
            {
                var v = TextPrompt.Ask("Rename pin", pin.DisplayName);
                if (v != null) App.Groups.RenamePin(pin, v);
            }));
            menu.Items.Add(Item("Edit path", () => EditPinPath(pin)));
            menu.Items.Add(new Separator());

            var moveTo = new MenuItem { Header = "Move to group" };
            foreach (var g in App.Groups.Groups.Where(x => x.FolderPath != block.Group.FolderPath))
            {
                var dest = g;
                moveTo.Items.Add(Item(GroupStore.DisplayName(dest), () => App.Groups.MovePinToGroup(pin, dest)));
            }
            moveTo.IsEnabled = moveTo.Items.Count > 0;
            menu.Items.Add(moveTo);
            menu.Items.Add(Item("Move up", () => App.Groups.MovePin(pin, -1)));
            menu.Items.Add(Item("Move down", () => App.Groups.MovePin(pin, +1)));
            menu.Items.Add(Item("Copy path", () => Clipboard.SetText(pin.TargetPath)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Remove Shortcut", () => App.Groups.RemovePin(pin)));
            if (!isFile) FolderTreeNode.AddAppDefaultItem(menu, row, pin.TargetPath);
        }

        // ---- commands ----

        /// <summary>
        /// Point a pin somewhere else without removing and re-pinning it. Its name and its place in the group
        /// stay and only its destination changes. The text is taken as typed, because a share that is
        /// offline right now is still the path that was meant.
        /// </summary>
        private static void EditPinPath(PinnedFolder pin)
        {
            var typed = TextPrompt.Ask("Edit path", pin.TargetPath);
            if (typed == null) return;
            typed = typed.Trim().Trim('"');
            if (typed.Length == 0 || typed == pin.TargetPath) return;
            Log.Info("pin \"" + pin.DisplayName + "\" now points at " + typed + ".");
            App.Groups.SetPinTarget(pin, typed);
        }

        private static void AskForGroupAfter(GroupBlock block)
        {
            var v = TextPrompt.Ask("New group name", "");
            if (v != null) App.Groups.CreateGroupAfter(block.Group, v);
        }

        private static void RenameGroup(GroupBlock block)
        {
            if (block.Group.Tabs.Count > 1) { RenameTab(block.Tab); return; }
            var v = TextPrompt.Ask("Rename", block.Tab.Name);
            if (v != null) App.Groups.RenameGroup(block.Group, v);
        }

        private static void RenameTab(PinnedTab tab)
        {
            var v = TextPrompt.Ask("Rename tab", tab.Name);
            if (v != null) App.Groups.RenameTab(tab, v);
        }

        private static void ConfirmDeleteGroup(PinnedGroup group)
        {
            if (Confirmed("group", group.Tabs.Sum(t => t.Items.Count))) App.Groups.DeleteGroup(group);
        }

        private static void ConfirmDeleteTab(PinnedGroup group, PinnedTab tab)
        {
            if (Confirmed("tab", tab.Items.Count)) App.Groups.DeleteTab(group, tab);
        }

        // An empty group or tab is deleted without a question.
        private static bool Confirmed(string what, int pins)
        {
            return pins == 0 || WinForms.MessageBox.Show(
                "Delete this " + what + " and its " + pins + " pin(s)?", "QuickPane",
                WinForms.MessageBoxButtons.YesNo, WinForms.MessageBoxIcon.Warning) == WinForms.DialogResult.Yes;
        }

        // ---- helpers ----

        private static MenuItem Item(string header, Action action)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (s, e) => { try { action(); } catch (Exception ex) { Log.Error("menu action", ex); } };
            return mi;
        }

        private static void PinPicked(string path, PinnedTab tab)
        {
            if (!string.IsNullOrEmpty(path)) App.Groups.AddPin(tab, path);
        }

        private static string PickFolder()
        {
            return FolderPicker.Pick("Pick a folder to pin");
        }

        private static string PickFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Pick a file to pin" };
            PickerPlaces.AddTo(dlg);
            return dlg.ShowDialog() == true ? dlg.FileName : null;
        }
    }
}
