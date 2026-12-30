using System.Diagnostics;
using System.Numerics;
using Island.App.Controls;
using Island.App.Motion;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI;

namespace Island.App.Views.Media;

/// <summary>
/// A thin line that shows a value from 0 to 1 and can be dragged. A value that advances steadily, such as playback,
/// is animated by the compositor, so it moves smoothly without any work on the UI thread.
/// </summary>
public sealed partial class LineSlider : UserControl
{
    public const double HitHeight = 20;
    private const float Line = 3, Knob = 10;
    private const double GlideSeconds = 0.25;

    private readonly Compositor _compositor;
    private readonly ContainerVisual _line;
    private readonly SpriteVisual _track, _fill;
    private readonly ShapeVisual _knob;
    private readonly RectangleClip _round;
    private readonly Func<double, string> _describe;
    private double _value, _perSecond;
    private long _setAt = Stopwatch.GetTimestamp();
    private double? _dragValue;

    /// <param name="fill">Shared, animated accent color.</param>
    /// <param name="describe">Turns a value into words for screen readers.</param>
    public LineSlider(CompositionColorBrush fill, string name, double keyboardStep, Func<double, string> describe)
    {
        _describe = describe;
        KeyboardStep = keyboardStep;
        Height = HitHeight;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        AutomationProperties.SetName(this, name);
        // A brush makes the whole height react to the pointer, not only the thin line.
        var area = new Grid { Height = HitHeight, Background = Tokens.Brush(Color.FromArgb(0, 0, 0, 0)) };
        Content = area;

        _compositor = fill.Compositor;
        _line = _compositor.CreateContainerVisual();
        _track = _compositor.CreateSpriteVisual();
        _track.Brush = _compositor.CreateColorBrush(Tokens.Track);
        _fill = _compositor.CreateSpriteVisual();
        _fill.Brush = fill;
        _fill.Scale = new(0, 1, 1);
        _line.Children.InsertAtTop(_track);
        _line.Children.InsertAtTop(_fill);
        _round = _compositor.CreateRectangleClip();
        _round.TopLeftRadius = _round.TopRightRadius = _round.BottomLeftRadius = _round.BottomRightRadius = new(Line / 2);
        _line.Clip = _round;

        var circle = _compositor.CreateEllipseGeometry();
        circle.Radius = circle.Center = new(Knob / 2);
        var shape = _compositor.CreateSpriteShape(circle);
        shape.FillBrush = _compositor.CreateColorBrush(Tokens.TextPrimary);
        _knob = _compositor.CreateShapeVisual();
        _knob.Size = new(Knob);
        _knob.Opacity = 0;
        _knob.Shapes.Add(shape);
        var follow = _compositor.CreateExpressionAnimation("Vector3(fill.Scale.X * fill.Size.X - half, top, 0)");
        follow.SetReferenceParameter("fill", _fill);
        follow.SetScalarParameter("half", Knob / 2);
        follow.SetScalarParameter("top", ((float)HitHeight - Knob) / 2);
        _knob.StartAnimation("Offset", follow);

        var root = _compositor.CreateContainerVisual();
        root.Children.InsertAtTop(_line);
        root.Children.InsertAtTop(_knob);
        ElementCompositionPreview.SetElementChildVisual(area, root);

        area.SizeChanged += (_, e) => Resize((float)e.NewSize.Width);
        PointerEntered += (_, _) => ShowKnob(true);
        PointerExited += (_, _) => ShowKnob(_dragValue is not null);
        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        PointerCaptureLost += (_, _) => EndDrag(commit: false);
        KeyDown += OnKeyDown;
        IsEnabledChanged += (_, _) => { if (!IsEnabled) { EndDrag(commit: false); ShowKnob(false); } };
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }

    /// <summary>Arrow keys move by this share.</summary>
    public double KeyboardStep { get; set; }

    /// <summary>The value under the pointer while dragging, then null.</summary>
    public event Action<double?>? Dragging;

    /// <summary>The user chose a value.</summary>
    public event Action<double>? Committed;

    public bool IsDragging => _dragValue is not null;

    /// <summary>Where the line is now, including steady movement.</summary>
    public double Value => _dragValue ?? Math.Clamp(_value + _perSecond * Stopwatch.GetElapsedTime(_setAt).TotalSeconds, 0, 1);

    /// <param name="perSecond">Steady change per second; 0 when standing still.</param>
    /// <param name="tolerance">Smaller corrections are ignored, so rounding in what a player reports does not cause jitter.</param>
    public void SetValue(double value, double perSecond = 0, double tolerance = 0)
    {
        value = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
        if (_dragValue is not null) { Remember(value, perSecond); return; }
        if (perSecond == _perSecond && Math.Abs(value - Value) <= tolerance) return;
        Remember(value, perSecond);
        Animate();
    }

