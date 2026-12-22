// ShellLink.cs
// Purpose: creates and resolves .lnk shortcuts through IShellLinkW and IPersistFile.
// Reason: pins are real Explorer shortcuts, and the groups folder stays portable and Explorer-native.
// Defines: ShellLink.
// Doc: docs/notes/QuickPane/Services/ShellLink.cs.md
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace QuickPane.Services
{
    /// <summary>
    /// Thin wrapper over IShellLinkW / IPersistFile to create and resolve .lnk files. Pins are
    /// stored as real shortcuts so the groups folder stays portable and Explorer-native.
    /// </summary>
    internal static class ShellLink
    {
        /// <summary>Write a shortcut to a folder or file.</summary>
        public static void Create(string linkPath, string targetPath, string description = null)
        {
            System.IO.File.WriteAllBytes(linkPath, Contents(targetPath, description));
        }

        /// <summary>The contents of a .lnk file for a folder or file. Windows looks the target up here, which
        /// waits when it is on a share that does not answer. Writing the file afterwards does not.</summary>
        public static byte[] Contents(string targetPath, string description)
        {
            IShellLinkW link = (IShellLinkW)new CShellLink();
            IStream stream = null;
            try
            {
                link.SetPath(targetPath);
                if (System.IO.Directory.Exists(targetPath))
                    link.SetWorkingDirectory(targetPath);
                if (!string.IsNullOrEmpty(description))
                    link.SetDescription(description);

                Marshal.ThrowExceptionForHR(CreateStreamOnHGlobal(IntPtr.Zero, true, out stream));
                ((IPersistStream)link).Save(stream, false);

                System.Runtime.InteropServices.ComTypes.STATSTG stat;
                stream.Stat(out stat, 1); // 1 leaves out the name
                var contents = new byte[stat.cbSize];
                stream.Seek(0, 0, IntPtr.Zero);
                stream.Read(contents, contents.Length, IntPtr.Zero);
                return contents;
            }
            finally
            {
                if (stream != null) Marshal.ReleaseComObject(stream);
                Marshal.ReleaseComObject(link);
            }
        }

        /// <summary>Create a shortcut to an executable, with its own icon and the executable's folder as
        /// the working directory. Kept apart from Create because that one targets folders for pins and
        /// sets no icon, whereas a launcher needs both.</summary>
        public static void CreateAppShortcut(string linkPath, string exePath, string description)
        {
            IShellLinkW link = (IShellLinkW)new CShellLink();
            try
            {
                link.SetPath(exePath);
                var dir = System.IO.Path.GetDirectoryName(exePath);
                if (!string.IsNullOrEmpty(dir)) link.SetWorkingDirectory(dir);
                if (!string.IsNullOrEmpty(description)) link.SetDescription(description);
                link.SetIconLocation(exePath, 0);
                link.SetShowCmd(1); // SW_SHOWNORMAL

                var dest = System.IO.Path.GetDirectoryName(linkPath);
                if (!string.IsNullOrEmpty(dest)) System.IO.Directory.CreateDirectory(dest);

                IPersistFile file = (IPersistFile)link;
                file.Save(linkPath, false);
            }
            finally
            {
                Marshal.ReleaseComObject(link);
            }
        }

        /// <summary>
        /// A shortcut's target together with the icon it was told to use. Windows shows a program by its
        /// shortcut's icon, which is not always the first icon inside the executable: Chrome Canary and
        /// Chrome are the same file name with the same first icon, and only the shortcut says which of
        /// the icons inside is the one people recognize.
        /// </summary>
        public static bool ReadTargetAndIcon(string linkPath, out string target, out string iconFile, out int iconIndex)
        {
            target = null; iconFile = null; iconIndex = 0;
            IShellLinkW link = null;
            try
            {
                link = (IShellLinkW)new CShellLink();
                ((IPersistFile)link).Load(linkPath, 0);

                var sb = new StringBuilder(1024);
                var data = new WIN32_FIND_DATAW();
                link.GetPath(sb, sb.Capacity, ref data, SLGP_RAWPATH);
                if (sb.Length == 0) return false;
                target = sb.ToString();

                var ic = new StringBuilder(1024);
                int idx;
                link.GetIconLocation(ic, ic.Capacity, out idx);
                if (ic.Length > 0) { iconFile = ic.ToString(); iconIndex = idx; }
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("read the shortcut '" + linkPath + "'", ex);
                return false;
            }
            finally { if (link != null) Marshal.ReleaseComObject(link); }
        }

        /// <summary>Resolve the target of a .lnk. Returns null if it cannot be read.</summary>
        public static string ResolveTarget(string linkPath)
        {
            bool? storedIsFile;
            return ResolveTarget(linkPath, out storedIsFile);
        }

        /// <summary>Resolve the target of a .lnk and report the file-vs-folder kind the shortcut stored for
        /// it when it was made. The kind comes from the .lnk header, with no disk access to the target, and
        /// is null when the header carries no attributes. Returns null if the shortcut cannot be read.</summary>
        public static string ResolveTarget(string linkPath, out bool? storedIsFile)
        {
            storedIsFile = null;
            IShellLinkW link = (IShellLinkW)new CShellLink();
            try
            {
                IPersistFile file = (IPersistFile)link;
                file.Load(linkPath, 0);
                // No SLR_UPDATE so a missing target does not block resolution or pop UI.
                var sb = new StringBuilder(1024); // room for long paths beyond MAX_PATH
                var data = new WIN32_FIND_DATAW();
                link.GetPath(sb, sb.Capacity, ref data, SLGP_RAWPATH);
                if (data.dwFileAttributes != 0) storedIsFile = (data.dwFileAttributes & FileAttributeDirectory) == 0;
                if (sb.Length > 0) return sb.ToString();

                // Some shortcuts (many in the Recent folder) carry only an item-ID list, so GetPath is
                // empty. Resolve the path from the PIDL instead.
                IntPtr pidl;
                link.GetIDList(out pidl);
                if (pidl != IntPtr.Zero)
                {
                    try
                    {
                        var sb2 = new StringBuilder(1024);
                        if (SHGetPathFromIDListW(pidl, sb2) && sb2.Length > 0) return sb2.ToString();
                    }
                    finally { ILFree(pidl); }
                }
                return string.Empty;
            }
            catch (Exception ex)
            {
                Log.Error("ResolveTarget failed for '" + linkPath + "'", ex);
                return null;
            }
            finally
            {
                Marshal.ReleaseComObject(link);
            }
        }

        private const uint SLGP_RAWPATH = 0x4;
        private const uint FileAttributeDirectory = 0x10;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SHGetPathFromIDListW(IntPtr pidl, [Out] StringBuilder pszPath);

        [DllImport("shell32.dll")]
        private static extern void ILFree(IntPtr pidl);

        [DllImport("ole32.dll")]
        private static extern int CreateStreamOnHGlobal(IntPtr hGlobal, bool deleteOnRelease, out IStream stream);

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class CShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
         Guid("00000109-0000-0000-C000-000000000046")]
        private interface IPersistStream
        {
            void GetClassID(out Guid classId);
            [PreserveSig] int IsDirty();
            void Load(IStream stream);
            void Save(IStream stream, [MarshalAs(UnmanagedType.Bool)] bool clearDirty);
            void GetSizeMax(out long size);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
         Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath,
                ref WIN32_FIND_DATAW pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WIN32_FIND_DATAW
        {
            public uint dwFileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint dwReserved0;
            public uint dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
        }
    }
}
