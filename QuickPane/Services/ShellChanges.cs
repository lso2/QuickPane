// ShellChanges.cs
// Purpose: passes on what Windows announces about folders and drives: a folder made, removed or renamed, and a drive added or removed.
// Reason: open folder rows and the drive list follow these changes in every pane mode.
// Defines: ShellChanges.
// Doc: docs/notes/QuickPane/Services/ShellChanges.cs.md
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Services
{
    /// <summary>
    /// One hidden window that Windows posts its change notices to. The shell sends a notice for every
    /// folder that Explorer, a file dialog or a drop creates, moves, renames or deletes. No folder is held
    /// open for this, and any folder can be renamed or deleted while the pane shows it.
    /// </summary>
    internal static class ShellChanges
    {
        /// <summary>Raised on the UI thread with a folder whose subfolders changed.</summary>
        public static event Action<string> FolderChanged;

        /// <summary>Raised on the UI thread after a drive was added or removed.</summary>
        public static event Action DrivesChanged;

        private const int WM_DEVICECHANGE = 0x0219;
        private const int WM_SHELLNOTICE = 0x8000 + 0x51;
        private const int PathChars = 4096;
        private const int FolderEvents = NM.SHCNE_MKDIR | NM.SHCNE_RMDIR | NM.SHCNE_RENAMEFOLDER | NM.SHCNE_UPDATEDIR;
        private const int DriveEvents = NM.SHCNE_DRIVEADD | NM.SHCNE_DRIVEREMOVED | NM.SHCNE_MEDIAINSERTED | NM.SHCNE_MEDIAREMOVED;

        private static readonly HashSet<string> Folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static HashSet<string> _items = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static HwndSource _window;
        private static uint _registration;
        private static DispatcherTimer _foldersDue, _drivesDue;

        /// <summary>Start listening. UI thread only.</summary>
        public static void Start()
        {
            if (_window != null) return;

            // A burst of notices, such as an unpacked archive, turns into one refresh.
            _foldersDue = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(40) };
            _foldersDue.Tick += (s, e) => RaiseFolders();
            _drivesDue = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(500) };
            _drivesDue.Tick += (s, e) => RaiseDrives();

            // A hidden top-level window. Message-only windows do not get the WM_DEVICECHANGE broadcast.
            _window = new HwndSource(new HwndSourceParameters("QuickPaneShellChanges")
            {
                Width = 1,
                Height = 1,
                WindowStyle = unchecked((int)NM.WS_POPUP),
                ExtendedWindowStyle = unchecked((int)NM.WS_EX_TOOLWINDOW) // keep it out of Alt+Tab
            });
            _window.AddHook(OnMessage);

            IntPtr desktop;
            NM.SHGetSpecialFolderLocation(IntPtr.Zero, NM.CSIDL_DESKTOP, out desktop);
            try
            {
                var everything = new NM.SHChangeNotifyEntry { pidl = desktop, fRecursive = true };
                _registration = NM.SHChangeNotifyRegister(_window.Handle, NM.SHCNRF_ShellLevel | NM.SHCNRF_NewDelivery,
                    FolderEvents | DriveEvents, WM_SHELLNOTICE, 1, ref everything);
            }
            finally { NM.ILFreePidl(desktop); }
            Log.Info("shell change notices: registration " + _registration + ".");
        }

        public static void Stop()
        {
            if (_window == null) return;
            if (_registration != 0) NM.SHChangeNotifyDeregister(_registration);
            _registration = 0;
            _foldersDue.Stop();
            _drivesDue.Stop();
            _window.Dispose();
            _window = null;
        }

        private static IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_SHELLNOTICE)
            {
                handled = true;
                Receive(wParam, (uint)lParam.ToInt64());
            }
            else if (msg == WM_DEVICECHANGE) DrivesDue();
            return IntPtr.Zero;
        }

        // The notice is a block of shared memory with an event code and up to 2 item ID lists. Windows frees it
        // when this message returns, and the lists are copied before that. Turning them into paths can
        // load a shell extension and is done on a background thread.
        private static void Receive(IntPtr change, uint process)
        {
            IntPtr items;
            int code;
            IntPtr held = NM.SHChangeNotification_Lock(change, process, out items, out code);
            if (held == IntPtr.Zero) return;
            IntPtr first, second;
            try
            {
                first = CopyItem(items, 0);
                second = CopyItem(items, 1);
            }
            finally { NM.SHChangeNotification_Unlock(held); }
            WorkQueue.Post(() => Read(code & 0x7FFFFFFF, TakePath(first), TakePath(second)));
        }

        private static IntPtr CopyItem(IntPtr items, int index)
        {
            IntPtr item = items == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(items, index * IntPtr.Size);
            return item == IntPtr.Zero ? IntPtr.Zero : NM.ILClone(item);
        }

        // The file system path of an item, or null for one that has none. Frees the item.
        private static string TakePath(IntPtr item)
        {
            if (item == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(PathChars);
                return NM.SHGetPathFromIDListEx(item, sb, PathChars, 0) && sb.Length > 0 ? sb.ToString() : null;
            }
            finally { NM.ILFreePidl(item); }
        }

        private static void Read(int code, string first, string second)
        {
            if ((code & DriveEvents) != 0) { WorkQueue.PostUI(DrivesDue); return; }
            if (code == NM.SHCNE_UPDATEDIR) { Report(first); return; }
            if (code == NM.SHCNE_RENAMEFOLDER && first != null && second != null)
                UiState.Rename("tree:" + first, "tree:" + second); // an open folder stays open under its new name
            AddParentOf(first);
            if (code == NM.SHCNE_RENAMEFOLDER) AddParentOf(second);
        }

        private static void AddParentOf(string path)
        {
            if (path == null) return;
            var parent = Path.GetDirectoryName(path.TrimEnd('\\'));
            if (parent == null) WorkQueue.PostUI(DrivesDue); // a drive root: its label changed
            else Note(parent, path);
        }

        /// <summary>Report a folder whose subfolders changed. The app calls this after its own file operations:
        /// Windows' notice of them can take more than half a second to come in. Any thread.</summary>
        public static void Report(string folder)
        {
            if (!string.IsNullOrEmpty(folder)) Note(folder, folder);
        }

        // folder is the one whose subfolders changed, and item is what was made, removed or renamed in it.
        private static void Note(string folder, string item)
        {
            WorkQueue.PostUI(() =>
            {
                Folders.Add(folder);
                _items.Add(PathStatus.WithoutTrailingSlash(item));
                if (!_foldersDue.IsEnabled) _foldersDue.Start();
            });
        }

        private static void RaiseFolders()
        {
            _foldersDue.Stop();
            var changed = new List<string>(Folders);
            Folders.Clear();
            var items = _items;
            _items = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            WorkQueue.PostLocalCheck(() => PathStatus.FoldersChanged(items)); // pins and recent items in them
            var h = FolderChanged;
            if (h == null) return;
            foreach (var folder in changed) h(folder);
        }

        // Each message restarts the wait. One USB stick sends about 5 of them.
        private static void DrivesDue()
        {
            _drivesDue.Stop();
            _drivesDue.Start();
        }

        private static void RaiseDrives()
        {
            _drivesDue.Stop();
            PathStatus.DrivesChanged();
            var h = DrivesChanged;
            if (h != null) h();
        }
    }
}
