using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Island.App.Controls;

/// <summary>
/// Label and current value above a slider. While the pointer is down only the label follows; the value is committed
/// on release. That avoids writing settings on every frame, and a slider that moves or resizes the island would
/// otherwise move under the pointer that is dragging it. Keyboard steps commit one by one.
/// </summary>
public sealed partial class SliderRow : Grid
{
    private readonly Slider _slider;
    private readonly TextBlock _valueText;
    private readonly Func<double, string> _format;
    private readonly Action<double> _commit;
    private double _committed;
    private bool _pressed;

    /// <param name="value">May lie outside the range (from an edited file). It is shown as it is and only replaced when the user moves the slider.</param>
    public SliderRow(string title, double min, double max, double step, double value, Func<double, string> format, Action<double> commit, string? description = null)
    {
        _format = format;
        _commit = commit;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < 3; i++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        ColumnSpacing = Tokens.S2;

        var label = Ui.Text(title);
        AutomationProperties.SetAccessibilityView(label, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        Children.Add(label);
        _valueText = Ui.Number(format(value), Tokens.TextBody).At(column: 1);
        Children.Add(_valueText);

        // Setting Value coerces it into the range, so this comes before the handler is attached.
        _slider = new Slider
        {
            Minimum = min, Maximum = max, StepFrequency = step, SmallChange = step, LargeChange = step * 5,
            Value = value, IsThumbToolTipEnabled = false, Margin = new Thickness(0, -2, 0, 0),
        };
        _committed = _slider.Value;
        AutomationProperties.SetName(_slider, title);
        AutomationProperties.SetHelpText(_slider, description ?? "");
        AutomationProperties.SetItemStatus(_slider, _valueText.Text);
        Ui.Override(_slider,
            ("SliderTrackFill", Tokens.Outline), ("SliderTrackFillPointerOver", Tokens.Outline), ("SliderTrackFillPressed", Tokens.Outline),
            ("SliderTrackValueFill", Tokens.Selected), ("SliderTrackValueFillPointerOver", Tokens.Selected), ("SliderTrackValueFillPressed", Tokens.Selected),
            ("SliderThumbBackground", Tokens.Selected), ("SliderThumbBackgroundPointerOver", Tokens.Selected), ("SliderThumbBackgroundPressed", Tokens.Selected),
            ("SliderOuterThumbBackground", Tokens.Selected), ("SliderThumbBorderBrush", Tokens.Selected));
        Ui.FocusRing(_slider);
        _slider.IsEnabledChanged += (_, _) => Opacity = _slider.IsEnabled ? 1 : Tokens.DisabledOpacity;
        Children.Add(_slider.At(row: 1, columnSpan: 2));

        if (description is not null)
        {
            var text = Ui.Paragraph(description).At(row: 2, columnSpan: 2);
            AutomationProperties.SetAccessibilityView(text, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            Children.Add(text);
        }

        _slider.ValueChanged += (_, e) =>
        {
            _valueText.Text = _format(e.NewValue);
            AutomationProperties.SetItemStatus(_slider, _valueText.Text);
            // A click on the track changes the value before the pressed handler below runs, so decide afterwards.
            DispatcherQueue.TryEnqueue(() => { if (!_pressed) Commit(); });
        };
        // Slider marks these as handled.
        _slider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => _pressed = true), true);
        PointerEventHandler released = (_, _) => { _pressed = false; Commit(); };
        _slider.AddHandler(PointerReleasedEvent, released, true);
        _slider.AddHandler(PointerCaptureLostEvent, released, true);
        _slider.AddHandler(PointerCanceledEvent, released, true);
    }

    public bool IsEnabled { set => _slider.IsEnabled = value; }

    /// <summary>Shows a value without reporting it as a user change.</summary>
    public void Show(double value)
    {
        _slider.Value = value;
        _committed = _slider.Value;
        _valueText.Text = _format(value);
    }

    private void Commit()
    {
        if (_slider.Value == _committed) return;
        _committed = _slider.Value;
        _commit(_committed);
    }
}
