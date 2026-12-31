using Island.Windows.Shell;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Island.App;

public static class Program
{
    internal static SingleInstance Instance { get; private set; } = null!;

    /// <summary>When the process started, for the startup measurement.</summary>
    internal static readonly DateTime StartedAt = System.Diagnostics.Process.GetCurrentProcess().StartTime;

    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) App.Fatal("process", ex); };
        Instance = new SingleInstance();
        using (Instance)
        {
            if (args.Contains("--quit")) return Instance.RequestQuit(TimeSpan.FromSeconds(10)) ? 0 : 1;
            if (args.Contains("--uninstall-integrations")) return Composition.UninstallIntegrations() ? 0 : 1;
            // The installer, when the user also wants their data gone. Includes the keys in Credential Manager.
            if (args.Contains("--delete-data")) return Instance.RequestQuit(TimeSpan.FromSeconds(10)) && Composition.Reset() ? 0 : 1;
            if (args.Contains("--restart"))
            {
                if (!Instance.RequestQuit(TimeSpan.FromSeconds(10))) return 1;
                Instance.Dispose(); // the new instance must be the first one
                StartAgain();
                return 0;
            }
            if (args.Contains("--reset"))
            {
                if (!Instance.RequestQuit(TimeSpan.FromSeconds(10))) return 1; // it is still running, with everything in place
                var done = Composition.Reset();
                // A virus scanner or a hook that is just finishing can hold a file for a moment.
                for (var i = 0; !done && i < 5; i++) { Thread.Sleep(400); done = Composition.Reset(); }
                Instance.Dispose(); // the new instance must be the first one
                StartAgain();
                return done ? 0 : 1;
            }
            if (!Instance.IsFirst)
            {
                Instance.SignalOpen();
                return 0;
            }
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(p =>
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                _ = new App();
            });
            return 0;
        }
    }

    internal static void StartAgain(params string[] arguments)
    {
        using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, arguments) { UseShellExecute = false });
    }
}
