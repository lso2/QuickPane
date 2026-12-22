// RecentFoldersService.cs
// Purpose: the lists of the Recent section: folders opened in Explorer or the pane, and the items in Windows' own Recent folder, newest first.
// Reason: the lists are built from hundreds of shortcuts, some to shares that no longer answer, and are built on a background thread.
// Defines: RecentKind, RecentFoldersService.
// Doc: docs/notes/QuickPane/Services/RecentFoldersService.cs.md
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32;
using QuickPane.Models;

namespace QuickPane.Services
{
    /// <summary>A tab of the Recent section.</summary>
    public enum RecentKind { All, Folders, Files }

    /// <summary>
    /// Everything runs in order on the recents thread. RecentsChanged is raised on the UI thread, when a
    /// list is different from the last one. Each list has its own rows, up to the profile's recents count.
    /// </summary>
    public sealed class RecentFoldersService : IDisposable
    {
        public event Action RecentsChanged;

        /// <summary>The rows of a tab, newest first.</summary>
        public IReadOnlyList<PinnedFolder> Items(RecentKind kind) { return _lists[(int)kind]; }

        /// <summary>The line of text for a Files tab that stays empty: what stops Windows from recording opened files.
        /// Null when Windows records them.</summary>
        public string FilesNotice { get { return _filesNotice; } }

        /// <summary>A folder opened in Explorer or the pane.</summary>
        private sealed class Visit
        {
            public string Path;
            public DateTime When;   // UTC
        }

        private const int MaxVisits = 50;
        private const int RepeatSeconds = 10;

        private readonly SettingsStore _settings;
        private readonly string _recentDir;       // Windows' own
        private readonly string _visitsFile;
        private readonly List<Visit> _visits = new List<Visit>();   // newest first, for the recents thread
        private readonly LinkTargets _links = new LinkTargets();    // for the recents thread
        private volatile List<PinnedFolder>[] _lists = NewLists();
        private volatile string _filesNotice;
        private int _cap;
        private FileSystemWatcher _watcher;
        private Timer _debounce;
        private int _rescanQueued;                // several requests turn into 1 scan

        private static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        public RecentFoldersService(SettingsStore settings)
            : this(settings, Path.Combine(AppData, @"Microsoft\Windows\Recent"), Path.Combine(AppData, @"QuickPane\recent.txt"))
        {
        }

        /// <summary>The service with other places for its 2 sources. The tests use folders of their own.</summary>
        internal RecentFoldersService(SettingsStore settings, string recentDir, string visitsFile)
        {
            _settings = settings;
            _recentDir = recentDir;
            _visitsFile = visitsFile;
            _cap = settings.Current.RecentsMaxCount;
        }

        private static List<PinnedFolder>[] NewLists()
        {
            return new[] { new List<PinnedFolder>(), new List<PinnedFolder>(), new List<PinnedFolder>() };
        }

        public void Start()
        {
            _settings.Changed += OnSettingsChanged;
            PathStatus.Changed += Rescan;   // a share went away, or it is back
            _debounce = new Timer(_ => Rescan(), null, Timeout.Infinite, Timeout.Infinite);
            WorkQueue.PostRecents(() =>
            {
                LoadVisits();
                Scan();
            });
            try
            {
                if (!Directory.Exists(_recentDir)) return;
                _watcher = new FileSystemWatcher(_recentDir, "*.lnk")
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
                };
                _watcher.Created += OnFsEvent;
                _watcher.Changed += OnFsEvent;
                _watcher.Deleted += OnFsEvent;
                _watcher.Renamed += OnFsEvent;
                _watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                Log.Error("recents watcher failed", ex);
            }
        }

        private void OnFsEvent(object sender, FileSystemEventArgs e)
        {
            _debounce.Change(300, Timeout.Infinite);
        }

        // The number of rows is a setting, and each profile has its own.
        private void OnSettingsChanged(object sender, EventArgs e)
        {
            if (_settings.Current.RecentsMaxCount == _cap) return;
            _cap = _settings.Current.RecentsMaxCount;
            Rescan();
        }

        /// <summary>Queue a scan. Several requests that are still waiting turn into one.</summary>
        public void Rescan()
        {
            if (Interlocked.Exchange(ref _rescanQueued, 1) == 1) return;
            WorkQueue.PostRecents(() =>
            {
                Interlocked.Exchange(ref _rescanQueued, 0);
                Scan();
            });
        }

        // ---- folders opened in Explorer or the pane ----------------------------

        /// <summary>Record a folder that was just opened. Safe to call from any thread.</summary>
        public void RecordNavigation(string path)
        {
            if (string.IsNullOrEmpty(path) || ShellFolders.NeedsShell(path)) return;
            var when = DateTime.UtcNow;
            PathStatus.AfterCheck(path, there =>
            {
                if (there && !PathStatus.IsFile(path)) WorkQueue.PostRecents(() => Record(path, when));
            });
        }

        private void Record(string path, DateTime when)
        {
            path = PathStatus.WithoutTrailingSlash(path);
            // The pane and RecentTracker both report a folder that was opened with a click.
            if (_visits.Count > 0 && Same(_visits[0].Path, path) && (when - _visits[0].When).TotalSeconds < RepeatSeconds) return;

            _visits.RemoveAll(v => Same(v.Path, path));
            int at = _visits.FindIndex(v => v.When <= when);
            _visits.Insert(at < 0 ? _visits.Count : at, new Visit { Path = path, When = when });
            if (_visits.Count > MaxVisits) _visits.RemoveRange(MaxVisits, _visits.Count - MaxVisits);
            SaveVisits();
            Scan();
        }

