using System.ComponentModel;
using System.Diagnostics;

namespace Island.Core.Agents;

internal interface IProcessWatcher
{
    /// <summary>
    /// Calls <paramref name="exited"/> once when the process ends, or soon if it already has.
    /// Null when the process cannot be watched, for example because it runs elevated.
    /// </summary>
    IDisposable? Watch(int pid, DateTimeOffset? started, Action exited);
}

internal sealed class ProcessWatcher : IProcessWatcher
{
    public IDisposable? Watch(int pid, DateTimeOffset? started, Action exited)
    {
        Process process;
        try { process = Process.GetProcessById(pid); }
        catch (ArgumentException) { return Gone(exited); }
        try
        {
            // The id may have been given to another process since.
            if (started is { } s && (process.StartTime - s).Duration() > TimeSpan.FromSeconds(2))
            {
                process.Dispose();
                return Gone(exited);
            }
            var cancel = new CancellationTokenSource();
            var wait = process.WaitForExitAsync(cancel.Token);
            if (wait.IsFaulted)
            {
                process.Dispose();
                return null;
            }
            _ = wait.ContinueWith(t =>
            {
                process.Dispose();
                if (t.IsCompletedSuccessfully) exited();
            }, TaskScheduler.Default);
            return new Subscription(cancel);
        }
        catch (InvalidOperationException) { process.Dispose(); return Gone(exited); }
        catch (Win32Exception) { process.Dispose(); return null; }
    }

    private static Subscription Gone(Action exited)
    {
        var cancel = new CancellationTokenSource();
        _ = Task.Run(exited, cancel.Token);
        return new(cancel);
    }

    private sealed class Subscription(CancellationTokenSource cancel) : IDisposable
    {
        public void Dispose() => cancel.Cancel();
    }
}
