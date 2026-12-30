using Windows.System.Power;
using Windows.UI.ViewManagement;

namespace Island.Windows.Shell;

/// <summary>Windows preferences that change how much Island animates. Events arrive on any thread.</summary>
public sealed class SystemState : IDisposable
{
    private readonly UISettings _ui = new();
    private readonly AccessibilitySettings _accessibility = new();

    public SystemState()
    {
        PowerManager.EnergySaverStatusChanged += OnPower;
        _ui.AnimationsEnabledChanged += OnAnimations;
        _accessibility.HighContrastChanged += OnContrast;
    }

    public event Action? Changed;
    public bool EnergySaver => PowerManager.EnergySaverStatus == EnergySaverStatus.On;
    public bool AnimationsEnabled => _ui.AnimationsEnabled;
    public bool HighContrast => _accessibility.HighContrast;

    private void OnPower(object? sender, object e) => Changed?.Invoke();
    private void OnAnimations(UISettings sender, UISettingsAnimationsEnabledChangedEventArgs e) => Changed?.Invoke();
    private void OnContrast(AccessibilitySettings sender, object e) => Changed?.Invoke();

    public void Dispose()
    {
        PowerManager.EnergySaverStatusChanged -= OnPower;
        _ui.AnimationsEnabledChanged -= OnAnimations;
        _accessibility.HighContrastChanged -= OnContrast;
    }
}
