using System.Numerics;
using Island.App.Controls;
using Island.Core.Motion;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI;

namespace Island.App.Motion;

/// <summary>The black island: one animated rounded rectangle that is both the visible shape and the clip of the content.</summary>
/// <remarks>
/// Width, height and radius are springs; position is derived from them by expressions on the compositor, so the island is
/// centered and pinned to the top in every frame. Both hosts must fill the same area.
/// </remarks>
public sealed partial class MorphSurface : IDisposable
{
    // Hover and pulse share one "grow" spring in DIPs of width; the height grows by a fraction of it.
    private const double HoverGrow = 8, PulseGrow = 7, HeightShare = 0.3;
    private const float MaxGlow = 0.4f;
    private const string W = "Max(s.width + s.grow, 0)";
    private static readonly string H = FormattableString.Invariant($"Max(s.height + s.grow * {HeightShare}, 0)");
    private static readonly string Radius = $"Max(Min(s.radius, Min({W}, {H}) / 2), 0)";
    private static readonly TimeSpan GlowFade = TimeSpan.FromMilliseconds(500);

    private readonly FrameworkElement _backgroundHost;
    private readonly Visual _content;
    private readonly Compositor _compositor;
    private readonly CompositionPropertySet _set;
    private readonly CompositionRoundedRectangleGeometry _geometry;
    private readonly ShapeVisual _shapes;
    private readonly SpringValue _width, _height, _radius, _grow;
    private readonly OneShot _settle = new();
    private CompositionColorGradientStop[]? _glow;
    private CompositionSpriteShape? _outline;
    private (Color Color, float Opacity) _glowTarget;
    private bool _disposed;

    public MorphSurface(FrameworkElement backgroundHost, FrameworkElement contentHost)
    {
        _backgroundHost = backgroundHost;
        _content = ElementCompositionPreview.GetElementVisual(contentHost);
        _compositor = _content.Compositor;
        _set = _compositor.CreatePropertySet();
        _set.InsertScalar("hostWidth", 0);
        _set.InsertScalar("top", 0);
        _width = new(_set, "width", 0, 0.1);
        _height = new(_set, "height", 0, 0.1);
        _radius = new(_set, "radius", 0, 0.1);
        _grow = new(_set, "grow", 0, 0.1);

        _geometry = _compositor.CreateRoundedRectangleGeometry();
        Bind(_geometry, "Size", $"Vector2({W}, {H})");
        Bind(_geometry, "Offset", $"Vector2((s.hostWidth - {W}) / 2, s.top)");
        // Same rule as MotionRules.DrawnRadius.
        Bind(_geometry, "CornerRadius", $"Vector2({Radius}, {Radius})");

        var black = _compositor.CreateSpriteShape(_geometry);
        black.FillBrush = _compositor.CreateColorBrush(Tokens.Surface);
        _shapes = _compositor.CreateShapeVisual();
        _shapes.Shapes.Add(black);
        ElementCompositionPreview.SetElementChildVisual(backgroundHost, _shapes);
        _content.Clip = _compositor.CreateGeometricClip(_geometry);
    }

    /// <summary>Forwards to <see cref="MotionDefaults.Profile"/>, so setting it here affects all motion.</summary>
    public MotionProfile Profile { get => MotionDefaults.Profile; set => MotionDefaults.Profile = value; }

    /// <summary>Size right now, calculated from the same springs the compositor runs.</summary>
    public Vector2 CurrentSize => Combine(_width.Now, _height.Now, _grow.Now);

    /// <summary>Largest size reached from now until rest, overshoot, hover and pulse included. Size the window region with this.</summary>
    public Vector2 PeakSize
    {
        get
        {
            var now = MotionDefaults.Now;
            return Combine(_width.Track.RangeFrom(now).Max, _height.Track.RangeFrom(now).Max, _grow.Track.RangeFrom(now).Max);
        }
    }

    public TimeSpan TimeToSettle => Longest(_width, _height, _radius, _grow);

    /// <summary>Raised on the UI thread once per completed <see cref="MorphTo"/>. A superseded morph does not raise it.</summary>
    public event Action? Settled;

    /// <param name="hostSizeDip">Size of both hosts.</param>
    public void SetLayout(Vector2 hostSizeDip, float topInset)
    {
        _shapes.Size = hostSizeDip;
        _set.InsertScalar("hostWidth", hostSizeDip.X);
        _set.InsertScalar("top", topInset);
    }

    public void MorphTo(Vector2 sizeDip, float cornerRadius, bool expanding)
    {
        if (Profile.ReducedMotion) Apply(sizeDip, cornerRadius);
        else
        {
            var spring = expanding ? Profile.Expand : Profile.Contract;
            _width.Animate(sizeDip.X, spring);
            _height.Animate(sizeDip.Y, spring);
            _radius.Animate(MotionRules.RadiusTarget(sizeDip.Y, cornerRadius), spring);
        }
        _settle.After(Longest(_width, _height, _radius), () => Settled?.Invoke());
    }

