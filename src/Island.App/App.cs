using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.XamlTypeInfo;

namespace Island.App;

/// <summary>
/// The XAML application without XAML files. The metadata provider is what the XAML compiler would generate; the
/// built-in control styles need it to find their types.
/// </summary>
public sealed partial class App : Application, IXamlMetadataProvider
{
    private readonly XamlControlsXamlMetaDataProvider _metadata = new();
    private Composition? _composition;

    public App()
    {
        HighContrastAdjustment = ApplicationHighContrastAdjustment.None; // Tokens brings its own high-contrast colors
        UnhandledException += (_, e) =>
        {
            // A failing event handler should not close the island. It is logged and the shell keeps running.
            e.Handled = true;
            Fatal("ui", e.Exception);
            RestartIfFrozen();
        };
    }

    private bool _checking;

    /// <summary>
    /// An exception inside WinUI's own frame work can stop its frame loop for good: the island stays on screen, but nothing
    /// in it changes any more. Only a new process helps then. At most one restart a minute, so this can never spin.
    /// </summary>
    private async void RestartIfFrozen()
    {
        if (_checking) return;
        _checking = true;
        try
        {
            var frames = 0;
            void Count(object? sender, object e) => frames++;
            CompositionTarget.Rendering += Count;
            try { await Task.Delay(TimeSpan.FromSeconds(1.5)); }
            finally { CompositionTarget.Rendering -= Count; }
            if (frames > 0) return;

            var soonest = TimeSpan.FromMinutes(1) - (DateTime.Now - Program.StartedAt);
            if (soonest > TimeSpan.Zero) await Task.Delay(soonest);
            Fatal("frozen", new InvalidOperationException());
            Program.StartAgain("--restart"); // it asks this process to quit, which hands open approvals back to their agents
        }
        catch (Exception e) { Fatal("restart", e); }
        finally { _checking = false; }
    }

    public IXamlType GetXamlType(Type type) => _metadata.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => _metadata.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => _metadata.GetXmlnsDefinitions();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Resources.MergedDictionaries.Add(new XamlControlsResources());
        _composition = new Composition(Program.Instance);
        if (Environment.GetEnvironmentVariable("ISLAND_PROBE") is "gc" or "stock")
            new Thread(() => { while (true) { Thread.Sleep(50); GC.Collect(); } }) { IsBackground = true }.Start();
        try { _composition.Start(); }
        catch (Exception e)
        {
            // Half an app without a tray icon would be worse than none: it could not even be closed.
            Fatal("startup", e);
            _composition.Quit();
        }
    }

    /// <summary>Records an unexpected exception. Always written, because without it a crash cannot be diagnosed.</summary>
    internal static void Fatal(string area, Exception e)
    {
        try
        {
            var dir = Core.Platform.AppPaths.Default.Logs;
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "errors.log");
            if (new FileInfo(file) is { Exists: true, Length: > 500_000 }) File.Delete(file);
            // Type, code and stack only: messages can contain paths or user content.
            File.AppendAllText(file, $"{DateTime.Now:O} {area} {e.GetType().FullName} 0x{e.HResult:X8} [{e.Message}]{Environment.NewLine}{e.StackTrace}{Environment.NewLine}");
        }
        catch (Exception) { /* nothing left to report to */ }
    }
}
