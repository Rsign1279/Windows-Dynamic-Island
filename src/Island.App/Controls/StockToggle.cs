using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Island.App.Controls;

public static class StockToggle
{
    /// <summary>On/off switch, 40 DIPs wide. Off is an outline with a gray knob; on is solid white with a black knob.</summary>
    public static ToggleSwitch Create(string name, bool isOn, Action<bool> changed)
    {
        var t = new ToggleSwitch
        {
            IsOn = isOn,
            MinWidth = 0,
            OnContent = "",
            OffContent = "",
            // The template reserves 12 DIPs for content that is not used here; the focus ring is pulled back to the track.
            Margin = new Thickness(0, 0, -12, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Ui.FocusRing(t);
        t.FocusVisualMargin = new Thickness(-4, 1, 8, 1);
        AutomationProperties.SetName(t, name);

        Ui.Override(t,
            ("ToggleSwitchFillOff", Tokens.Surface), ("ToggleSwitchStrokeOff", Tokens.Outline),
            ("ToggleSwitchKnobFillOff", Tokens.TextSecondary), ("ToggleSwitchKnobFillOffPointerOver", Tokens.TextPrimary), ("ToggleSwitchKnobFillOffPressed", Tokens.TextPrimary),
            ("ToggleSwitchFillOn", Tokens.Selected), ("ToggleSwitchFillOnPointerOver", Tokens.Selected), ("ToggleSwitchFillOnPressed", Tokens.TextSecondary),
            ("ToggleSwitchStrokeOn", Tokens.Selected), ("ToggleSwitchStrokeOnPointerOver", Tokens.Selected), ("ToggleSwitchStrokeOnPressed", Tokens.TextSecondary),
            ("ToggleSwitchKnobFillOn", Tokens.OnSelected), ("ToggleSwitchKnobFillOnPointerOver", Tokens.OnSelected), ("ToggleSwitchKnobFillOnPressed", Tokens.OnSelected));
        // These feed color animations in the template and must be colors, not brushes.
        t.Resources["ToggleSwitchFillOffPointerOver"] = Tokens.FillPressed;
        t.Resources["ToggleSwitchFillOffPressed"] = Tokens.FillHover;
        t.Resources["ToggleSwitchStrokeOffPointerOver"] = Tokens.TextSecondary;
        t.Resources["ToggleSwitchStrokeOffPressed"] = Tokens.TextSecondary;

        t.IsEnabledChanged += (_, _) => t.Opacity = t.IsEnabled ? 1 : Tokens.DisabledOpacity;
        t.Toggled += (_, _) => changed(t.IsOn);
        return t;
    }
}
