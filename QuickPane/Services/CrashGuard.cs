// CrashGuard.cs
// Purpose: the session heartbeat file and the start-up report of how the previous session ended.
// Reason: terminations that never reach a managed handler leave only the heartbeat behind.
// Defines: CrashGuard, CrashGuard.SessionRecord.
// Doc: docs/notes/QuickPane/Services/CrashGuard.cs.md
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

namespace QuickPane.Services
{
    /// <summary>
    /// Records what the running session is doing and decides, on the next start, whether the previous
    /// session ended cleanly.
    ///
    /// The app already logs unhandled managed exceptions, yet the journal shows sessions that simply
    /// stop with no such record, which means the terminations that matter are not reaching a managed
    /// handler at all. Detection therefore cannot live only inside the process: a heartbeat file carries
    /// the last known state to disk every few seconds, the exit path stamps it clean, and whatever reads
    /// it afterwards can tell an orderly exit from a hard kill without needing the dead process.
    ///
    /// Two readers use that file. The next start reports the previous session into events.log, and the
    /// Watchdog companion process reacts the moment the app disappears.
    /// </summary>
    internal static class CrashGuard
    {
        private const string StateFileName = "session.state";
        private const string RestartFileName = "restarts.state";
        private const int CheckMs = 500;
        private const int HeartbeatMs = 60000;

        /// <summary>Name of the mutex the tray instance claims. Held here rather than in App because the
        /// watchdog also tests it to tell a live tray app from its own kind.</summary>
        public const string InstanceMutexName = "QuickPane.SingleInstance.{3D9A2B1C}";

        /// <summary>An auto restart is allowed only if fewer than this many happened in the window
        /// below, so a fault that reappears immediately on launch cannot spin the machine.</summary>
        public const int MaxRestarts = 3;
        public static readonly TimeSpan RestartWindow = TimeSpan.FromMinutes(10);

        private static Thread _beat;
        private static volatile bool _stop;
        private static DateTime _started;
        private static string _stateDir;

        // Only the process that opened the session may stamp the heartbeat clean. Pin mode and the
        // watchdog both reach the same exit path without ever calling BeginSession, and a stamp from
        // either would mark the live tray app's heartbeat as an orderly exit, which is exactly the
        // signal the watchdog reads to decide a crash needs no recovery.
        private static bool _owned;
        private static bool _marked;

        public static string StateDir
        {
            get
            {
                if (_stateDir != null) return _stateDir;
                _stateDir = Log.Folder ?? Path.GetTempPath();
                return _stateDir;
            }
        }

        public static string StatePath { get { return Path.Combine(StateDir, StateFileName); } }
        private static string RestartPath { get { return Path.Combine(StateDir, RestartFileName); } }

        /// <summary>One session's last known state, as read back from the heartbeat file.</summary>
        public sealed class SessionRecord
        {
            public int Pid;
            public string Session = "";
            public string Version = "";
            public DateTime Started;
            public DateTime Beat;
            public string Activity = "";
            public DateTime ActivityAt;
            public bool Clean;
            public bool Valid;
        }

        // ---- startup -------------------------------------------------------

        /// <summary>Read the heartbeat left by the previous run, report it, then take the file over for
        /// this run. Called once, before any other service starts.</summary>
        public static void BeginSession()
        {
            _started = DateTime.Now;
            _owned = true;
            _marked = false;

            var prev = ReadState();
            var windowsStarted = WindowsStartTime();
            if (prev.Valid && !prev.Clean && !IsStillRunning(prev) &&
                prev.Beat > DateTime.MinValue && windowsStarted > prev.Beat)
            {
                // The last heartbeat is older than this Windows start: the session ended when Windows did.
                Log.Event("session",
                    "previous session " + prev.Session + " (pid " + prev.Pid + ", version " + prev.Version +
                    ") ended with Windows. last heartbeat " + Stamp(prev.Beat) + ", Windows started " +
                    Stamp(windowsStarted) + ", last activity \"" + prev.Activity + "\" at " + Stamp(prev.ActivityAt) +
                    ", uptime " + Describe(prev.Beat - prev.Started) + ".");
            }
            else if (prev.Valid && !prev.Clean && !IsStillRunning(prev))
            {
                var gap = prev.Beat > DateTime.MinValue ? (DateTime.Now - prev.Beat) : TimeSpan.Zero;
                Log.Event("crash",
                    "previous session " + prev.Session + " (pid " + prev.Pid + ", version " + prev.Version +
                    ") ended without a clean exit. started " + Stamp(prev.Started) +
                    ", last heartbeat " + Stamp(prev.Beat) + " (" + Math.Round(gap.TotalMinutes, 1) + " min ago)" +
                    ", last activity \"" + prev.Activity + "\" at " + Stamp(prev.ActivityAt) +
                    ", uptime " + Describe(prev.Beat - prev.Started) + ".");
            }
            else if (prev.Valid && prev.Clean)
            {
                Log.Info("previous session " + prev.Session + " exited cleanly at " + Stamp(prev.Beat) + ".");
            }

            Log.Event("session", "started. version " + Log.AppVersion() + ", pid " +
                Process.GetCurrentProcess().Id + ", exe " + (Log.ExePath() ?? "unknown") + ".");

            WriteState(false);
            StartHeartbeat();
        }

        /// <summary>When Windows last started, from the tick count. MinValue when it cannot be read.</summary>
        private static DateTime WindowsStartTime()
        {
            try { return DateTime.Now - TimeSpan.FromMilliseconds(QuickPane.Interop.NativeMethods.GetTickCount64()); }
            catch { return DateTime.MinValue; }
        }

