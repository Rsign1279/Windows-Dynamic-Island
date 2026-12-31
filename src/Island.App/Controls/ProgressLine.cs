using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace Island.App.Controls;

/// <summary>Thin rounded bar. Set an accessible name; the percentage is reported by the control.</summary>
public sealed partial class ProgressLine : Grid
{
    private readonly Border _fill = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private double _value;

    public ProgressLine(Color color, double thickness = 4)
    {
        Height = thickness;
        var radius = new CornerRadius(thickness / 2);
        Background = Tokens.Brush(Tokens.Track);
        CornerRadius = radius;
        VerticalAlignment = VerticalAlignment.Center;
        _fill.CornerRadius = radius;
        Color = color;
        Children.Add(_fill);
        SizeChanged += (_, _) => Layout();
    }

    /// <summary>0 to 1. Anything else, including NaN, is clamped.</summary>
    public double Value
    {
        get => _value;
        set { _value = double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1); Layout(); }
    }

    public Color Color { set => _fill.Background = Tokens.Brush(value); }

    // A non-zero value is at least a full dot, so 1% does not look like 0%.
    private void Layout() => _fill.Width = _value <= 0 ? 0 : Math.Max(Math.Min(Height, ActualWidth), _value * ActualWidth);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed partial class Peer(ProgressLine owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ProgressBar;
        protected override object? GetPatternCore(PatternInterface pattern) => pattern == PatternInterface.RangeValue ? this : base.GetPatternCore(pattern);
        public bool IsReadOnly => true;
        public double Minimum => 0;
        public double Maximum => 100;
        public double SmallChange => 0;
        public double LargeChange => 0;
        public double Value => Math.Round(owner._value * 100);
        public void SetValue(double value) => throw new InvalidOperationException("Read-only.");
    }
}
