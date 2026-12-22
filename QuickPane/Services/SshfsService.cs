// SshfsService.cs
// Purpose: mounts and unmounts SSH folders with sshfs-win, and builds their command lines.
// Reason: the SSH section's connect and disconnect run through one service.
// Defines: SshfsService.
// Doc: docs/notes/QuickPane/Services/SshfsService.cs.md
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using QuickPane.Models;

namespace QuickPane.Services
{
    /// <summary>
    /// Mounts a saved SshProfile as a real Windows drive using SSHFS-Win (which requires WinFsp).
    /// Each mount is one running sshfs.exe process; unmounting is stopping that process. The list of
    /// mounts is in memory only. It is keyed by the connection itself, and a connection can be renamed
    /// while it is connected.
    /// </summary>
    public static class SshfsService
    {
        /// <summary>Raised on the UI thread when a connection is made, ended, or lost.</summary>
        public static event Action MountStatusChanged;

        private const int MountWaitMs = 15000;
        private static readonly object Gate = new object();
        private static readonly Dictionary<SshProfile, Process> Mounts = new Dictionary<SshProfile, Process>();

        private static readonly string[] CandidatePaths =
        {
            @"C:\Program Files\SSHFS-Win\bin\sshfs.exe",
            @"C:\Program Files (x86)\SSHFS-Win\bin\sshfs.exe"
        };

        public static bool IsInstalled()
        {
            return TryFindSshfsExe() != null;
        }

        private static string TryFindSshfsExe()
        {
            foreach (var p in CandidatePaths)
                if (File.Exists(p)) return p;
            return null;
        }

        /// <summary>True while the sshfs process of this connection is running.</summary>
        public static bool IsMounted(SshProfile profile)
        {
            lock (Gate) return profile != null && Mounts.ContainsKey(profile);
        }

        private static void RaiseChanged()
        {
            WorkQueue.PostUI(() =>
            {
                var h = MountStatusChanged;
                if (h != null) h();
            });
        }

        /// <summary>Hand running mounts over to the connections of a restored settings file, by name.</summary>
        public static void Adopt(List<SshProfile> profiles)
        {
            if (profiles == null) return;
            lock (Gate)
            {
                foreach (var old in new List<SshProfile>(Mounts.Keys))
                {
                    var same = profiles.Find(p => string.Equals(p.Name, old.Name, StringComparison.OrdinalIgnoreCase));
                    if (same == null || ReferenceEquals(same, old)) continue;
                    Mounts[same] = Mounts[old];
                    Mounts.Remove(old);
                }
            }
        }

        /// <summary>Full path of the mounted drive root, e.g. "S:\", for use as a sidebar root path.</summary>
        public static string DrivePath(SshProfile profile)
        {
            var letter = (profile.DriveLetter ?? "S:").TrimEnd(':', '\\');
            return letter + @":\";
        }

        /// <summary>Connect on a background thread. onFailed gets a message for the person, on the UI thread,
        /// when the connection was not made.</summary>
        public static void Connect(SshProfile profile, Action<string> onFailed)
        {
            WorkQueue.PostNetworkCheck(() =>
            {
                var problem = Mount(profile);
                if (problem != null) WorkQueue.PostUI(() => onFailed(problem));
            });
        }

