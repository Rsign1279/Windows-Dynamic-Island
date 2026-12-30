using System.Runtime.InteropServices;
using Windows.System.Power;
using Windows.UI.ViewManagement;

namespace Island.Windows.Shell;

/// <summary>Windows preferences that change how much Island animates. Events arrive on any thread.</summary>
public sealed partial class SystemState : IDisposable
{
    private readonly UISettings _ui = new();

    public SystemState()
    {
        PowerManager.EnergySaverStatusChanged += OnPower;
        _ui.AnimationsEnabledChanged += OnAnimations;
        // AccessibilitySettings.HighContrastChanged needs a CoreWindow and throws in a desktop app.
        // A contrast theme always changes the system colours, so this event covers it.
        _ui.ColorValuesChanged += OnColours;
    }

    public event Action? Changed;
    public bool EnergySaver => PowerManager.EnergySaverStatus == EnergySaverStatus.On;
    public bool AnimationsEnabled => _ui.AnimationsEnabled;
    public unsafe bool HighContrast
    {
        get
        {
            var info = new HighContrastInfo { Size = (uint)sizeof(HighContrastInfo) };
            return SystemParametersInfo(SpiGetHighContrast, info.Size, &info, 0) && (info.Flags & HighContrastOn) != 0;
        }
    }

    private void OnPower(object? sender, object e) => Changed?.Invoke();
    private void OnAnimations(UISettings sender, UISettingsAnimationsEnabledChangedEventArgs e) => Changed?.Invoke();
    private void OnColours(UISettings sender, object e) => Changed?.Invoke();

    public void Dispose()
    {
        PowerManager.EnergySaverStatusChanged -= OnPower;
        _ui.AnimationsEnabledChanged -= OnAnimations;
        _ui.ColorValuesChanged -= OnColours;
    }

    private const uint SpiGetHighContrast = 0x42, HighContrastOn = 1;

    private struct HighContrastInfo { public uint Size, Flags; public nint Scheme; }

    [LibraryImport("user32", EntryPoint = "SystemParametersInfoW"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SystemParametersInfo(uint action, uint parameter, HighContrastInfo* value, uint flags);
}
