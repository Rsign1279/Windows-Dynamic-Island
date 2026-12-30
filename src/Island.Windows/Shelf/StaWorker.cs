namespace Island.Windows.Shelf;

/// <summary>Runs work one item at a time on an STA thread, which shell COM objects need. The thread ends when idle.</summary>
internal sealed class StaWorker(string name)
{
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(10);
    private readonly Queue<Action> _queue = new();
    private bool _running;

    public Task<T> RunAsync<T>(Func<T> work)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_queue)
        {
            _queue.Enqueue(() =>
            {
                try { result.SetResult(work()); }
                catch (Exception ex) { result.SetException(ex); }
            });
            if (_running)
            {
                Monitor.Pulse(_queue);
            }
            else
            {
                _running = true;
                var thread = new Thread(Loop) { IsBackground = true, Name = name };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
        }
        return result.Task;
    }

    private void Loop()
    {
        while (true)
        {
            Action work;
            lock (_queue)
            {
                while (_queue.Count == 0)
                {
                    // Managed waits on an STA thread pump COM messages, so calls into this apartment are not blocked.
                    if (Monitor.Wait(_queue, IdleTimeout) || _queue.Count > 0) continue;
                    _running = false;
                    return;
                }
                work = _queue.Dequeue();
            }
            work();
        }
    }
}
