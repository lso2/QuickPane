// GroupStore.cs
// Purpose: loads the groups hierarchy (group folders, tab subfolders, .lnk pins) and rescans it when the disk changes.
// Reason: loading, scanning and watching the groups folder is one responsibility; edits, order and cross-profile moves are separate files.
// Defines: GroupStore (owner of the partial set).
// Set: GroupStore.cs, GroupStore.Edits.cs, GroupStore.Order.cs, GroupStore.Profiles.cs.
// Doc: docs/notes/QuickPane/Services/GroupStore.cs.md
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using QuickPane.Models;

namespace QuickPane.Services
{
    /// <summary>
    /// Reads the groups hierarchy. A group is a folder NN_Name. Inside it, each tab is a subfolder
    /// NN_TabName, and a tab's pins are NNN_Name.lnk files in that subfolder.
    ///
    /// Scans and edits run on the groups thread, one at a time, and each holds the disk lock from start to
    /// end. A scan never sees half of an edit.
    /// </summary>
    public sealed partial class GroupStore : IDisposable
    {
        /// <summary>Raised on the UI thread when the groups, tabs, pins or active tabs are different from the
        /// ones last reported.</summary>
        public event Action GroupsChanged;

        /// <summary>The groups of the last scan. A scan replaces the list as a whole.</summary>
        public IReadOnlyList<PinnedGroup> Groups { get { return _groups; } }

        /// <summary>The line of text a pane shows while the groups folder is being looked for or cannot be read. Null
        /// while its groups are on screen.</summary>
        public string Notice { get { return _notice; } }

        private const int RescanDelayMs = 120;
        private const int LongestRetryMs = 60000;
        private static readonly Regex Prefix = new Regex(@"^(\d+)_(.*)$", RegexOptions.Compiled);

        private readonly SettingsStore _settings;
        private readonly object _disk = new object();   // held for a whole scan or edit
        private readonly object _gate = new object();   // guards the fields below that the UI thread shares
        private readonly LinkTargets _links = new LinkTargets();
        private readonly Timer _rescan;
        private volatile List<PinnedGroup> _groups = new List<PinnedGroup>();
        private volatile string _notice;
        private string _groupsOf;        // the folder _groups was read from, or null with a notice on screen
        private string _reported = "";
        private int _failedScans;
        private FileSystemWatcher _watcher;

