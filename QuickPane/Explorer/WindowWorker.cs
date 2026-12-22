// WindowWorker.cs
// Purpose: a thread that moves the parts of 1 window of another program.
// Reason: each such call waits for that program. A busy window holds up its own thread here and nothing else.
// Defines: WindowWorker.
// Doc: docs/notes/QuickPane/Explorer/WindowWorker.cs.md
using System;
using System.Threading;
using QuickPane.Services;

namespace QuickPane.Explorer
{
    /// <summary>
    /// Runs the same work each time it is asked to. Requests that come in during a run turn into 1 more run.
    /// The thread starts with the first request and ends after End.
    /// </summary>
    internal sealed class WindowWorker
    {
        private const int HoldStepMs = 4;
        private const int QuietMs = 500;

        private readonly string _name;
        private readonly Action _work, _last;
        private Action _quiet;
        private readonly AutoResetEvent _asked = new AutoResetEvent(false);
        private volatile bool _ending;
        private long _holdUntil;       // in milliseconds of _clock
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private Thread _thread;

        /// <param name="work">Run for each request.</param>
        /// <param name="last">Run once after End, when there was any request before.</param>
        /// <param name="quiet">Run once, when half a second goes by without a request.</param>
        public WindowWorker(string name, Action work, Action last, Action quiet = null)
        {
            _name = name;
            _work = work;
            _last = last;
            _quiet = quiet;
        }

        /// <summary>Run the work soon. The first request has to come from the UI thread, and so do End and WaitForEnd. The
        /// work itself can ask for another run.</summary>
        public void Ask()
        {
            if (_ending) return;
            if (_thread == null)
            {
                _thread = new Thread(Loop) { IsBackground = true, Name = _name, Priority = ThreadPriority.AboveNormal };
                _thread.SetApartmentState(ApartmentState.STA); // the work can use shell COM objects
                _thread.Start();
            }
            _asked.Set();
        }

        /// <summary>Run the work every few milliseconds for a while, for a window that is rearranging
        /// itself.</summary>
        public void Hold(int ms)
        {
            Interlocked.Exchange(ref _holdUntil, _clock.ElapsedMilliseconds + ms);
            Ask();
        }

        /// <summary>Finish with the last piece of work. Returns at once.</summary>
        public void End()
        {
            _ending = true;
            _asked.Set();
        }

        /// <summary>Wait for the thread to end after End, up to a limit.</summary>
        public void WaitForEnd(int ms)
        {
            if (_thread != null) _thread.Join(Math.Max(0, ms));
        }

        private void Loop()
        {
            while (!_ending)
            {
                if (!_asked.WaitOne(_quiet == null ? Timeout.Infinite : QuietMs))
                {
                    Run(_quiet);
                    _quiet = null;
                    continue;
                }
                while (!_ending)
                {
                    Run(_work);
                    if (_clock.ElapsedMilliseconds >= Interlocked.Read(ref _holdUntil)) break;
                    Thread.Sleep(HoldStepMs);
                }
            }
            Run(_last);
        }

        private void Run(Action work)
        {
            try { work(); }
            catch (Exception ex) { Log.Error(_name, ex); }
        }
    }
}
