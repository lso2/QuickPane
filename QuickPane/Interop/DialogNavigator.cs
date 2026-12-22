// DialogNavigator.cs
// Purpose: recognizes file Open/Save dialogs and takes them to a folder.
// Reason: a file dialog is a window of another app, and the Shell automation that drives Explorer does not reach it.
// Defines: DialogNavigator, DialogNavigator.DialogKind.
// Doc: docs/notes/QuickPane/Interop/DialogNavigator.cs.md
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using QuickPane.Services;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Interop
{
    /// <summary>
    /// The folder is written into the dialog's address bar and read back before Enter is pressed. A dialog
    /// that ignored or rewrote the path is named in the journal. Every method that sends something to a
    /// dialog waits for it, and runs on the navigation thread.
    /// </summary>
    internal static class DialogNavigator
    {
        private static IntPtr FindDescendant(IntPtr root, string cls)
        {
            IntPtr found = IntPtr.Zero;
            NM.EnumChildWindows(root, (h, l) =>
            {
                if (NM.ClassOf(h) == cls) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>What kind of file dialog a window is, or that it is too early to tell.</summary>
        public enum DialogKind
        {
            NotReady,   // the controls are still being built, or it is not a file dialog at all
            Modern,     // the common item dialog, which has the address bar of an Explorer window
            Classic     // legacy comdlg32 (GetOpenFileName/GetSaveFileName), e.g. IrfanView
        }

        /// <summary>Tell the kind of a dialog window (#32770) from the controls in it, in 1 pass and with no
        /// message to it.
        ///
        /// Both kinds are recognized by what they have. A File name combo alone does not say which one it is,
        /// and "no modern controls" can mean that they do not exist yet. Large trees are given up on:
        /// Photoshop's dialogs have dozens of controls and are looked at every time one opens.</summary>
        public static DialogKind Classify(IntPtr hwnd)
        {
            if (!NM.IsWindow(hwnd)) return DialogKind.NotReady;

            bool combo = false, shellView = false, directUi = false, addressBar = false;
            int visited = 0;
            NM.EnumChildWindows(hwnd, (h, l) =>
            {
                switch (NM.ClassOf(h))
                {
                    case "ComboBoxEx32": combo = true; break;
                    case "SHELLDLL_DefView": shellView = true; break;
                    case "DUIViewWndClassName": directUi = true; break;
                    case "Address Band Root": addressBar = true; return false; // no other dialog has one
                }
                return ++visited < 256;
            }, IntPtr.Zero);

            if (addressBar || (directUi && (combo || shellView))) return DialogKind.Modern;
            // comdlg32 always has both its File name combo and its file list. Either alone is a dialog that
            // is still being built.
            return combo && shellView && !directUi ? DialogKind.Classic : DialogKind.NotReady;
        }

        /// <summary>Apps whose File name box committed the dialog instead of navigating into the folder.
        /// Their later dialogs never take the fallback route again, so an app that saves on a directory
        /// path can do it at most once and is named in the journal when it does.</summary>
        private static readonly HashSet<string> _committingApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Take a dialog to a folder. True when the dialog went there.</summary>
        public static bool Navigate(IntPtr dlg, string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !NM.IsWindow(dlg)) return false;
                Log.Activity("dialog navigate " + dlg.ToString("X") + " to " + path);

                // A trailing separator makes the string unambiguously a folder, which matters twice over:
                // no dialog can read it as a filename, and the shell rewrites it the moment it consumes
                // the path, which is the signal the navigation is checked against below.
                var typed = path.EndsWith("\\") ? path : path + "\\";

                // The address bar changes the folder without ever touching the File name box, and it cannot
                // trigger a save or pick a folder.
                IntPtr addr = OpenAddressBox(dlg);
                if (addr != IntPtr.Zero) return NavigateByAddressBox(dlg, addr, typed);

                // A classic comdlg32 dialog has no address bar, and its File name box opens a folder.
                if (Classify(dlg) != DialogKind.Classic)
                {
                    Log.Event("dialog", "no usable address bar on the " + Owner(dlg) + " dialog " + dlg.ToString("X") + ".");
                    if (PicksFolders(dlg)) return false; // its OK button picks whatever the box holds
                }
                return NavigateByFileNameBox(dlg, typed);
            }
            catch (Exception ex) { Log.Event("dialog", "navigation failed for '" + path + "'", ex); return false; }
        }

        private static bool NavigateByAddressBox(IntPtr dlg, IntPtr box, string typed)
        {
            if (!WriteAndVerify(box, typed, "address bar")) return false;
            SendEnter(box);
            string after;
            // A path already in the form the shell displays has nothing to rewrite, and the text can be
            // the same after a navigation that worked.
            if (Consumed(box, typed, out after) || IsAlreadyCanonical(typed)) return true;

            Log.Event("glitch", "the " + Owner(dlg) + " dialog " + dlg.ToString("X") + " accepted \"" + typed +
                "\" in its address bar but still held \"" + after + "\" afterwards, so the Enter was ignored and the folder did not change.");
            return false;
        }

        /// <summary>True for a Select Folder dialog. It has a box for a folder name in the place of the File
        /// name combo.</summary>
        private static bool PicksFolders(IntPtr dlg)
        {
            IntPtr box = NM.GetDlgItem(dlg, FolderNameBox);
            return box != IntPtr.Zero && NM.IsWindowVisible(box) && NM.ClassOf(box) == "Edit";
        }

        private const int FolderNameBox = 0x480; // edt1 in dlgs.h

        /// <summary>Write a folder path into the File name box and submit it. A dialog opens the folder when
        /// the text names one, which the trailing separator guarantees. An app that commits anyway is
        /// remembered by name and never offered this route a second time.</summary>
        private static bool NavigateByFileNameBox(IntPtr dlg, string typed)
        {
            var owner = Owner(dlg);
            if (_committingApps.Contains(owner))
            {
                Log.Event("dialog", "the File name box route is not offered to " + owner +
                    " because its dialog committed on a folder path earlier this session, so \"" +
                    typed + "\" was skipped.");
                return false;
            }

            IntPtr edit = FindFileNameEdit(dlg);
            if (edit == IntPtr.Zero)
            {
                Log.Event("dialog", "the " + owner + " dialog " + dlg.ToString("X") +
                    " exposed no File name box, so \"" + typed + "\" was not opened.");
                return false;
            }

            if (!WriteAndVerify(edit, typed, "File name box")) return false;

            IntPtr ok = NM.GetDlgItem(dlg, NM.IDOK);
            if (ok != IntPtr.Zero) SendTimeout(ok, NM.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
            else SendEnter(edit);

            // A dialog that closed rather than moved treated the folder path as a filename, so the app is
            // recorded and its dialogs keep to the address bar from here on.
            for (int i = 0; i < 8; i++)
            {
                Thread.Sleep(100);
                if (!NM.IsWindow(dlg))
                {
                    _committingApps.Add(owner);
                    Log.Event("glitch", "the " + owner + " dialog closed on the folder path \"" + typed +
                        "\" rather than opening it, so that app keeps to the address bar for the rest of " +
                        "this session.");
                    return false;
                }
            }
            return true;
        }

        /// <summary>True when the shell displays this path exactly as written, so an unchanged address
        /// bar after Enter says nothing about whether the navigation happened. A drive root is the whole
        /// of this case in practice: "D:\\" is already canonical, while a deeper path has its trailing
        /// separator stripped on the way in.</summary>
        private static bool IsAlreadyCanonical(string typed)
        {
            return !string.IsNullOrEmpty(typed) && typed.Length == 3 &&
                   typed[1] == ':' && typed[2] == '\\' && char.IsLetter(typed[0]);
        }

        /// <summary>True once the control no longer holds the exact string that was written. The shell
        /// rewrites a path it accepts, so an untouched string means the Enter was never acted on. The
        /// value seen last is handed back so a rejection can be recorded with what the control really
        /// held rather than only that it failed.</summary>
        private static bool Consumed(IntPtr hwnd, string typed, out string after)
        {
            after = typed;
            for (int waited = 0; waited < ConsumeMs; waited += PollMs)
            {
                Thread.Sleep(PollMs);
                if (!NM.IsWindow(hwnd)) { after = "(gone)"; return true; }
                var got = ReadText(hwnd);
                if (got == null) continue;
                after = got;
                if (!string.Equals(got, typed, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private const int PollMs = 15;
        private const int ConsumeMs = 1000;

        // All sends into a foreign dialog use a timeout. The app may be busy (Photoshop writing a file), and
        // the next folder click waits for this one.
        private const uint SendTimeoutMs = 1500;

        /// <summary>Write text into a foreign control and read it back. A dialog that rejects the write,
        /// rewrites it, or is too busy to answer is recorded by name rather than being treated as a
        /// successful navigation, which is what made Save As look intermittent.</summary>
        private static bool WriteAndVerify(IntPtr hwnd, string text, string what)
        {
            IntPtr result;
            var sent = NM.SendMessageTimeoutBuffer(hwnd, NM.WM_SETTEXT, IntPtr.Zero, new StringBuilder(text),
                NM.SMTO_ABORTIFHUNG, SendTimeoutMs, out result);
            if (sent == IntPtr.Zero)
            {
                Log.Event("dialog", what + " did not answer within " + SendTimeoutMs +
                    " ms, so the path was not written.");
                return false;
            }

            var got = ReadText(hwnd);
            if (got == null)
            {
                Log.Event("dialog", what + " accepted the path but would not report its text back, so the navigation was not confirmed.");
                return false;
            }

            var want = text.TrimEnd('\\');
            if (string.Equals(got.TrimEnd('\\'), want, StringComparison.OrdinalIgnoreCase)) return true;

            Log.Event("dialog", what + " holds \"" + got + "\" after being sent \"" + text +
                "\", so the write did not take.");
            return false;
        }

        private static string ReadText(IntPtr hwnd)
        {
            try
            {
                IntPtr len;
                if (NM.SendMessageTimeout(hwnd, NM.WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero,
                        NM.SMTO_ABORTIFHUNG, SendTimeoutMs, out len) == IntPtr.Zero) return null;

                int chars = len.ToInt32();
                if (chars <= 0) return string.Empty;
                if (chars > 4096) chars = 4096;

                var sb = new StringBuilder(chars + 1);
                IntPtr copied;
                if (NM.SendMessageTimeoutBuffer(hwnd, NM.WM_GETTEXT, new IntPtr(sb.Capacity), sb,
                        NM.SMTO_ABORTIFHUNG, SendTimeoutMs, out copied) == IntPtr.Zero) return null;
                return sb.ToString();
            }
            catch { return null; }
        }

        private static void SendTimeout(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam)
        {
            IntPtr result;
            NM.SendMessageTimeout(hwnd, msg, wParam, lParam,
                NM.SMTO_ABORTIFHUNG, SendTimeoutMs, out result);
        }

        // Press Enter inside a path box. Sending the key directly to the edit lets the address bar (or the
        // modern File name combo) navigate into a directory without committing the dialog.
        private static void SendEnter(IntPtr edit)
        {
            SendTimeout(edit, NM.WM_KEYDOWN, new IntPtr(NM.VK_RETURN), IntPtr.Zero);
            SendTimeout(edit, NM.WM_CHAR, new IntPtr(NM.VK_RETURN), IntPtr.Zero);
            SendTimeout(edit, NM.WM_KEYUP, new IntPtr(NM.VK_RETURN), IntPtr.Zero);
        }

        /// <summary>The address bar's path box. A dialog shows the folders as buttons and creates the box when
        /// the empty end behind the last button is clicked.</summary>
        private static IntPtr OpenAddressBox(IntPtr dlg)
        {
            IntPtr box = FindAddressEdit(dlg);
            if (box != IntPtr.Zero) return box;
            IntPtr parent = FindDescendant(dlg, "Breadcrumb Parent");
            IntPtr buttons = parent == IntPtr.Zero ? IntPtr.Zero : NM.FindWindowEx(parent, IntPtr.Zero, "ToolbarWindow32", null);
            NM.RECT r;
            if (buttons == IntPtr.Zero || !NM.IsWindowVisible(buttons) || !NM.GetWindowRect(buttons, out r)) return IntPtr.Zero;

            double scale = NM.ScaleOf(buttons);
            int x = (int)(r.Width / scale) - 4, y = (int)(r.Height / scale) / 2;
            var at = new IntPtr((y << 16) | (x & 0xFFFF));
            NM.PostMessage(buttons, NM.WM_LBUTTONDOWN, new IntPtr(1), at);
            NM.PostMessage(buttons, NM.WM_LBUTTONUP, IntPtr.Zero, at);
            for (int waited = 0; waited < OpenBoxMs && box == IntPtr.Zero; waited += PollMs)
            {
                Thread.Sleep(PollMs);
                box = FindAddressEdit(dlg);
            }
            return box;
        }

        private const int OpenBoxMs = 1000;

        /// <summary>The path box under "Address Band Root". Only an enabled Edit with real width counts,
        /// because the band also has collapsed and placeholder edits that swallow a write and report
        /// nothing back.</summary>
        private static IntPtr FindAddressEdit(IntPtr dlg)
        {
            IntPtr band = FindDescendant(dlg, "Address Band Root");
            if (band == IntPtr.Zero) return IntPtr.Zero;

            IntPtr best = IntPtr.Zero;
            int bestWidth = 0;
            NM.EnumChildWindows(band, (h, l) =>
            {
                if (NM.ClassOf(h) != "Edit") return true;
                if (!NM.IsWindowEnabled(h)) return true;
                NM.RECT r;
                if (!NM.GetWindowRect(h, out r)) return true;
                if (r.Width <= bestWidth) return true;
                bestWidth = r.Width;
                best = h;
                return true;
            }, IntPtr.Zero);

            return bestWidth >= 40 ? best : IntPtr.Zero;
        }

        // The File name box: an Edit in a ComboBox, which is in a ComboBoxEx32 in some dialogs. The address
        // bar has a path box built the same way, and a path written there followed by OK would save the file.
        private static IntPtr FindFileNameEdit(IntPtr dlg)
        {
            IntPtr band = FindDescendant(dlg, "Address Band Root");
            IntPtr found = IntPtr.Zero;
            NM.EnumChildWindows(dlg, (h, l) =>
            {
                if (NM.ClassOf(h) != "ComboBox" || (band != IntPtr.Zero && NM.IsChild(band, h))) return true;
                found = NM.FindWindowEx(h, IntPtr.Zero, "Edit", null); // the file type list has none
                return found == IntPtr.Zero;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>Process name of the app a dialog belongs to, such as "brave".</summary>
        public static string Owner(IntPtr hwnd)
        {
            var exe = NM.ExePathOf(hwnd);
            if (string.IsNullOrEmpty(exe)) return "unknown";
            var name = System.IO.Path.GetFileName(exe);
            return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
        }
    }
}
