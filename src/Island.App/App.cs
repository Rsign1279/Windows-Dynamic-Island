using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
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
        };
    }

    public IXamlType GetXamlType(Type type) => _metadata.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => _metadata.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => _metadata.GetXmlnsDefinitions();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Resources.MergedDictionaries.Add(new XamlControlsResources());
        _composition = new Composition(Program.Instance);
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
            File.AppendAllText(file, $"{DateTime.Now:O} {area} {e.GetType().FullName} 0x{e.HResult:X8}{Environment.NewLine}{e.StackTrace}{Environment.NewLine}");
        }
        catch (Exception) { /* nothing left to report to */ }
    }
}