    /// <summary>Applies a size at once and cancels any morph without raising <see cref="Settled"/>.</summary>
    public void JumpTo(Vector2 sizeDip, float cornerRadius)
    {
        _settle.Cancel();
        Apply(sizeDip, cornerRadius);
    }

    /// <summary>A brief elastic bulge, e.g. when a notification updates in place.</summary>
    public void Pulse()
    {
        if (Profile.ReducedMotion) return;
        var spring = Profile.Pulse;
        _grow.Kick(spring.KickFor(PulseGrow * Profile.Intensity), spring);
    }

    public void SetHover(bool hovering) => _grow.Animate(hovering && !Profile.ReducedMotion ? HoverGrow : 0, Profile.Hover);

    /// <summary>A line along the inside of the edge, for high contrast. Thickness 0 removes it.</summary>
    public void SetOutline(Color color, double thickness)
    {
        if (_outline is not null) _shapes.Shapes.Remove(_outline);
        _outline = null;
        if (thickness <= 0) return;
        // A stroke is centered on its path, so the path runs half a thickness inside the surface.
        var inset = FormattableString.Invariant($"{thickness / 2}");
        var path = _compositor.CreateRoundedRectangleGeometry();
        Bind(path, "Size", $"Vector2(Max({W} - 2 * {inset}, 0), Max({H} - 2 * {inset}, 0))");
        Bind(path, "Offset", $"Vector2((s.hostWidth - {W}) / 2 + {inset}, s.top + {inset})");
        Bind(path, "CornerRadius", $"Vector2(Max({Radius} - {inset}, 0), Max({Radius} - {inset}, 0))");
        _outline = _compositor.CreateSpriteShape(path);
        _outline.StrokeBrush = _compositor.CreateColorBrush(color);
        _outline.StrokeThickness = (float)thickness;
        _shapes.Shapes.Add(_outline);
    }

    /// <summary>Soft light of the artwork's color from the left, inside the black surface. Opacity 0 turns it off.</summary>
    public void SetGlow(Color color, float opacity)
    {
        opacity = float.IsFinite(opacity) ? Math.Clamp(opacity, 0, MaxGlow) : 0;
        if (_glowTarget == (color, opacity) || (_glow is null && opacity == 0)) return;
        _glowTarget = (color, opacity);
        _glow ??= CreateGlow(color);
        // Fade the alpha of one hue; fading to a transparent black would darken the middle.
        float[] strength = [1, 0.35f, 0];
        for (var i = 0; i < _glow.Length; i++)
            ColorTransition.Animate(_glow[i], Color.FromArgb((byte)(opacity * strength[i] * 255), color.R, color.G, color.B), GlowFade);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _settle.Cancel();
        foreach (var spring in (SpringValue[])[_width, _height, _radius, _grow]) spring.Stop();
        _content.Clip = null;
        ElementCompositionPreview.SetElementChildVisual(_backgroundHost, null);
        _shapes.Dispose();
        _geometry.Dispose();
        _set.Dispose();
    }

    private static TimeSpan Longest(params ReadOnlySpan<SpringValue> springs)
    {
        var longest = TimeSpan.Zero;
        foreach (var spring in springs)
            if (spring.TimeToSettle > longest) longest = spring.TimeToSettle;
        return longest;
    }

    private static Vector2 Combine(double width, double height, double grow) =>
        new((float)Math.Max(width + grow, 0), (float)Math.Max(height + grow * HeightShare, 0));

    private void Apply(Vector2 sizeDip, float cornerRadius)
    {
        _width.Set(sizeDip.X);
        _height.Set(sizeDip.Y);
        _radius.Set(MotionRules.RadiusTarget(sizeDip.Y, cornerRadius));
    }

    private void Bind(CompositionRoundedRectangleGeometry geometry, string property, string expression)
    {
        var animation = _compositor.CreateExpressionAnimation(expression);
        animation.SetReferenceParameter("s", _set);
        geometry.StartAnimation(property, animation);
    }

    private CompositionColorGradientStop[] CreateGlow(Color color)
    {
        var clear = Color.FromArgb(0, color.R, color.G, color.B);
        CompositionColorGradientStop[] stops =
        [
            _compositor.CreateColorGradientStop(0, clear),
            _compositor.CreateColorGradientStop(0.5f, clear),
            _compositor.CreateColorGradientStop(1, clear),
        ];
        var gradient = _compositor.CreateRadialGradientBrush();
        gradient.MappingMode = CompositionMappingMode.Relative;
        gradient.EllipseCenter = new(0.1f, 0.3f);
        gradient.EllipseRadius = new(0.7f, 1.1f);
        foreach (var stop in stops) gradient.ColorStops.Add(stop);
        var shape = _compositor.CreateSpriteShape(_geometry);
        shape.FillBrush = gradient;
        _shapes.Shapes.Add(shape);
        return stops;
    }
}
