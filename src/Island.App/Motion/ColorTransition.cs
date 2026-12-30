using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Island.App.Motion;

/// <summary>An animated color. Use <see cref="Brush"/> on composition shapes and visuals, <see cref="CreateXamlBrush"/> on XAML backgrounds.</summary>
public sealed partial class ColorTransition : IDisposable
{
    public ColorTransition(Color initial)
    {
        Target = initial;
        Brush = CompositionTarget.GetCompositorForCurrentThread().CreateColorBrush(initial);
    }

    public CompositionColorBrush Brush { get; }
    public Color Target { get; private set; }

    public void To(Color color, TimeSpan? duration = null) => Brush.Color = Target = color;
    public Brush CreateXamlBrush() => new SolidColorBrush(Target);
    public void Dispose() => Brush.Dispose();
}
