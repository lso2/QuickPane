// SettingsStore.cs
// Purpose: settings.json load, save and migration, with atomic temp-then-replace writes.
// Reason: every saved setting is read and written through one store.
// Defines: SettingsStore.
// Doc: docs/notes/QuickPane/Services/SettingsStore.cs.md
using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using QuickPane.Models;

namespace QuickPane.Services
{
    /// <summary>
    /// Loads and saves settings.json. The file is written on a background thread, as a new file that takes
    /// the old one's place, and a crash during a write leaves the old one intact. Changed is raised after
    /// every save, and open sidebars react live with no Apply button.
    /// </summary>
    public sealed class SettingsStore
    {
        public event EventHandler Changed;

        // Raised when the active profile is switched, added, removed, or renamed, so the app can re-point
        // the group store at the new folder and refresh.
        public event EventHandler ProfilesChanged;

        // Raised continuously while the user drags the pane edge, so every sidebar can relayout live
        // without writing settings.json on each pixel. The final value is persisted on drag release.
        public event EventHandler WidthChangedLive;

        public AppSettings Current { get; private set; }

        public void NotifyWidthLive(int widthPx)
        {
            if (widthPx < 160) widthPx = 160;
            if (widthPx > 400) widthPx = 400;
            Current.SidebarWidthPx = widthPx;
            WidthChangedLive?.Invoke(this, EventArgs.Empty);
        }

        private readonly string _dir;
        private readonly string _file;
        private readonly object _gate = new object();      // guards _toWrite, and is never held during a write
        private readonly object _fileGate = new object();  // 1 write at a time
        private byte[] _toWrite;       // the newest settings that are not in the file yet

        /// <summary>Where a settings file that could not be read was kept, or null. The defaults are in use
        /// then.</summary>
        public string UnreadableCopy { get; private set; }

        public SettingsStore()
            : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuickPane"))
        {
        }

        /// <summary>A store in any folder. Tests round-trip settings in a temp folder with it, and the
        /// person's own settings file is never touched.</summary>
        internal SettingsStore(string dir)
        {
            _dir = dir;
            _file = Path.Combine(_dir, "settings.json");
        }

        /// <summary>Fully expanded groups folder path (environment tokens resolved at read time).</summary>
        public string ExpandedGroupsPath
        {
            get { return Environment.ExpandEnvironmentVariables(Current.GroupsPath); }
        }

        public void Load()
        {
            AppSettings loaded = null;
            try
            {
                Directory.CreateDirectory(_dir);
                if (File.Exists(_file)) loaded = Read(_file);
            }
            catch (Exception ex)
            {
                Log.Error("settings load failed, using defaults", ex);
                KeepUnreadable();
            }
            Use(loaded ?? AppSettings.CreateDefault());
            if (!File.Exists(_file)) Save(); // materialize defaults
        }