        public GroupStore(SettingsStore settings)
        {
            _settings = settings;
            _rescan = new Timer(_ => PostScan(Rescan), null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>The groups folder of the active profile. A text in Settings that is not a path is returned as it is,
        /// and no scan finds a folder there.</summary>
        public string Root
        {
            get
            {
                var typed = _settings.ExpandedGroupsPath;
                try { return Path.GetFullPath(typed).TrimEnd('\\'); }
                catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { return typed; }
            }
        }

        /// <summary>Read the groups for the first time, and follow the folder from then on. The folder can be on a
        /// share that does not answer, and this returns before it is read.</summary>
        public void Start()
        {
            ShowLooking();
            PostScan(() =>
            {
                lock (_disk)
                {
                    if (Scan() && _groups.Count == 0) { SeedDefaults(); Scan(); }
                }
                Report();
                InstallWatcher();
            });
        }

        /// <summary>Read the groups folder of the active profile again, after a profile switch or on
        /// request.</summary>
        public void Reload()
        {
            ShowLooking();
            PostScan(() =>
            {
                InstallWatcher();
                Rescan();
            });
        }

        /// <summary>Read the groups without following the folder, for the pin window. GroupsChanged is raised when they
        /// are read, and before that when the folder has to be looked for.</summary>
        public void ReadOnce()
        {
            ShowLooking();
            PostScan(Rescan);
        }

        /// <summary>Read a groups folder that was out of reach again, after a drive was added.</summary>
        public void LookAgain()
        {
            if (_failedScans > 0) ScanAfter(0);
        }

        // A folder on a share or a removable drive can take a while to be found. The groups of the profile before are
        // taken off the screen until then.
        private void ShowLooking()
        {
            var root = Root;
            if (PathStatus.IsLocalDisk(root)) return;
            lock (_gate)
            {
                if (_groupsOf == root) return;
                ShowNotice("Looking for " + root + "...");
            }
            Report();
        }

        // Called with _gate held.
        private void ShowNotice(string notice)
        {
            _groups = new List<PinnedGroup>();
            _groupsOf = null;
            _notice = notice;
        }

        // Run work that starts with a scan of the active groups folder.
        private void PostScan(Action scan)
        {
            var root = Root;
            PostWhenFound(root, found =>
            {
                if (root != Root) return; // another profile is active now, and its scan has been asked for
                if (found) { scan(); return; }
                OutOfReach(root, "it was not found.");
                Report();
                InstallWatcher();
            });
        }

        // Run work on the groups thread that reads a groups folder. A folder that is not on one of this PC's own disks
        // is looked for first, on the threads that wait for servers, and the groups thread stays free in the
        // meantime. A folder that does not exist yet counts as found when its share or drive is.
        private static void PostWhenFound(string root, Action<bool> work)
        {
            if (PathStatus.IsLocalDisk(root)) { WorkQueue.PostGroups(() => work(true)); return; }
            PathStatus.AfterCheck(root, there =>
            {
                var volume = there ? null : VolumeOf(root);
                if (string.IsNullOrEmpty(volume)) WorkQueue.PostGroups(() => work(there));
                else PathStatus.AfterCheck(volume, found => WorkQueue.PostGroups(() => work(found)));
            });
        }

        // The share or drive of a folder, or nothing for a text that is not a full path.
        private static string VolumeOf(string folder)
        {
            try { return Path.GetPathRoot(folder); }
            catch (ArgumentException) { return null; }
        }

        private void Rescan()
        {
            bool wasOutOfReach = _failedScans > 0;
            lock (_disk) Scan();
            Report();
            // The watcher ends when the folder goes out of reach.
            if (wasOutOfReach && _failedScans == 0) InstallWatcher();
        }

        // Tell the panes when something they show is different from the last time they were told.
        private void Report()
        {
            lock (_gate)
            {
                var now = _notice + "\n" + Describe(_groups);
                if (now == _reported) return;
                _reported = now;
            }
            WorkQueue.PostUI(() =>
            {
                var h = GroupsChanged;
                if (h != null) h();
            });
        }

        // Everything a pane draws from a scan, in one string.
        private static string Describe(List<PinnedGroup> groups)
        {
            var sb = new StringBuilder();
            foreach (var g in groups)
            {
                sb.Append(g.FolderPath).Append('|').Append(g.ActiveTab).Append('\n');
                foreach (var t in g.Tabs)
                {
                    sb.Append(t.FolderPath).Append('\n');
                    foreach (var p in t.Items) sb.Append(p.LinkPath).Append('|').Append(p.TargetPath).Append('\n');
                }
            }
            return sb.ToString();
        }

        // ---- scanning --------------------------------------------------------

        // False when the folder could not be read.
        private bool Scan()
        {
            var root = Root;
            List<PinnedGroup> found;
            try { found = ReadGroups(root); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                OutOfReach(root, ex.Message);
                return false;
            }
            if (root != Root) return false; // another profile became active during the scan, and its own one follows
            _failedScans = 0;
            lock (_gate)
            {
                foreach (var g in found) g.ActiveTab = ActiveIndex(g);
                _groups = found;
                _groupsOf = root;
                _notice = null;
            }
            return true;
        }

        // Another scan follows, after a wait that gets longer. Groups of this folder that are on screen stay there.
        private void OutOfReach(string root, string why)
        {
            if (++_failedScans == 1) Log.Info("reading the groups folder \"" + root + "\" failed: " + why);
            ScanAfter(Math.Min(LongestRetryMs, 500 * _failedScans * _failedScans));
            lock (_gate)
            {
                if (_groupsOf != root) ShowNotice(root + " cannot be read.");
            }
        }

        private List<PinnedGroup> ReadGroups(string root)
        {
            int seen;
            lock (_gate) seen = _renames.Count;

            var groups = new List<PinnedGroup>();
            foreach (var dir in Directory.CreateDirectory(root).GetDirectories())
            {
                int order; string name;
                Split(dir.Name, out order, out name);
                CollectLoosePins(dir, name);

                var group = new PinnedGroup { Name = name, FolderPath = dir.FullName, Order = order, RenamesSeen = seen };
                foreach (var sub in dir.GetDirectories()) group.Tabs.Add(ReadTab(sub, seen));
                group.Tabs = group.Tabs.OrderBy(t => t.Order).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

                // An empty group folder shows 1 empty tab with the group's name. Its first pin makes the tab folder.
                if (group.Tabs.Count == 0)
                    group.Tabs.Add(new PinnedTab { Name = name, FolderPath = dir.FullName, IsGroupFolder = true, RenamesSeen = seen });
                groups.Add(group);
            }
            return groups.OrderBy(g => g.Order).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private PinnedTab ReadTab(DirectoryInfo dir, int seen)
        {
            int order; string name;
            Split(dir.Name, out order, out name);
            var tab = new PinnedTab { Name = name, FolderPath = dir.FullName, Order = order, RenamesSeen = seen };
            foreach (var link in dir.GetFiles("*.lnk"))
            {
                bool? isFile;
                var target = _links.Of(link, out isFile);
                Split(Path.GetFileNameWithoutExtension(link.Name), out order, out name);
                tab.Items.Add(new PinnedFolder { DisplayName = name, TargetPath = target, LinkPath = link.FullName, Order = order, RenamesSeen = seen });

                // Whether the target is there is checked in the background, and the rows are drawn from that answer.
                if (target.Length == 0) continue;
                if (isFile.HasValue) PathStatus.SeedKind(target, isFile.Value);
                PathStatus.Touch(target);
            }
            tab.Items = tab.Items.OrderBy(i => i.Order).ThenBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
            return tab;
        }

        // Shortcuts put straight into a group folder, by hand or by an early version, go into a tab.
        private void CollectLoosePins(DirectoryInfo group, string name)
        {
            var loose = group.GetFiles("*.lnk");
            if (loose.Length == 0) return;
            var tab = Path.Combine(group.FullName, "01_" + (string.IsNullOrWhiteSpace(name) ? "Main" : name));
            Directory.CreateDirectory(tab);
            foreach (var link in loose)
            {
                var to = Path.Combine(tab, link.Name);
                if (!File.Exists(to)) Rename(link.FullName, to);
            }
        }

        private static void Split(string raw, out int order, out string name)
        {
            var m = Prefix.Match(raw);
            if (m.Success && int.TryParse(m.Groups[1].Value, out order)) { name = m.Groups[2].Value; return; }
            order = int.MaxValue; name = raw;
        }

        // ---- first run -------------------------------------------------------

        private void SeedDefaults()
        {
            try
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var group = NewFolder(Root, "Library");
                WritePins(NewFolder(group, "Library"), PreparePins(new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    Path.Combine(home, "Downloads"),
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                    Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
                    Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
                }), null);
                WritePins(NewFolder(group, "System"), PreparePins(new[]
                {
                    home,
                    "C:\\",
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
                }), null);
            }
            catch (Exception ex) { Log.Error("seed defaults failed", ex); }
        }

        // ---- watcher ---------------------------------------------------------

        private void InstallWatcher()
        {
            try
            {
                if (_watcher != null) _watcher.Dispose();
                _watcher = null;
                if (_failedScans > 0) return; // the scan that reads the folder again puts it in place
                Directory.CreateDirectory(Root);
                _watcher = new FileSystemWatcher(Root)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
                };
                _watcher.Created += (s, e) => ScanSoon();
                _watcher.Deleted += (s, e) => ScanSoon();
                _watcher.Renamed += (s, e) => ScanSoon();
                _watcher.Changed += (s, e) => ScanSoon();
                // Too many changes at once, or the folder itself was replaced. The watcher stops after this.
                _watcher.Error += (s, e) => Reload();
                _watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex) { Log.Error("group watcher install failed", ex); }
        }

        // A run of file events turns into one scan.
        private void ScanSoon() { ScanAfter(RescanDelayMs); }

        private void ScanAfter(int ms)
        {
            try { _rescan.Change(ms, Timeout.Infinite); }
            catch (ObjectDisposedException) { }
        }

        public void Dispose()
        {
            if (_watcher != null) _watcher.Dispose();
            _rescan.Dispose();
        }
    }
}
