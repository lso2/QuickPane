// DriveService.cs
// Purpose: the list of fixed, removable and network drives for the This PC row, read on a background thread.
// Reason: a sleeping disk or a mapped drive whose server is gone holds up a drive query for seconds.
// Defines: DriveItem, DriveService.
// Doc: docs/notes/QuickPane/Services/DriveService.cs.md
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace QuickPane.Services
{
    public sealed class DriveItem
    {
        public string Letter { get; set; }      // "C:"
        public string RootPath { get; set; }     // "C:\"
        public string Label { get; set; }        // volume label or a sensible default
        public bool IsNetwork { get; set; }
        public bool IsRemovable { get; set; }
        public bool Ready { get; set; }
        public long TotalBytes { get; set; }
        public long FreeBytes { get; set; }

        public double UsedFraction
        {
            get
            {
                if (TotalBytes <= 0) return 0;
                var used = (double)(TotalBytes - FreeBytes) / TotalBytes;
                return used < 0 ? 0 : (used > 1 ? 1 : used);
            }
        }
    }

    /// <summary>The pane reads the last list and never waits for a drive. A refresh runs on a background
    /// thread, and Refreshed is raised when a drive came, went or changed its name.</summary>
    public sealed class DriveService
    {
        /// <summary>Raised on the UI thread when the list is different from the one shown before.</summary>
        public event Action Refreshed;

        private readonly object _gate = new object();
        private volatile List<DriveItem> _drives = new List<DriveItem>();
        private bool _refreshing, _refreshAgain;

        /// <summary>The drives found by the last refresh.</summary>
        public List<DriveItem> GetDrives() { return _drives; }

        /// <summary>The newest facts about one drive, for its tooltip, or null when it is gone.</summary>
        public DriveItem Find(string rootPath)
        {
            return _drives.FirstOrDefault(d => string.Equals(d.RootPath, rootPath, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Query every drive again on a background thread. A request that arrives during a query
        /// runs one more after it.</summary>
        public void RefreshAsync()
        {
            lock (_gate)
            {
                if (_refreshing) { _refreshAgain = true; return; }
                _refreshing = true;
            }
            WorkQueue.PostNetworkCheck(Refresh);
        }

        private void Refresh()
        {
            // The first list shows every drive at once. Only fixed disks are asked for their name in it, and
            // a mapped drive that does not answer holds up nothing but its own row.
            if (_drives.Count == 0) Publish(Snapshot(false));
            Publish(Snapshot(true));

            lock (_gate)
            {
                _refreshing = _refreshAgain;
                _refreshAgain = false;
                if (!_refreshing) return;
            }
            WorkQueue.PostNetworkCheck(Refresh);
        }

        private void Publish(List<DriveItem> found)
        {
            bool same = Describe(found) == Describe(_drives);
            _drives = found;
            if (!same) WorkQueue.PostUI(() => { Refreshed?.Invoke(); });
        }

        // What a drive row shows. Free space is left out: it changes all the time and is read by the tooltip.
        private static string Describe(List<DriveItem> drives)
        {
            return string.Join("|", drives.Select(d => d.RootPath + d.Label + d.Ready));
        }

        private static List<DriveItem> Snapshot(bool askEveryDrive)
        {
            var list = new List<DriveItem>();
            DriveInfo[] drives;
            try { drives = DriveInfo.GetDrives(); }
            catch (Exception ex) { Log.Error("GetDrives failed", ex); return list; }

            foreach (var d in drives)
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed &&
                        d.DriveType != DriveType.Removable &&
                        d.DriveType != DriveType.Network)
                        continue;

                    var item = new DriveItem
                    {
                        Letter = d.Name.TrimEnd('\\'),
                        RootPath = d.Name,
                        IsNetwork = d.DriveType == DriveType.Network,
                        IsRemovable = d.DriveType == DriveType.Removable
                    };

                    item.Label = DefaultLabel(d.DriveType);
                    if (!askEveryDrive && d.DriveType != DriveType.Fixed) item.Ready = true; // not asked yet
                    else if (d.IsReady)
                    {
                        item.Ready = true;
                        if (!string.IsNullOrWhiteSpace(d.VolumeLabel)) item.Label = d.VolumeLabel;
                        item.TotalBytes = d.TotalSize;
                        item.FreeBytes = d.TotalFreeSpace;
                    }

                    list.Add(item);
                }
                catch (Exception ex)
                {
                    Log.Error("drive read failed for " + d.Name, ex);
                }
            }
            return list;
        }

        private static string DefaultLabel(DriveType type)
        {
            switch (type)
            {
                case DriveType.Removable: return "Removable Disk";
                case DriveType.Network: return "Network Drive";
                default: return "Local Disk";
            }
        }
    }
}
