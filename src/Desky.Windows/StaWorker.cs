using System.Collections.Concurrent;
using Desky.Core.Switching;

namespace Desky.Windows;

/// <summary>
/// Runs Shell COM calls on one dedicated STA thread. Calls into a hung Explorer can block indefinitely, so callers wait with a
/// limit; a stuck thread is abandoned (it is a background thread) and replaced, and the work queued behind it is failed.
/// </summary>
internal sealed class StaWorker(TimeSpan callTimeout) : IDisposable
{
    private sealed class Lane : IDisposable
    {
        private readonly BlockingCollection<Action> _queue = [];
        public Lane()
        {
            var thread = new Thread(() => { foreach (var work in _queue.GetConsumingEnumerable()) work(); }) { IsBackground = true, Name = "Desky shell" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        public void Post(Action work) => _queue.Add(work);
        public void Dispose() => _queue.CompleteAdding();
    }

    private readonly Lock _gate = new();
    private Lane? _lane;

    public async Task<T> RunAsync<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var abandoned = false;
        Lane lane;
        lock (_gate)
        {
            lane = _lane ??= new Lane();
            lane.Post(() =>
            {
                // Work whose caller gave up must not touch the desktop later.
                if (Volatile.Read(ref abandoned)) return;
                try { done.SetResult(work()); }
                catch (Exception e) { done.SetException(e); }
            });
        }
        try { return await done.Task.WaitAsync(callTimeout).ConfigureAwait(false); }
        catch (TimeoutException e) when (!done.Task.IsCompleted)
        {
            Volatile.Write(ref abandoned, true);
            lock (_gate) if (_lane == lane) { lane.Dispose(); _lane = null; }
            throw new ShellUnavailableException("Explorer did not answer in time.", e);
        }
    }

    public void Dispose() { lock (_gate) { _lane?.Dispose(); _lane = null; } }
}
