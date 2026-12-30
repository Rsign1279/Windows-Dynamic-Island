using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Island.App.Motion;

/// <summary>
/// The springs of one element. Every helper goes through this single owner, so an entrance, a hover and a layout
/// move on the same element continue each other instead of replacing each other's animations.
/// Do not also set Opacity, Scale or Translation on such an element.
/// </summary>
internal sealed class ElementMotion
{
    private static readonly ConditionalWeakTable<FrameworkElement, ElementMotion> All = [];
    private readonly FrameworkElement _element;
    private readonly Visual _visual;
    private readonly CompositionPropertySet _set;
    private SpringValue? _x, _y, _scaleX, _scaleY, _opacity;
    private Vector2 _origin = new(0.5f);

    private ElementMotion(FrameworkElement element)
    {
        _element = element;
        _visual = ElementCompositionPreview.GetElementVisual(element);
        _set = _visual.Compositor.CreatePropertySet();
        element.Unloaded += (_, _) => { if (!_element.IsLoaded) Finish(); };
    }

    public static ElementMotion For(FrameworkElement element) => All.GetValue(element, static e => new(e));

    public SpringValue X { get { BindTranslation(); return _x!; } }
    public SpringValue Y { get { BindTranslation(); return _y!; } }
    public SpringValue ScaleX { get { BindScale(); return _scaleX!; } }
    public SpringValue ScaleY { get { BindScale(); return _scaleY!; } }

    public SpringValue Opacity
    {
        get
        {
            if (_opacity is null)
            {
                _opacity = new(_set, "opacity", 1, 0.004);
                Bind("Opacity", "Clamp(s.opacity, 0, 1)");
            }
            return _opacity;
        }
    }

    /// <summary>Point that stays fixed while scaling, relative to the size. Default is the center.</summary>
    public Vector2 Origin
    {
        set
        {
            _origin = value;
            UpdateCenter();
        }
    }

    /// <summary>Ends all motion at its target.</summary>
    public void Finish()
    {
        _x?.Finish();
        _y?.Finish();
        _scaleX?.Finish();
        _scaleY?.Finish();
        _opacity?.Finish();
    }

    private void BindTranslation()
    {
        if (_x is not null) return;
        _x = new(_set, "offsetX", 0, 0.05);
        _y = new(_set, "offsetY", 0, 0.05);
        ElementCompositionPreview.SetIsTranslationEnabled(_element, true);
        Bind("Translation", "Vector3(s.offsetX, s.offsetY, 0)");
    }

    private void BindScale()
    {
        if (_scaleX is not null) return;
        _scaleX = new(_set, "scaleX", 1, 0.0005);
        _scaleY = new(_set, "scaleY", 1, 0.0005);
        _element.SizeChanged += (_, _) => UpdateCenter();
        UpdateCenter();
        Bind("Scale", "Vector3(s.scaleX, s.scaleY, 1)");
    }

    private void UpdateCenter() => _visual.CenterPoint = new(_element.ActualSize * _origin, 0);

    private void Bind(string property, string expression)
    {
        var animation = _visual.Compositor.CreateExpressionAnimation(expression);
        animation.SetReferenceParameter("s", _set);
        _visual.StartAnimation(property, animation);
    }
}
