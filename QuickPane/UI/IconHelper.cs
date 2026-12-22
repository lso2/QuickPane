// IconHelper.cs
// Purpose: puts Windows' own 16 px icons into the pane's rows, from a cache every pane shares.
// Reason: reading an icon touches the disk or the network. A row is drawn with a stock icon first, and its real one is read on a background thread.
// Defines: IconHelper.
// Doc: docs/notes/QuickPane/UI/IconHelper.cs.md
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickPane.Services;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.UI
{
    /// <summary>The Show methods are for the UI thread. Each fills the image at once, from the cache or
    /// with a stock icon, and an icon read later goes into every image that is waiting for it.</summary>
    internal static class IconHelper
    {
        private const int MaxCache = 600;
        private const int DropAtOnce = 100;

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, ImageSource> Cache =
            new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        private static readonly Queue<string> Oldest = new Queue<string>();
        private static readonly Dictionary<string, List<Image>> Waiting =
            new Dictionary<string, List<Image>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The icon of a folder or file. A missing target gets the stock icon for its kind.</summary>
        public static void ShowPathIcon(Image image, string path, bool exists, bool isFile)
        {
            var stock = isFile ? StockFileIcon(path) : StockFolderIcon();
            if (string.IsNullOrEmpty(path) || !exists || PathStatus.InWsl(path)) { image.Source = stock; return; }

            // A share or a removable drive is asked for an icon only after a check has found the path there.
            Action<Action<bool>> post = OnLocalCheck;
            if (!PathStatus.IsLocalDisk(path)) post = work => PathStatus.AfterCheck(path, work);
            Show(image, (isFile ? "f:" : "d:") + path, stock, post, () => ReadShellIcon(path, false, 0));
        }

        /// <summary>The icon Windows shows for a program: the one its Start menu shortcut names, or else the
        /// first one inside the file.</summary>
        public static void ShowAppIcon(Image image, string exePath)
        {
            var pick = AppShortcuts.IconFor(exePath);
            if (pick == null) { ShowPathIcon(image, exePath, true, true); return; }
            Show(image, "a:" + pick.File + "," + pick.Index, StockFileIcon(exePath), OnLocalCheck,
                () => ReadNumberedIcon(pick.File, pick.Index) ?? ReadShellIcon(exePath, false, 0));
        }

        /// <summary>The icon of a shell folder such as This PC or Network.</summary>
        public static void ShowSpecialIcon(Image image, int csidl)
        {
            Show(image, "s:" + csidl, StockFolderIcon(), OnLocalCheck, () => ReadSpecialIcon(csidl));
        }

        private static void OnLocalCheck(Action<bool> work) { WorkQueue.PostLocalCheck(() => work(true)); }

        /// <param name="post">Runs work on a background thread and tells it whether there is an icon to read.</param>
        private static void Show(Image image, string key, ImageSource stock, Action<Action<bool>> post, Func<ImageSource> read)
        {
            lock (Gate)
            {
                ImageSource cached;
                if (Cache.TryGetValue(key, out cached)) { image.Source = cached; return; }

                image.Source = stock;
                List<Image> waiting;
                if (Waiting.TryGetValue(key, out waiting)) { waiting.Add(image); return; }
                Waiting[key] = new List<Image> { image };
            }
            post(there =>
            {
                ImageSource icon = null;
                try { if (there) icon = read(); }
                catch (Exception ex) { Log.Error("read the icon " + key, ex); }

                List<Image> images;
                lock (Gate)
                {
                    if (Waiting.TryGetValue(key, out images)) Waiting.Remove(key);
                    if (icon != null) Put(key, icon);
                }
                if (icon == null || images == null) return;
                WorkQueue.PostUI(() => { foreach (var i in images) i.Source = icon; });
            });
        }

        // Called with Gate held. The oldest icons go first, so a full cache costs a few reads and never all of them.
        private static void Put(string key, ImageSource icon)
        {
            if (!Cache.ContainsKey(key)) Oldest.Enqueue(key);
            Cache[key] = icon;
            if (Cache.Count <= MaxCache) return;
            for (int i = 0; i < DropAtOnce && Oldest.Count > 0; i++) Cache.Remove(Oldest.Dequeue());
        }

        // ---- stock icons: the icon of a kind of file, which Windows gives without reading the file ----

        private static ImageSource StockFolderIcon()
        {
            return Stock("t:folder", "folder", NM.FILE_ATTRIBUTE_DIRECTORY);
        }

        private static ImageSource StockFileIcon(string path)
        {
            string ext = "";
            try { ext = Path.GetExtension(path) ?? ""; } catch (ArgumentException) { }
            return Stock("t:file" + ext, "file" + ext, FileAttributeNormal);
        }

        private static ImageSource Stock(string key, string name, uint attributes)
        {
            lock (Gate)
            {
                ImageSource icon;
                if (Cache.TryGetValue(key, out icon)) return icon;
                icon = ReadShellIcon(name, true, attributes);
                if (icon != null) Put(key, icon);
                return icon;
            }
        }

        // ---- reading ----

        private const uint FileAttributeNormal = 0x80;

        private static ImageSource ReadShellIcon(string path, bool byKind, uint attributes)
        {
            var info = new NM.SHFILEINFO();
            uint flags = NM.SHGFI_ICON | NM.SHGFI_SMALLICON | (byKind ? NM.SHGFI_USEFILEATTRIBUTES : 0);
            var res = NM.SHGetFileInfo(path, attributes, ref info, (uint)Marshal.SizeOf(typeof(NM.SHFILEINFO)), flags);
            return res == IntPtr.Zero ? null : ToImage(info.hIcon);
        }

        private static ImageSource ReadSpecialIcon(int csidl)
        {
            IntPtr pidl;
            if (NM.SHGetSpecialFolderLocation(IntPtr.Zero, csidl, out pidl) != 0 || pidl == IntPtr.Zero) return null;
            try
            {
                var info = new NM.SHFILEINFO();
                var res = NM.SHGetFileInfoPidl(pidl, 0, ref info, (uint)Marshal.SizeOf(typeof(NM.SHFILEINFO)),
                    NM.SHGFI_ICON | NM.SHGFI_SMALLICON | NM.SHGFI_PIDL);
                return res == IntPtr.Zero ? null : ToImage(info.hIcon);
            }
            finally { NM.ILFreePidl(pidl); }
        }

        private static ImageSource ReadNumberedIcon(string file, int index)
        {
            var large = new IntPtr[1];
            var small = new IntPtr[1];
            if (NM.ExtractIconEx(file, index, large, small, 1) <= 0) return null;
            if (small[0] == IntPtr.Zero) return ToImage(large[0]);
            if (large[0] != IntPtr.Zero) NM.DestroyIcon(large[0]);
            return ToImage(small[0]);
        }

        // Frozen, so the UI thread can use an image a background thread made. The handle is released here.
        private static ImageSource ToImage(IntPtr icon)
        {
            if (icon == IntPtr.Zero) return null;
            try
            {
                var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            }
            finally { NM.DestroyIcon(icon); }
        }
    }
}
