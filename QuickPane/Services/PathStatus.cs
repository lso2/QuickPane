// PathStatus.cs
// Purpose: cached, background-probed facts about paths: whether each exists and whether it is a file or a folder.
// Reason: the UI thread shares Explorer's input queue and reads only this cache, never the disk.
// Defines: PathStatus.
// Doc: docs/notes/QuickPane/Services/PathStatus.cs.md
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;

namespace QuickPane.Services
{
    /// <summary>
    /// Cached, background-probed path facts (exists / file-vs-folder). The UI reads only this cache
    /// and never touches the disk itself, because probing a dead network target can block for many
    /// seconds and the UI thread shares Explorer's input queue. A path that has never been probed is
    /// reported optimistically (exists, folder unless the leaf has an extension). The probe runs on a
    /// background thread, and a coalesced Changed event is raised on the UI thread when its answer is
    /// different from the one the rows were drawn with.
    /// </summary>
    internal static class PathStatus
    {
        /// <summary>Raised on the UI thread, at most once per 100 ms, after a probe found something other
        /// than what was reported before it. Sections rebuild on it.</summary>
        public static event Action Changed;

        private sealed class Entry
        {
            public bool Exists;
            public bool IsFile;
            public bool Probed;
            public bool InFlight;
            public bool SeedLogged;
            public bool Told;     // an answer about it was given to a caller
            public int Tick;      // completion time of the last probe
            public List<Action<bool>> After;   // work that waits for the probe in flight
        }

        /// <summary>A server, or a drive that is not a fixed disk. Its paths are probed one after the other: a
        /// server that does not answer holds up 1 thread, and never 1 for each path on it.</summary>
        private sealed class Server
        {
            public readonly Queue<string> Due = new Queue<string>();
            public bool Asking;
        }

        private const int TtlMs = 15000;
        private const int RaiseDelayMs = 100;
        private const int SilentMs = 1500;   // a server that is up reports a missing path far sooner
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, Entry> Map =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, bool> LocalRoots =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Server> Servers =
            new Dictionary<string, Server>(StringComparer.OrdinalIgnoreCase);
        private static bool _raiseQueued;

        /// <summary>Cached existence; optimistic true for never-probed paths. Queues a probe.</summary>
        public static bool IsAlive(string path)
        {
            var e = Lookup(path);
            if (e == null) return true;
            lock (Gate) return e.Exists;
        }

        /// <summary>Cached file-vs-folder. A never-probed path answers with the kind its shortcut stored
        /// (SeedKind), or else the extension guess. Queues a probe.</summary>
        public static bool IsFile(string path)
        {
            var e = Lookup(path);
            if (e == null) return false;
            lock (Gate) return e.IsFile;
        }

        /// <summary>Record the file-vs-folder kind a shortcut stored for its target. It answers IsFile until
        /// a probe does. Under the extension guess a folder named "lxx.plexpixel.com" or ".config" counts as
        /// a file, and clicking a pin row counted as a file opens a new window.</summary>
        public static void SeedKind(string path, bool isFile)
        {
            if (string.IsNullOrEmpty(path)) return;
            bool logIt = false;
            lock (Gate)
            {
                Entry e;
                if (!Map.TryGetValue(path, out e))
                {
                    e = new Entry { Exists = true };
                    Map[path] = e;
                }
                if (!e.Probed) e.IsFile = isFile;
                if (!e.SeedLogged && GuessIsFile(path) != isFile) { e.SeedLogged = true; logIt = true; }
            }
            if (logIt)
                Log.Info("'" + path + "': its shortcut stores a " + (isFile ? "file" : "folder") +
                    " and the extension guess says " + (isFile ? "folder" : "file") + ". The shortcut's kind is used.");
        }

        /// <summary>True only when a probe has completed and found the path alive.</summary>
        public static bool ConfirmedAlive(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            lock (Gate)
            {
                Entry e;
                return Map.TryGetValue(path, out e) && e.Probed && e.Exists;
            }
        }

        /// <summary>Queue a check of the path, for a row that is about to be drawn.</summary>
        public static void Touch(string path) { Lookup(path); }

