// WorkQueue.cs
// Purpose: the app's background threads, one set per kind of work, and the way back to the UI thread.
// Reason: the UI thread shares Explorer's input queue and never waits. A wait on a dead share or a long copy holds up only its own kind of work.
// Defines: WorkQueue.
// Doc: docs/notes/QuickPane/Services/WorkQueue.cs.md
using System;
using System.Collections.Concurrent;
using System.Threading;

namespace QuickPane.Services
{
    /// <summary>
    /// Everything that can wait on a disk, the network or another process runs here. Work of one kind
    /// runs in the order it was posted, except network checks, which run up to 3 at a time.
    /// </summary>
    internal static class WorkQueue
    {
        private static readonly Lane General = new Lane("QuickPaneWorker", 1);
        private static readonly Lane Navigation = new Lane("QuickPaneNavigation", 1);
        private static readonly Lane Groups = new Lane("QuickPaneGroups", 1);
        private static readonly Lane Recents = new Lane("QuickPaneRecents", 1);
        private static readonly Lane LocalChecks = new Lane("QuickPaneLocalChecks", 1);
        private static readonly Lane NetworkChecks = new Lane("QuickPaneNetworkChecks", 3);

        /// <summary>Short work with no lane of its own: saved lists, Start menu icons, shortcuts.</summary>
        public static void Post(Action work) { General.Add(work); }

        /// <summary>A folder click, driving an Explorer window or a file dialog.</summary>
        public static void PostNavigation(Action work) { Navigation.Add(work); }

        /// <summary>Edits to groups, tabs and pins, and the scans that follow them.</summary>
        public static void PostGroups(Action work) { Groups.Add(work); }

        /// <summary>The Recent list: the folder of the window in front, and rebuilding the list.</summary>
        public static void PostRecents(Action work) { Recents.Add(work); }

        /// <summary>Path checks, icons and folder listings on this PC's own disks.</summary>
        public static void PostLocalCheck(Action work) { LocalChecks.Add(work); }

        /// <summary>The same for shares, mapped and removable drives, and web requests.</summary>
        public static void PostNetworkCheck(Action work) { NetworkChecks.Add(work); }

        /// <summary>A move, copy or shortcut started by a drop, or opening a file with its program. Each one has
        /// its own thread, and a small drop does not wait for a large copy.</summary>
        public static void RunFileOperation(Action work)
        {
            if (work != null) StartThread("QuickPaneFileOperation", () => Run(work));
        }

        /// <summary>Move or size a window of another program. The call waits for that program, and each one
        /// has its own thread.</summary>
        public static void RunWindowMove(Action work)
        {
            if (work != null) StartThread("QuickPaneWindowMove", () => Run(work));
        }

        /// <summary>Wait for the group edits and short work posted before this call, up to a limit. For the exit
        /// path only: the threads end with the process.</summary>
        public static void Finish(int ms)
        {
            using (var done = new CountdownEvent(2))
            {
                Action signal = () => { try { done.Signal(); } catch (ObjectDisposedException) { } };
                Groups.Add(signal);
                General.Add(signal);
                done.Wait(ms);
            }
        }

        /// <summary>Run on the WPF UI thread without waiting for it.</summary>
        public static void PostUI(Action work)
        {
            if (work == null) return;
            var app = System.Windows.Application.Current;
            var disp = app != null ? app.Dispatcher : null;
            if (disp == null || disp.HasShutdownStarted) return;
            disp.BeginInvoke(work);
        }

        // STA, so the shell COM used in this work (IShellLink, Shell.Application, SHGetFileInfo) behaves
        // the way it does on the UI thread.
        private static void StartThread(string name, ThreadStart body)
        {
            var t = new Thread(body) { IsBackground = true, Name = name };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        private static void Run(Action work)
        {
            try { work(); }
            catch (Exception ex) { Log.Error("background work failed", ex); }
        }

        /// <summary>A queue and the threads that empty it. The threads start with the first piece of work.</summary>
        private sealed class Lane
        {
            private readonly BlockingCollection<Action> _queue = new BlockingCollection<Action>();
            private readonly string _name;
            private readonly int _threads;
            private int _started;

            public Lane(string name, int threads)
            {
                _name = name;
                _threads = threads;
            }

            public void Add(Action work)
            {
                if (work == null) return;
                if (Interlocked.Exchange(ref _started, 1) == 0)
                    for (int i = 0; i < _threads; i++) StartThread(_name, Loop);
                _queue.Add(work);
            }

            private void Loop()
            {
                foreach (var work in _queue.GetConsumingEnumerable()) Run(work);
            }
        }
    }
}
