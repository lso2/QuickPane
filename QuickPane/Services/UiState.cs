// UiState.cs
// Purpose: remembers which sections, groups and folder rows are open, where each row of tabs is scrolled to, and the chosen Recent tab.
// Reason: all of it outlives a pane, a profile switch and a restart.
// Defines: UiState.
// Doc: docs/notes/QuickPane/Services/UiState.cs.md
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace QuickPane.Services
{
    /// <summary>
    /// Choices keyed by a stable id. 1 for open and 0 for closed under "section:" and a section type,
    /// "group:" and a group folder, or "tree:" and a folder path. A scroll position under "strip:" and a
    /// group folder or a section. The number of a tab under "tab:recents". Stored as "key|number" lines in
    /// %APPDATA%\QuickPane\uistate.txt.
    /// </summary>
    public static class UiState
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, int> Map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly Timer SaveDue = new Timer(_ => WorkQueue.Post(Save), null, Timeout.Infinite, Timeout.Infinite);
        private const int SaveDelayMs = 400;
        private static readonly object FileGate = new object();
        private static string _file;
        private static bool _loaded;
        private static bool _saveQueued;

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuickPane");
                _file = Path.Combine(dir, "uistate.txt");
                if (File.Exists(_file))
                {
                    foreach (var line in File.ReadAllLines(_file))
                    {
                        int bar = line.LastIndexOf('|'), value;
                        if (bar > 0 && int.TryParse(line.Substring(bar + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                            Map[line.Substring(0, bar)] = value;
                    }
                }
            }
            catch (Exception ex) { Log.Error("uistate load", ex); }
        }

        public static bool GetExpanded(string key, bool dflt = true)
        {
            int? v = Get(key);
            return v.HasValue ? v == 1 : dflt;
        }

        public static void SetExpanded(string key, bool value) { Set(key, value ? 1 : 0); }

        /// <summary>How far a row of tabs is scrolled, or null for one that never was.</summary>
        public static int? GetPosition(string key) { return Get(key); }

        public static void SetPosition(string key, int position) { Set(key, position); }

        /// <summary>The number of the chosen tab, 0 for the first.</summary>
        public static int GetTab(string key) { return Get(key) ?? 0; }

        public static void SetTab(string key, int index) { Set(key, index); }

        private static int? Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            lock (Gate)
            {
                EnsureLoaded();
                int v;
                return Map.TryGetValue(key, out v) ? v : (int?)null;
            }
        }

        private static void Set(string key, int value)
        {
            if (string.IsNullOrEmpty(key)) return;
            lock (Gate)
            {
                EnsureLoaded();
                int was;
                if (Map.TryGetValue(key, out was) && was == value) return;
                Map[key] = value;
                QueueSave();
            }
        }

        /// <summary>Carry the choices of a renamed folder, and of every folder inside it, over to its new
        /// path.</summary>
        public static void Rename(string oldKey, string newKey)
        {
            lock (Gate)
            {
                EnsureLoaded();
                var moved = new List<string>();
                foreach (var key in Map.Keys)
                {
                    if (!key.StartsWith(oldKey, StringComparison.OrdinalIgnoreCase)) continue;
                    if (key.Length == oldKey.Length || key[oldKey.Length] == '\\') moved.Add(key);
                }
                if (moved.Count == 0) return;
                foreach (var key in moved)
                {
                    int v = Map[key];
                    Map.Remove(key);
                    Map[newKey + key.Substring(oldKey.Length)] = v;
                }
                QueueSave();
            }
        }

        // Called with Gate held. The file is written on a background thread, once for a run of changes.
        private static void QueueSave()
        {
            if (_saveQueued) return;
            _saveQueued = true;
            SaveDue.Change(SaveDelayMs, Timeout.Infinite);
        }

        /// <summary>Write a change that is still waiting. Called on exit.</summary>
        public static void Flush()
        {
            bool waiting;
            lock (Gate) waiting = _saveQueued;
            if (waiting) Save();
        }

        private static void Save()
        {
            lock (FileGate)
            {
                List<string> lines;
                lock (Gate)
                {
                    _saveQueued = false;
                    if (_file == null) return;
                    lines = new List<string>(Map.Count);
                    foreach (var kv in Map) lines.Add(kv.Key + "|" + kv.Value.ToString(CultureInfo.InvariantCulture));
                }
                try { TextFile.Replace(_file, lines); }
                catch (Exception ex) { Log.Error("uistate save", ex); }
            }
        }
    }
}