        // Editors save the file as UTF-8 with or without a byte order mark, or as UTF-16. ReadAllText takes
        // all of them, and the JSON reader takes only plain UTF-8.
        private static AppSettings Read(string file)
        {
            var text = File.ReadAllText(file);
            if (BreaksOff(text)) throw new InvalidDataException("\"" + file + "\" ends before its last setting.");
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(text)))
                return (AppSettings)new DataContractJsonSerializer(typeof(AppSettings)).ReadObject(ms);
        }

        // The JSON reader accepts a file that ends between 2 settings, and the ones after that point would be
        // lost with the next save.
        private static bool BreaksOff(string json)
        {
            int open = 0;
            bool inString = false, escaped = false;
            foreach (char c in json)
            {
                if (escaped) escaped = false;
                else if (inString && c == '\\') escaped = true;
                else if (c == '"') inString = !inString;
                else if (!inString && (c == '{' || c == '[')) open++;
                else if (!inString && (c == '}' || c == ']')) open--;
            }
            return open != 0 || inString;
        }

        private void Use(AppSettings settings)
        {
            Current = settings;
            Current.Normalize();
            Current.LoadActiveToTop(); // the active profile is the source of truth at load
        }

        // The next save writes the defaults over the file. The profiles and folders in it stay readable in
        // the copy.
        private void KeepUnreadable()
        {
            var copy = Path.Combine(_dir, "settings-unreadable.json");
            try
            {
                File.Copy(_file, copy, true);
                UnreadableCopy = copy;
            }
            catch (Exception ex) { Log.Error("keep the unreadable settings file", ex); }
        }

        public void Save()
        {
            Current.SyncTopToActive(); // persist live top-level edits into the active profile first
            Current.Normalize();
            byte[] bytes;
            using (var ms = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(AppSettings)).WriteObject(ms, Current);
                bytes = Indent(ms.ToArray());
            }
            lock (_gate) _toWrite = bytes;
            WorkQueue.Post(Flush);
            var h = Changed;
            if (h != null) h(this, EventArgs.Empty);
        }

        /// <summary>Write settings that are not in the file yet. Runs on a background thread after a save, and
        /// on exit.</summary>
        public void Flush()
        {
            lock (_fileGate)
            {
                byte[] bytes;
                lock (_gate) bytes = _toWrite;
                if (bytes == null) return;
                try { TextFile.Replace(_file, bytes); }
                catch (Exception ex) { Log.Error("settings save failed", ex); return; }
                lock (_gate) if (ReferenceEquals(_toWrite, bytes)) _toWrite = null;
            }
        }

        // ---- backup / restore -----------------------------------------------
        public void ExportTo(string path)
        {
            Save();
            Flush();
            File.Copy(_file, path, true);
        }

        public bool ImportFrom(string path)
        {
            try
            {
                var loaded = Read(path);
                if (loaded == null) return false;
                Use(loaded);
                SshfsService.Adopt(Current.SshProfiles);
                Save();
                ProfilesChanged?.Invoke(this, EventArgs.Empty);
                return true;
            }
            catch (Exception ex) { Log.Error("settings import failed", ex); return false; }
        }

        // ---- profiles --------------------------------------------------------

        /// <summary>Expanded groups folder for any profile.</summary>
        public string ExpandedGroupsPathFor(Profile p)
        {
            return Environment.ExpandEnvironmentVariables(p != null ? p.GroupsPath : Current.GroupsPath);
        }

        public void SwitchProfile(int index)
        {
            if (Current.Profiles == null || index < 0 || index >= Current.Profiles.Count) return;
            if (index == Current.ActiveProfileIndex) return;
            Current.SyncTopToActive();          // keep the profile we are leaving up to date
            Current.ActiveProfileIndex = index;
            Current.LoadActiveToTop();          // bring the new profile's values forward
            Save();
            ProfilesChanged?.Invoke(this, EventArgs.Empty);
        }

        public Profile AddProfile(string name)
        {
            if (Current.Profiles == null) Current.Profiles = new System.Collections.Generic.List<Profile>();
            if (string.IsNullOrWhiteSpace(name)) name = "Profile " + (Current.Profiles.Count + 1);
            // Each new profile gets its own groups folder so it starts independent.
            string safe = name.Trim();
            foreach (var c in Path.GetInvalidFileNameChars()) safe = safe.Replace(c.ToString(), string.Empty);
            if (string.IsNullOrWhiteSpace(safe)) safe = "Profile" + (Current.Profiles.Count + 1);
            var folder = GroupsFolderFor(safe);
            for (int n = 2; Current.Profiles.Exists(x => string.Equals(x.GroupsPath, folder, StringComparison.OrdinalIgnoreCase)); n++)
                folder = GroupsFolderFor(safe + " (" + n + ")");
            var p = new Profile
            {
                Name = name.Trim(),
                GroupsPath = folder,
                RecentsMaxCount = 15,
                SidebarWidthPx = 220
            };
            Current.Profiles.Add(p);
            Save();
            ProfilesChanged?.Invoke(this, EventArgs.Empty);
            return p;
        }

        private static string GroupsFolderFor(string name)
        {
            return @"%APPDATA%\QuickPane\Profiles\" + name + @"\Groups";
        }

        /// <summary>Remove a profile. The active one stays active. Removing the active one itself shows the
        /// profile that takes its place in the list.</summary>
        public void RemoveProfile(int index)
        {
            if (Current.Profiles == null || Current.Profiles.Count <= 1) return; // always keep one
            if (index < 0 || index >= Current.Profiles.Count) return;
            Current.SyncTopToActive();
            Current.Profiles.RemoveAt(index);
            if (index < Current.ActiveProfileIndex) Current.ActiveProfileIndex--;
            if (Current.ActiveProfileIndex >= Current.Profiles.Count) Current.ActiveProfileIndex = Current.Profiles.Count - 1;
            Current.LoadActiveToTop();
            Save();
            ProfilesChanged?.Invoke(this, EventArgs.Empty);
        }

        public void RenameProfile(int index, string name)
        {
            if (Current.Profiles == null || index < 0 || index >= Current.Profiles.Count) return;
            if (string.IsNullOrWhiteSpace(name)) return;
            Current.Profiles[index].Name = name.Trim();
            Save();
            ProfilesChanged?.Invoke(this, EventArgs.Empty);
        }

        // DataContractJsonSerializer emits compact JSON. A light indent keeps the file
        // hand-editable, which matters because groupsPath is meant to be user editable.
        private static byte[] Indent(byte[] compact)
        {
            var sb = new StringBuilder();
            int depth = 0;
            bool inString = false, escaped = false;
            foreach (char c in Encoding.UTF8.GetString(compact))
            {
                if (inString)
                {
                    sb.Append(c);
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                switch (c)
                {
                    case '"': sb.Append(c); inString = true; break;
                    case '{':
                    case '[': sb.Append(c).Append('\n').Append(' ', ++depth * 2); break;
                    case '}':
                    case ']': sb.Append('\n').Append(' ', --depth * 2).Append(c); break;
                    case ',': sb.Append(c).Append('\n').Append(' ', depth * 2); break;
                    case ':': sb.Append(": "); break;
                    default: sb.Append(c); break;
                }
            }
            return Encoding.UTF8.GetBytes(sb.ToString());
        }
    }
}
