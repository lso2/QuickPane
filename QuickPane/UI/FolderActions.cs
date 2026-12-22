// FolderActions.cs
// Purpose: what a row can do with its folder or file besides showing it in place: a new tab, a new window, the file's program.
// Reason: pins, recents, drives and tree rows have the same menu items and the same middle-click.
// Defines: FolderActions.
// Doc: docs/notes/QuickPane/UI/FolderActions.cs.md
using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using QuickPane.Interop;
using QuickPane.Services;

namespace QuickPane.UI
{
    /// <summary>For the UI thread. Every action runs on a background thread. Starting a program or driving
    /// Explorer can take seconds.</summary>
    internal static class FolderActions
    {
        /// <summary>Open a folder and leave the one on screen as it is: in a new tab of the pane's own Explorer
        /// window, or in a new window where Explorer has no tabs.</summary>
        public static void OpenBeside(DependencyObject row, string path)
        {
            ExplorerTabs.Open(WindowOf(row), path);
        }

        /// <summary>Add the menu items that open a folder.</summary>
        /// <param name="open">Shows the folder in place.</param>
        public static void AddTo(ContextMenu menu, DependencyObject row, string path, Action open)
        {
            menu.Items.Add(Item("Open", open));
            var window = WindowOf(row);
            if (ExplorerTabs.Has(window)) menu.Items.Add(Item("Open in new tab", () => ExplorerTabs.Open(window, path)));
            menu.Items.Add(Item("Open in new window", () => ExplorerNavigator.OpenNewWindow(path)));
        }

        /// <summary>Open a file with its program.</summary>
        public static void OpenFile(string path)
        {
            WorkQueue.RunFileOperation(() =>
            {
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
                catch (Exception ex) { Log.Error("open '" + path + "'", ex); }
            });
        }

        private static IntPtr WindowOf(DependencyObject row)
        {
            var pane = SidebarControl.Owning(row);
            return pane == null ? IntPtr.Zero : pane.HostWindow;
        }

        private static MenuItem Item(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (s, e) => action();
            return item;
        }
    }
}
