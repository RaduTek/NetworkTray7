using System;
using System.Threading.Tasks;

namespace NetworkTray7.Services
{
    /// <summary>
    /// Runs work items one at a time, in order, on thread-pool (MTA) threads, so slow
    /// or blocking system calls never hold up the UI thread. A failing item is
    /// logged and does not stop the ones after it.
    /// </summary>
    internal sealed class WorkQueue
    {
        private readonly object _lock = new object();
        private readonly string _name;
        private Task _tail;

        public WorkQueue(string name)
        {
            _name = name;
            var done = new TaskCompletionSource<bool>();
            done.SetResult(true);
            _tail = done.Task;
        }

        public void Enqueue(Action work)
        {
            lock (_lock)
            {
                _tail = _tail.ContinueWith(t =>
                {
                    try { work(); }
                    catch (Exception ex) { ErrorLog.Write(_name, ex); }
                }, TaskScheduler.Default);
            }
        }

        /// <summary>Waits (up to the timeout) for everything queued so far.</summary>
        public void Drain(TimeSpan timeout)
        {
            Task tail;
            lock (_lock) tail = _tail;
            tail.Wait(timeout);
        }
    }
}
