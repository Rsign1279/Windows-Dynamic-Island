using Microsoft.UI.Dispatching;

namespace Island.App.Motion;

/// <summary>Runs an action once, later, on the UI thread. Scheduling again replaces what was scheduled.</summary>
internal sealed class OneShot
{
    // Two 60 Hz frames: the compositor starts an animation up to that much after the UI thread asked for it.
    private static readonly TimeSpan Lag = TimeSpan.FromMilliseconds(34);
    private readonly DispatcherQueueTimer _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private Action? _action;

    public OneShot()
    {
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) =>
        {
            var action = _action;
            _action = null;
            action?.Invoke();
        };
    }

    /// <summary>Runs <paramref name="action"/> when a motion lasting <paramref name="motion"/> has surely left the screen.</summary>
    public void After(TimeSpan motion, Action action)
    {
        _timer.Stop();
        _action = action;
        _timer.Interval = motion + Lag;
        _timer.Start();
    }

    public void Cancel()
    {
        _timer.Stop();
        _action = null;
    }
}