        private static void StartHeartbeat()
        {
            if (_beat != null) return;
            _stop = false;
            _beat = new Thread(HeartbeatLoop) { IsBackground = true, Name = "QuickPaneHeartbeat" };
            _beat.Start();
        }

        // Written when the app does something new, and once a minute in between.
        private static void HeartbeatLoop()
        {
            var written = DateTime.MinValue;
            var lastWrite = Environment.TickCount;
            while (!_stop)
            {
                var at = Log.LastActivityAt;
                if (at != written || Environment.TickCount - lastWrite >= HeartbeatMs)
                {
                    WriteState(false);
                    written = at;
                    lastWrite = Environment.TickCount;
                }
                Thread.Sleep(CheckMs);
            }
        }

        /// <summary>Stamp the heartbeat clean so neither the watchdog nor the next start treats this exit
        /// as a crash. Called from the app's exit path, and again from the tray menu's Restart, so the
        /// second call is a no-op rather than a duplicate journal line.</summary>
        public static void MarkCleanExit()
        {
            if (!_owned || _marked) return;
            _stop = true;
            WriteState(true);
            Log.Event("session", "exited cleanly after " + Describe(DateTime.Now - _started) + ".");
        }

        // ---- heartbeat file -------------------------------------------------

        // Once the clean stamp is written, a beat that was already on its way must not replace it.
        private static readonly object StateGate = new object();

        private static void WriteState(bool clean)
        {
            lock (StateGate)
            {
                if (_marked) return;
                _marked = clean;
                try { WriteStateFile(clean); }
                catch (Exception ex) { Log.Error("write session state", ex); }
            }
        }

        private static void WriteStateFile(bool clean)
        {
            TextFile.Replace(StatePath, new[]
            {
                "pid=" + Process.GetCurrentProcess().Id,
                "session=" + Log.SessionId,
                "version=" + Log.AppVersion(),
                "started=" + Stamp(_started),
                "beat=" + Stamp(DateTime.Now),
                "activity=" + Sanitize(Log.LastActivity),
                "activityAt=" + Stamp(Log.LastActivityAt),
                "clean=" + (clean ? "1" : "0")
            });
        }

        public static SessionRecord ReadState()
        {
            var r = new SessionRecord();
            try
            {
                if (!File.Exists(StatePath)) return r;
                foreach (var raw in File.ReadAllLines(StatePath))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    var key = raw.Substring(0, eq);
                    var val = raw.Substring(eq + 1);
                    switch (key)
                    {
                        case "pid": int.TryParse(val, out r.Pid); break;
                        case "session": r.Session = val; break;
                        case "version": r.Version = val; break;
                        case "started": r.Started = Parse(val); break;
                        case "beat": r.Beat = Parse(val); break;
                        case "activity": r.Activity = val; break;
                        case "activityAt": r.ActivityAt = Parse(val); break;
                        case "clean": r.Clean = val == "1"; break;
                    }
                }
                r.Valid = r.Pid != 0;
            }
            catch (Exception ex) { Log.Error("read session state", ex); }
            return r;
        }

        /// <summary>True while a tray instance holds the single-instance lock. Counting processes named
        /// QuickPane would also count watchdogs and one-shot verbs, whereas only the tray app ever claims
        /// this mutex, so this is the one honest answer to "is QuickPane running".</summary>
        public static bool InstanceHeld()
        {
            try
            {
                using (var m = Mutex.OpenExisting(InstanceMutexName)) { return m != null; }
            }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            catch { return false; }
        }

        /// <summary>True when a live process still holds the recorded pid and looks like QuickPane, which
        /// keeps a recycled pid from being mistaken for the app that wrote the heartbeat.</summary>
        private static bool IsStillRunning(SessionRecord r)
        {
            try
            {
                if (r.Pid == 0) return false;
                var p = Process.GetProcessById(r.Pid);
                return p != null && !p.HasExited &&
                       string.Equals(p.ProcessName, "QuickPane", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // ---- restart budget --------------------------------------------------

        /// <summary>True when another automatic restart is within budget. Recording it is the caller's
        /// job through NoteRestart, so a caller that decides not to restart does not spend the budget.</summary>
        public static bool RestartAllowed(out int recent)
        {
            recent = RecentRestarts().Count;
            return recent < MaxRestarts;
        }

        public static void NoteRestart()
        {
            try
            {
                var list = RecentRestarts();
                list.Add(DateTime.Now);
                var sb = new System.Text.StringBuilder();
                foreach (var t in list) sb.AppendLine(Stamp(t));
                File.WriteAllText(RestartPath, sb.ToString());
            }
            catch (Exception ex) { Log.Error("note restart", ex); }
        }

        private static List<DateTime> RecentRestarts()
        {
            var list = new List<DateTime>();
            try
            {
                if (!File.Exists(RestartPath)) return list;
                var cutoff = DateTime.Now - RestartWindow;
                foreach (var line in File.ReadAllLines(RestartPath))
                {
                    var t = Parse(line);
                    if (t > cutoff) list.Add(t);
                }
            }
            catch { }
            return list;
        }

        // ---- helpers ---------------------------------------------------------

        private static string Stamp(DateTime t)
        {
            return t == DateTime.MinValue ? "" : t.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        }

        private static DateTime Parse(string s)
        {
            DateTime t;
            if (DateTime.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd HH:mm:ss.fff",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return t;
            return DateTime.MinValue;
        }

        public static string Describe(TimeSpan span)
        {
            if (span <= TimeSpan.Zero) return "unknown";
            if (span.TotalMinutes < 1) return Math.Round(span.TotalSeconds) + "s";
            if (span.TotalHours < 1) return Math.Round(span.TotalMinutes) + "m";
            return Math.Round(span.TotalHours, 1) + "h";
        }

        private static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace('\r', ' ').Replace('\n', ' ');
        }
    }
}