        // Returns null when connected, or what went wrong.
        private static string Mount(SshProfile profile)
        {
            var exe = TryFindSshfsExe();
            if (exe == null)
                return "SSHFS-Win is not installed (needs WinFsp + SSHFS-Win from github.com/winfsp).";

            if (IsMounted(profile)) return null; // already connected

            var drive = DrivePath(profile).TrimEnd('\\');
            if (Directory.Exists(drive + @"\") || File.Exists(drive))
                return drive + " is already in use by something else.";

            if (string.IsNullOrWhiteSpace(profile.Hostname)) return "Hostname is required.";
            if (string.IsNullOrWhiteSpace(profile.Username)) return "Username is required.";
            if (profile.AuthMethod == "key" && string.IsNullOrWhiteSpace(profile.PrivateKeyPath))
                return "Private key file is required for key authentication.";

            // -f keeps sshfs in the process that was started. Without it sshfs may carry on in a copy of itself
            // that this list does not know.
            var args = new List<string> { "-f" };
            args.Add(profile.Username + "@" + profile.Hostname + ":" + (string.IsNullOrWhiteSpace(profile.RemotePath) ? "/" : profile.RemotePath));
            args.Add(drive);
            args.Add("-p"); args.Add(profile.Port.ToString());
            args.Add("-o"); args.Add("ServerAliveInterval=" + profile.KeepAliveInterval);
            args.Add("-o"); args.Add("ServerAliveCountMax=" + profile.KeepAliveCountMax);
            args.Add("-o"); args.Add("volname=" + (string.IsNullOrWhiteSpace(profile.Name) ? profile.Hostname : profile.Name));
            if (profile.Reconnect) { args.Add("-o"); args.Add("reconnect"); }
            args.Add("-o"); args.Add("StrictHostKeyChecking=no");

            if (profile.AuthMethod == "key")
            {
                args.Add("-o"); args.Add("IdentityFile=" + profile.PrivateKeyPath);
            }
            else { args.Add("-o"); args.Add("password_stdin"); }

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = profile.AuthMethod == "password",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            psi.Arguments = BuildCommandLine(args);

            try
            {
                var proc = Process.Start(psi);
                if (proc == null) return "sshfs did not start.";
                if (profile.AuthMethod == "password" && !string.IsNullOrEmpty(profile.Password))
                {
                    try { proc.StandardInput.WriteLine(profile.Password); proc.StandardInput.Flush(); } catch { }
                }
                lock (Gate) Mounts[profile] = proc;
                proc.EnableRaisingEvents = true;
                proc.Exited += (s, e) => Forget(proc);
                return WaitForDrive(proc, drive);
            }
            catch (Exception ex)
            {
                Log.Error("sshfs mount", ex);
                return "Mount failed: " + ex.Message;
            }
        }

        // The drive appears a moment after sshfs starts. A refused connection ends sshfs with an exit code.
        private static string WaitForDrive(Process proc, string drive)
        {
            var waited = Stopwatch.StartNew();
            while (waited.ElapsedMilliseconds < MountWaitMs)
            {
                if (proc.WaitForExit(200)) return "sshfs ended with exit code " + proc.ExitCode + " before " + drive + " appeared.";
                if (!Directory.Exists(drive + @"\")) continue;
                RaiseChanged();
                return null;
            }
            RaiseChanged();
            return drive + " did not appear within " + (MountWaitMs / 1000) + " seconds. sshfs is still running.";
        }

        // A lost connection ends the process too, and the pane shows the connection as disconnected.
        private static void Forget(Process proc)
        {
            lock (Gate)
            {
                foreach (var key in new List<SshProfile>(Mounts.Keys))
                    if (ReferenceEquals(Mounts[key], proc)) Mounts.Remove(key);
            }
            RaiseChanged();
        }

        /// <summary>Join arguments into one command line. .NET Framework exposes only the single
        /// Arguments string, so each value is quoted here under the rules the C runtime uses to split it
        /// again, which keeps a key path or a volume name containing spaces intact.</summary>
        internal static string BuildCommandLine(List<string> args)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var a in args)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(Quote(a));
            }
            return sb.ToString();
        }

        private static string Quote(string arg)
        {
            if (arg == null) return "\"\"";
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0) return arg;

            var sb = new System.Text.StringBuilder();
            sb.Append('"');
            for (int i = 0; ; i++)
            {
                int slashes = 0;
                while (i < arg.Length && arg[i] == '\\') { i++; slashes++; }

                if (i == arg.Length)
                {
                    // Trailing backslashes would escape the closing quote, so each one is doubled.
                    sb.Append('\\', slashes * 2);
                    break;
                }
                if (arg[i] == '"')
                {
                    sb.Append('\\', slashes * 2 + 1).Append('"');
                }
                else
                {
                    sb.Append('\\', slashes).Append(arg[i]);
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        /// <summary>Disconnect. The list is updated when the process has ended.</summary>
        public static void Unmount(SshProfile profile)
        {
            Process proc;
            lock (Gate) if (!Mounts.TryGetValue(profile, out proc)) return;
            WorkQueue.PostNetworkCheck(() =>
            {
                try { if (!proc.HasExited) proc.Kill(); }
                catch (Exception ex) { Log.Error("sshfs unmount", ex); }
            });
        }
    }
}