    private void Remember(double value, double perSecond) => (_value, _perSecond, _setAt) = (value, perSecond, Stopwatch.GetTimestamp());

    private void Animate()
    {
        var value = Value;
        var remaining = _perSecond > 0 ? Math.Min((1 - value) / _perSecond, 86_400) : 0;
        var glide = MotionDefaults.Profile.ReducedMotion ? 0.001 : GlideSeconds;
        var total = Math.Max(remaining, glide);
        var animation = _compositor.CreateScalarKeyFrameAnimation();
        var ease = _compositor.CreateCubicBezierEasingFunction(new(0.2f, 0.8f), new(0.3f, 1));
        animation.Duration = TimeSpan.FromSeconds(total);
        animation.InsertExpressionKeyFrame(0, "this.StartingValue");
        if (remaining > glide)
        {
            animation.InsertKeyFrame((float)(glide / total), (float)(value + _perSecond * glide), ease);
            animation.InsertKeyFrame(1, 1, _compositor.CreateLinearEasingFunction());
        }
        else animation.InsertKeyFrame(1, (float)(remaining > 0 ? 1 : value), ease);
        _fill.StartAnimation("Scale.X", animation);
    }

    private void Resize(float width)
    {
        var top = ((float)HitHeight - Line) / 2;
        _line.Size = _track.Size = _fill.Size = new(width, Line);
        _line.Offset = new(0, top, 0);
        (_round.Right, _round.Bottom) = (width, Line);
    }

    private void ShowKnob(bool show)
    {
        var fade = _compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, show && IsEnabled ? 1 : 0);
        fade.Duration = TimeSpan.FromMilliseconds(120);
        _knob.StartAnimation("Opacity", fade);
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Pointer.PointerDeviceType == PointerDeviceType.Mouse) return;
        if (!CapturePointer(e.Pointer)) return;
        e.Handled = true;
        Drag(e);
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragValue is null) return;
        e.Handled = true;
        Drag(e);
    }

    private void Drag(PointerRoutedEventArgs e)
    {
        if (ActualWidth <= 0) return;
        var value = Math.Clamp(e.GetCurrentPoint(this).Position.X / ActualWidth, 0, 1);
        _dragValue = value;
        _fill.StopAnimation("Scale.X");
        _fill.Scale = new((float)value, 1, 1);
        Dragging?.Invoke(value);
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragValue is null) return;
        e.Handled = true;
        EndDrag(commit: true); // before releasing the capture, whose loss would count as a cancel
        ReleasePointerCapture(e.Pointer);
    }

    private void EndDrag(bool commit)
    {
        if (_dragValue is not { } value) return;
        if (commit) Remember(value, _perSecond);
        _dragValue = null;
        Animate();
        ShowKnob(false);
        Dragging?.Invoke(null);
        if (commit) Committed?.Invoke(value);
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var target = e.Key switch
        {
            VirtualKey.Left or VirtualKey.Down => Value - KeyboardStep,
            VirtualKey.Right or VirtualKey.Up => Value + KeyboardStep,
            VirtualKey.Home => 0,
            VirtualKey.End => 1,
            VirtualKey.Escape when IsDragging => double.NaN,
            _ => double.PositiveInfinity,
        };
        if (double.IsPositiveInfinity(target)) return;
        e.Handled = true;
        if (double.IsNaN(target)) EndDrag(commit: false);
        else Choose(target);
    }

    private void Choose(double value)
    {
        value = Math.Clamp(value, 0, 1);
        SetValue(value, _perSecond);
        Committed?.Invoke(value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed partial class Peer(LineSlider owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider, IValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        protected override string GetClassNameCore() => nameof(LineSlider);
        protected override object GetPatternCore(PatternInterface pattern) =>
            pattern is PatternInterface.RangeValue or PatternInterface.Value ? this : base.GetPatternCore(pattern);

        public bool IsReadOnly => !owner.IsEnabled;
        public double Minimum => 0;
        public double Maximum => 1;
        public double SmallChange => owner.KeyboardStep;
        public double LargeChange => Math.Min(1, owner.KeyboardStep * 4);
        double IRangeValueProvider.Value => owner.Value;
        string IValueProvider.Value => owner._describe(owner.Value);
        public void SetValue(double value) { if (owner.IsEnabled && double.IsFinite(value)) owner.Choose(value); }
        void IValueProvider.SetValue(string value) => throw new InvalidOperationException("Set the numeric value instead.");
    }
}
