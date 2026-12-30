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
            if (!Instance.IsFirst)
            {
                Instance.SignalOpen();
                return 0;
            }
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                _ = new App();
            });
            return 0;
        }
    }
}