        // Lines of "path|time". A line without a time is from before 3.13.0. Its folder was opened when the file
        // was written or earlier.
        private void LoadVisits()
        {
            try
            {
                if (!File.Exists(_visitsFile)) return;
                var written = File.GetLastWriteTimeUtc(_visitsFile);
                foreach (var line in File.ReadAllLines(_visitsFile))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    int bar = line.LastIndexOf('|');
                    var visit = new Visit { Path = (bar < 0 ? line : line.Substring(0, bar)).Trim(), When = written };
                    DateTime when;
                    if (bar >= 0 && DateTime.TryParse(line.Substring(bar + 1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out when))
                        visit.When = when;
                    _visits.Add(visit);
                }
            }
            catch (Exception ex) { Log.Error("load the opened folders", ex); }
        }

        private void SaveVisits()
        {
            try { TextFile.Replace(_visitsFile, _visits.Select(v => v.Path + "|" + v.When.ToString("o", CultureInfo.InvariantCulture))); }
            catch (Exception ex) { Log.Error("save the opened folders", ex); }
        }

        // ---- building the lists ------------------------------------------------

        private void Scan()
        {
            List<PinnedFolder>[] found;
            try { found = Build(_settings.Current.RecentsMaxCount); }
            catch (Exception ex)
            {
                Log.Error("recents scan failed", ex);
                return; // the last lists stay
            }
            var notice = ReadFilesNotice();
            bool same = notice == _filesNotice && Describe(found) == Describe(_lists);
            _filesNotice = notice;
            _lists = found;
            if (!same) WorkQueue.PostUI(() => { RecentsChanged?.Invoke(); });
        }

        // The opened folders and Windows' shortcuts are walked together from the newest on, until every list is full.
        private List<PinnedFolder>[] Build(int cap)
        {
            var lists = NewLists();
            var all = lists[(int)RecentKind.All];
            var folders = lists[(int)RecentKind.Folders];
            var files = lists[(int)RecentKind.Files];
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var links = WindowsLinks();
            int v = 0, l = 0;
            while ((v < _visits.Count || l < links.Count) && (folders.Count < cap || files.Count < cap))
            {
                string path;
                bool? isFile = false;
                if (l == links.Count || (v < _visits.Count && _visits[v].When >= links[l].LastWriteTimeUtc)) path = _visits[v++].Path;
                else path = PathStatus.WithoutTrailingSlash(_links.Of(links[l++], out isFile));

                if (path.Length == 0 || !seen.Add(path)) continue;
                bool file;
                if (!IsThere(path, isFile, out file)) continue;
                var row = new PinnedFolder { DisplayName = Leaf(path), TargetPath = path, IsFile = file };
                if (all.Count < cap) all.Add(row);
                var own = file ? files : folders;
                if (own.Count < cap) own.Add(row);
            }
            return lists;
        }

        // A policy and a setting of Windows stop it from adding opened files to its Recent folder.
        private static string ReadFilesNotice()
        {
            if (IsSet(Registry.CurrentUser, @"Policies\Explorer", "NoRecentDocsHistory", 1) ||
                IsSet(Registry.LocalMachine, @"Policies\Explorer", "NoRecentDocsHistory", 1))
                return "Windows records no opened files on this PC. The policy NoRecentDocsHistory is on.";
            if (IsSet(Registry.CurrentUser, @"Explorer\Advanced", "Start_TrackDocs", 0))
                return "Windows records no opened files on this PC. \"Show recently opened items\" is off in its settings.";
            return null;
        }

        private static bool IsSet(RegistryKey root, string key, string name, int value)
        {
            try
            {
                using (var k = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\" + key))
                    return k != null && Equals(k.GetValue(name), value);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException) { return false; }
        }

        private List<FileInfo> WindowsLinks()
        {
            var dir = new DirectoryInfo(_recentDir);
            if (!dir.Exists) return new List<FileInfo>();
            var links = dir.EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            _links.KeepOnly(links);
            return links;
        }

        // A fixed disk is asked now. A share can take many seconds to answer: its last answer is used, and a new
        // one that is different starts another scan.
        private static bool IsThere(string path, bool? storedKind, out bool isFile)
        {
            if (!PathStatus.IsLocalDisk(path))
            {
                if (storedKind.HasValue) PathStatus.SeedKind(path, storedKind.Value);
                isFile = PathStatus.IsFile(path);
                return PathStatus.IsAlive(path);
            }
            isFile = false;
            try { isFile = (File.GetAttributes(path) & FileAttributes.Directory) == 0; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) { return false; }
            return true;
        }

        // What the rows show.
        private static string Describe(List<PinnedFolder>[] lists)
        {
            return string.Join("\n", lists.Select(list => string.Join("|", list.Select(i => i.TargetPath + ">" + i.IsFile))));
        }

        /// <summary>Take an item off every list. Windows' shortcuts to it are removed with it.</summary>
        public void RemoveFromRecents(PinnedFolder item)
        {
            WorkQueue.PostRecents(() =>
            {
                try
                {
                    if (_visits.RemoveAll(v => Same(v.Path, item.TargetPath)) > 0) SaveVisits();
                    foreach (var link in WindowsLinks())
                    {
                        bool? kind;
                        if (Same(PathStatus.WithoutTrailingSlash(_links.Of(link, out kind)), item.TargetPath)) link.Delete();
                    }
                }
                catch (Exception ex) { Log.Error("remove from the recents", ex); }
                Scan();
            });
        }

        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        private static string Leaf(string path)
        {
            var leaf = Path.GetFileName(path);
            return string.IsNullOrEmpty(leaf) ? path : leaf;
        }

        public void Dispose()
        {
            _settings.Changed -= OnSettingsChanged;
            PathStatus.Changed -= Rescan;
            try { _watcher?.Dispose(); } catch { }
            try { _debounce?.Dispose(); } catch { }
        }
    }
}
