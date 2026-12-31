using System.Numerics;
using Island.Core.Motion;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Island.App.Motion;

/// <summary>
/// One line of text that slides vertically and fades when it changes. Screen readers only see the current text.
/// </summary>
public sealed partial class TextTransition : Grid
{
    private const double Travel = 0.65; // of the font size
    private readonly TextBlock[] _layers;
    private readonly LayerSwap _swap;

    /// <param name="create">Creates one styled TextBlock; called a few times, for the overlapping layers.</param>
    public TextTransition(Func<TextBlock> create)
    {
        _layers = [create(), create(), create()];
        foreach (var layer in _layers) AutomationProperties.SetAccessibilityView(layer, AccessibilityView.Raw);
        _swap = new(this, _layers, opaque: false, i => _layers[i].Text = "");
    }

    public string Text { get; private set; } = "";

    /// <param name="direction">Next slides up, Previous slides down, None only cross-fades.</param>
    /// <param name="delay">Offsets a second line slightly from the first, e.g. 40 ms for the artist.</param>
    public void SetText(string text, SlideDirection direction = SlideDirection.Next, TimeSpan delay = default)
    {
        if (text == Text) return;
        Text = text;
        if (_swap.Current >= 0) AutomationProperties.SetAccessibilityView(_layers[_swap.Current], AccessibilityView.Raw);

        var side = direction switch { SlideDirection.Next => 1, SlideDirection.Previous => -1, _ => 0 };
        var from = new Vector2(0, (float)(side * _layers[0].FontSize * Travel));
        var layer = _layers[_swap.Advance(from, 1, MotionDefaults.Profile.Text, delay)];
        layer.Text = text;
        AutomationProperties.SetAccessibilityView(layer, AccessibilityView.Content);
    }
}