        /// <summary>Hand the answer of a check to work that depends on it. The work runs on the background thread
        /// of that check. An answer that is still fresh is used as it is.</summary>
        public static void AfterCheck(string path, Action<bool> work)
        {
            bool probe = false, exists;
            lock (Gate)
            {
                var e = EntryOf(path);
                exists = e.Exists;
                if (e.InFlight || !IsFresh(e))
                {
                    if (e.After == null) e.After = new List<Action<bool>>();
                    e.After.Add(work);
                    if (e.InFlight) return;
                    probe = e.InFlight = true;
                }
            }
            if (probe) PostProbe(path);
            else PostCheck(path, () => work(exists));
        }

        /// <summary>True for a path on one of this PC's fixed disks. Windows answers from its own drive
        /// table, with no access to the disk or the network.</summary>
        public static bool IsLocalDisk(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
                var root = Path.GetPathRoot(path);
                if (string.IsNullOrEmpty(root)) return false;
                lock (Gate)
                {
                    bool known;
                    if (LocalRoots.TryGetValue(root, out known)) return known;
                }
                bool local = new DriveInfo(root).DriveType == DriveType.Fixed;
                lock (Gate) { LocalRoots[root] = local; }
                return local;
            }
            catch { return false; }
        }

        /// <summary>The path with no slash at the end. A drive root keeps its slash: "D:" on its own means the
        /// folder last used on that drive.</summary>
        public static string WithoutTrailingSlash(string path)
        {
            var trimmed = path.TrimEnd('\\');
            return trimmed.EndsWith(":", StringComparison.Ordinal) ? trimmed + "\\" : trimmed;
        }

