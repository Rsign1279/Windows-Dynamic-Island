using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Island.App.Motion;

/// <summary>An animated color. Use <see cref="Brush"/> on composition shapes and visuals, <see cref="CreateXamlBrush"/> on XAML backgrounds.</summary>
public sealed partial class ColorTransition : IDisposable
{
    private static readonly TimeSpan Default = TimeSpan.FromMilliseconds(360);

    public ColorTransition(Color initial)
    {
        Target = initial;
        Brush = CompositionTarget.GetCompositorForCurrentThread().CreateColorBrush(initial);
    }

    public CompositionColorBrush Brush { get; }
    public Color Target { get; private set; }

    /// <summary>Fades to a color from whatever is on screen now, also in the middle of an earlier fade.</summary>
    public void To(Color color, TimeSpan? duration = null)
    {
        if (color == Target) return;
        Target = color;
        Animate(Brush, color, duration ?? Default);
    }

    /// <summary>A XAML brush that shows this color, for Border or Panel backgrounds. Not supported for text.</summary>
    public Brush CreateXamlBrush() => new LinkedBrush(Brush, Target);

    public void Dispose() => Brush.Dispose();

    /// <summary>Animates the Color property of a brush or gradient stop. Without a first key frame it starts at the current color.</summary>
    internal static void Animate(CompositionObject target, Color color, TimeSpan duration)
    {
        var compositor = target.Compositor;
        var fade = compositor.CreateColorKeyFrameAnimation();
        fade.Duration = duration > TimeSpan.Zero ? duration : TimeSpan.FromMilliseconds(1);
        fade.InterpolationColorSpace = CompositionColorSpace.Rgb;
        fade.InsertKeyFrame(1, color, compositor.CreateCubicBezierEasingFunction(new(0.33f, 0), new(0.4f, 1)));
        target.StartAnimation("Color", fade);
    }

    private sealed partial class LinkedBrush : XamlCompositionBrushBase
    {
        private readonly CompositionBrush _brush;

        public LinkedBrush(CompositionBrush brush, Color fallback)
        {
            _brush = brush;
            FallbackColor = fallback;
        }

        protected override void OnConnected() => CompositionBrush = _brush;
        protected override void OnDisconnected() => CompositionBrush = null;
    }
}
