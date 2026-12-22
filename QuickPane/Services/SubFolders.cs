// SubFolders.cs
// Purpose: lists the folders inside a directory the way Explorer shows them: its order and its hidden-item settings.
// Reason: the pane's trees stand in for Explorer's navigation pane.
// Defines: SubFolders.
// Doc: docs/notes/QuickPane/Services/SubFolders.cs.md
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Services
{
    internal static class SubFolders
    {
        private const string ExplorerSettings = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        /// <summary>The folders directly inside a directory, or null when it cannot be read. Background
        /// threads only.</summary>
        public static List<ShellFolders.Entry> List(string path)
        {
            try
            {
                bool hidden, system;
                ReadHiddenSettings(out hidden, out system);
                var list = new List<ShellFolders.Entry>();
                foreach (var d in new DirectoryInfo(path).EnumerateDirectories())
                {
                    // The attributes come with the listing. No folder is opened for them.
                    bool isHidden = (d.Attributes & FileAttributes.Hidden) != 0;
                    bool isSystem = isHidden && (d.Attributes & FileAttributes.System) != 0;
                    if (isHidden && !hidden) continue;
                    if (isSystem && !system) continue;
                    list.Add(new ShellFolders.Entry { Name = d.Name, Path = d.FullName });
                }
                list.Sort((a, b) => NM.StrCmpLogicalW(a.Name, b.Name));
                return list;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Info("listing the folders in '" + path + "' failed: " + ex.Message);
                return null;
            }
        }

        // Hidden is 1 when Explorer shows hidden items. ShowSuperHidden is 1 when it also shows protected
        // operating system files.
        private static void ReadHiddenSettings(out bool hidden, out bool system)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(ExplorerSettings))
            {
                hidden = key != null && Equals(key.GetValue("Hidden"), 1);
                system = hidden && Equals(key.GetValue("ShowSuperHidden"), 1);
            }
        }
    }
}