        /// <summary>True for a path inside a Linux distro. Reading one starts the distro when it is not running.</summary>
        public static bool InWsl(string path)
        {
            return path != null && (path.StartsWith(@"\\wsl$", StringComparison.OrdinalIgnoreCase) ||
                                    path.StartsWith(@"\\wsl.localhost", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>A drive was added or removed. Which letters are fixed disks is asked for again, and the known
        /// paths on drive letters are checked again.</summary>
        public static void DrivesChanged()
        {
            lock (Gate) LocalRoots.Clear();
            CheckAgain(path => !path.StartsWith(@"\\", StringComparison.Ordinal));
        }

        /// <summary>Check the known paths in these folders again, at any depth. Windows reported that the folders were
        /// made, removed, renamed or changed.</summary>
        public static void FoldersChanged(HashSet<string> folders)
        {
            CheckAgain(path =>
            {
                for (var p = WithoutTrailingSlash(path); p != null; p = ParentOf(p))
                    if (folders.Contains(p)) return true;
                return false;
            });
        }

        /// <summary>Post work that reads this path to the background threads for its kind of volume.</summary>
        public static void PostCheck(string path, Action work)
        {
            if (IsLocalDisk(path)) WorkQueue.PostLocalCheck(work);
            else WorkQueue.PostNetworkCheck(work);
        }

        private static void CheckAgain(Func<string, bool> affected)
        {
            string[] known;
            lock (Gate) { known = new string[Map.Count]; Map.Keys.CopyTo(known, 0); }
            foreach (var path in known)
            {
                if (!affected(path)) continue;
                lock (Gate)
                {
                    var e = EntryOf(path);
                    if (!e.Probed || e.InFlight) continue;
                    e.InFlight = true;
                }
                PostProbe(path);
            }
        }

        // The folder a path is in, or null for a server, a drive root and names that are not paths.
        private static string ParentOf(string path)
        {
            int cut = path.LastIndexOf('\\');
            if (cut < 2) return null;
            if (path[cut - 1] != ':') return path.Substring(0, cut);
            return cut == path.Length - 1 ? null : path.Substring(0, cut + 1);
        }

        // Returns the entry (never probes on the calling thread) and queues a probe when the entry
        // is new or stale. Null for empty paths.
        private static Entry Lookup(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            Entry e;
            bool probe;
            lock (Gate)
            {
                e = EntryOf(path);
                e.Told = true;
                probe = !e.InFlight && !IsFresh(e);
                if (probe) e.InFlight = true;
            }
            if (probe) PostProbe(path);
            return e;
        }

        // Called with Gate held.
        private static Entry EntryOf(string path)
        {
            Entry e;
            if (!Map.TryGetValue(path, out e)) Map[path] = e = new Entry { Exists = true, IsFile = GuessIsFile(path) };
            return e;
        }

        private static bool IsFresh(Entry e) { return e.Probed && Environment.TickCount - e.Tick <= TtlMs; }

        // ---- probing ---------------------------------------------------------

        private static void PostProbe(string path)
        {
            if (IsLocalDisk(path)) { WorkQueue.PostLocalCheck(() => Probe(path)); return; }
            Server server;
            lock (Gate)
            {
                var name = ServerOf(path);
                if (!Servers.TryGetValue(name, out server)) Servers[name] = server = new Server();
                server.Due.Enqueue(path);
                if (server.Asking) return;
                server.Asking = true;
            }
            WorkQueue.PostNetworkCheck(() => ProbeServer(server));
        }

        // "\\server" of a share path, or the root of a drive.
        private static string ServerOf(string path)
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                int end = path.IndexOf('\\', 2);
                return end < 0 ? path : path.Substring(0, end);
            }
            return path.Length < 2 ? path : path.Substring(0, 2);
        }

        private static void ProbeServer(Server server)
        {
            while (true)
            {
                string path;
                lock (Gate)
                {
                    server.Asking = server.Due.Count > 0;
                    if (!server.Asking) return;
                    path = server.Due.Dequeue();
                }
                var clock = Stopwatch.StartNew();
                if (Probe(path) || clock.ElapsedMilliseconds < SilentMs || Directory.Exists(Path.GetPathRoot(path))) continue;

                // It is not reachable. The paths that are due get that answer without a wait for each.
                string[] rest;
                lock (Gate)
                {
                    rest = server.Due.ToArray();
                    server.Due.Clear();
                }
                foreach (var other in rest) Answer(other, false, false);
            }
        }

        private static bool Probe(string path)
        {
            bool exists = false, isFile = false;
            try
            {
                var attr = File.GetAttributes(path); // one syscall answers both questions
                exists = true;
                isFile = (attr & FileAttributes.Directory) == 0;
            }
            catch { exists = false; }
            Answer(path, exists, isFile);
            return exists;
        }

        private static void Answer(string path, bool exists, bool isFile)
        {
            bool changed;
            List<Action<bool>> after;
            lock (Gate)
            {
                var e = EntryOf(path);
                changed = e.Told && (e.Exists != exists || (exists && e.IsFile != isFile));
                e.Exists = exists;
                if (exists) e.IsFile = isFile;
                e.Probed = true;
                e.InFlight = false;
                e.Tick = Environment.TickCount;
                after = e.After;
                e.After = null;
            }
            if (changed) QueueRaise();
            if (after == null) return;
            foreach (var work in after)
            {
                try { work(exists); }
                catch (Exception ex) { Log.Error("work after the check of '" + path + "'", ex); }
            }
        }

        private static void QueueRaise()
        {
            lock (Gate)
            {
                if (_raiseQueued) return;
                _raiseQueued = true;
            }
            WorkQueue.PostUI(() =>
            {
                // Small settle delay so a burst of probe results turns into one rebuild.
                var t = new DispatcherTimer(DispatcherPriority.Loaded)
                { Interval = TimeSpan.FromMilliseconds(RaiseDelayMs) };
                t.Tick += (s, e) =>
                {
                    t.Stop();
                    lock (Gate) { _raiseQueued = false; }
                    var h = Changed;
                    if (h != null) h();
                };
                t.Start();
            });
        }

        private static bool GuessIsFile(string path)
        {
            try
            {
                var trimmed = path.TrimEnd('\\', '/');
                return !string.IsNullOrEmpty(Path.GetExtension(trimmed));
            }
            catch { return false; }
        }
    }
}
