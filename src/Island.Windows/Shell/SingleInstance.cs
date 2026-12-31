using System.Runtime.InteropServices;

namespace Island.Windows.Shell;

/// <summary>One instance per user session. A second start signals the first and exits.</summary>
public sealed partial class SingleInstance : IDisposable
{
    public const string MutexName = @"Local\IslandApp";
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _open = new(false, EventResetMode.AutoReset, @"Local\IslandApp.Open");
    private readonly EventWaitHandle _quit = new(false, EventResetMode.AutoReset, @"Local\IslandApp.Quit");
    private RegisteredWaitHandle? _openWait, _quitWait;

    public SingleInstance()
    {
        _mutex = new Mutex(true, MutexName, out var created);
        IsFirst = created;
    }

    public bool IsFirst { get; }

    /// <summary>Callbacks arrive on a pool thread.</summary>
    public void Listen(Action open, Action quit)
    {
        _openWait = ThreadPool.RegisterWaitForSingleObject(_open, (_, _) => open(), null, Timeout.Infinite, false);
        _quitWait = ThreadPool.RegisterWaitForSingleObject(_quit, (_, _) => quit(), null, Timeout.Infinite, true);
    }

    public void SignalOpen()
    {
        // This process was started by the user, so it may pass on the right to come to the front. Without it the running
        // instance opens its panel but cannot take the keyboard.
        AllowSetForegroundWindow(AnyProcess);
        _open.Set();
    }

    private const uint AnyProcess = uint.MaxValue;

    [LibraryImport("user32"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);

    /// <summary>Asks the running instance to quit and waits for it. True when none is running afterwards.</summary>
    public bool RequestQuit(TimeSpan timeout)
    {
        if (IsFirst) return true;
        _quit.Set();
        try { return _mutex.WaitOne(timeout); }
        catch (AbandonedMutexException) { return true; } // it exited without releasing; it is gone either way
    }

    public void Dispose()
    {
        _openWait?.Unregister(null);
        _quitWait?.Unregister(null);
        _open.Dispose();
        _quit.Dispose();
        _mutex.Dispose();
    }
}
