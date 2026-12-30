using System.Numerics;
using Island.Core.Motion;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Island.App.Motion;

/// <summary>
/// Three stacked layers of which one is current. Two carry the visible change; the third takes over when a change
/// arrives while both are still visible.
/// </summary>
internal sealed class LayerSwap
{
    public const int Count = 3;
    private readonly ElementMotion[] _layers;
    private readonly FrameworkElement[] _elements;
    private readonly Action<int> _hidden;
    private readonly bool _opaque;
    private readonly OneShot _cleanup = new();
    private int _z;

    /// <param name="opaque">Layers cover each other, so a cross-fade keeps the old one underneath instead of dipping to black.</param>
    /// <param name="hidden">Called for each layer that is off screen after a change, to release its content.</param>
    public LayerSwap(Panel host, FrameworkElement[] elements, bool opaque, Action<int> hidden)
    {
        _elements = elements;
        _hidden = hidden;
        _opaque = opaque;
        _layers = [.. elements.Select(ElementMotion.For)];
        foreach (var layer in _layers) layer.Opacity.Set(0);
        foreach (var element in elements)
        {
            element.IsHitTestVisible = false;
            host.Children.Add(element);
        }
        host.Unloaded += (_, _) => { if (!host.IsLoaded) CleanUp(); };
    }

    public int Current { get; private set; } = -1;

    /// <summary>Starts a change and returns the layer that must now receive the new content.</summary>
    /// <param name="enterFrom">Where new content starts; the old content leaves to the opposite side.</param>
    public int Advance(Vector2 enterFrom, double scale, Spring move, TimeSpan delay)
    {
        Span<double> opacities = stackalloc double[Count];
        for (var i = 0; i < Count; i++) opacities[i] = _layers[i].Opacity.Now;
        var next = MotionRules.PickLayer(opacities, Current);
        if (next == Current) return next;

        var profile = MotionDefaults.Profile;
        if (profile.ReducedMotion) (enterFrom, scale) = (default, 1);
        var first = Current < 0;
        if (!first)
        {
            var covered = _opaque && enterFrom == default;
            Leave(_layers[Current], enterFrom, scale, move, covered ? delay + profile.FadeIn.Period : delay);
        }

        var entering = _layers[next];
        Current = next;
        Canvas.SetZIndex(_elements[next], ++_z);
        Place(entering, first ? default : enterFrom, first ? 1 : scale, first ? 1 : 0);
        if (first) return next;

        entering.X.Animate(0, move, delay);
        entering.Y.Animate(0, move, delay);
        entering.ScaleX.Animate(1, move, delay);
        entering.ScaleY.Animate(1, move, delay);
        entering.Opacity.Animate(1, profile.FadeIn, delay);
        _cleanup.After(_layers.Max(l => l.Opacity.TimeToSettle), CleanUp);
        return next;
    }

    private static void Leave(ElementMotion layer, Vector2 enterFrom, double scale, Spring move, TimeSpan delay)
    {
        // Leaving content must not bounce back into view.
        var exit = new Spring(move.AngularFrequency, 1);
        layer.X.Animate(-enterFrom.X, exit, delay);
        layer.Y.Animate(-enterFrom.Y, exit, delay);
        layer.ScaleX.Animate(scale, exit, delay);
        layer.ScaleY.Animate(scale, exit, delay);
        layer.Opacity.Animate(0, MotionDefaults.Profile.FadeOut, delay);
    }

    private static void Place(ElementMotion layer, Vector2 offset, double scale, double opacity)
    {
        layer.X.Set(offset.X);
        layer.Y.Set(offset.Y);
        layer.ScaleX.Set(scale);
        layer.ScaleY.Set(scale);
        layer.Opacity.Set(opacity);
    }

    private void CleanUp()
    {
        _cleanup.Cancel();
        for (var i = 0; i < Count; i++)
            if (i != Current) _hidden(i);
    }
}
