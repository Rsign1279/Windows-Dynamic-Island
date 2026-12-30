using System.Numerics;
using Island.App.Controls;
using Island.Core.Motion;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Island.App.Motion;

/// <summary>Album artwork that slides and settles when the track changes. Pass only images that are already decoded (await SetSourceAsync first).</summary>
public sealed partial class ArtworkTransition : Grid
{
    // Fractions of the tile size, so the motion looks the same at 24 and at 40 DIPs.
    private const double Travel = 0.6, IconSize = 0.45;
    private const double RestScale = 0.84;

    private readonly Layer[] _layers = [new(), new(), new()];
    private readonly LayerSwap _swap;

    public ArtworkTransition(double size, double cornerRadius)
    {
        Background = new SolidColorBrush(Colors.Transparent);
        _swap = new(this, [.. _layers.Select(l => l.Root)], opaque: true, i => _layers[i].Clear());
        SetTile(size, cornerRadius);
    }

    public string? TrackKey { get; private set; }

    /// <summary>Resizes the tile without animating; combine with LayoutMotion for compact/expanded moves.</summary>
    public void SetTile(double size, double cornerRadius)
    {
        Width = Height = size;
        foreach (var layer in _layers) layer.SetTile(size, cornerRadius);
    }

    /// <summary>
    /// Shows the artwork of a track. A new key slides in <paramref name="direction"/>; the same key updates in place.
    /// A null image shows a neutral placeholder until <see cref="TrySetImage"/> delivers one.
    /// </summary>
    public void Show(string trackKey, ImageSource? image, SlideDirection direction)
    {
        if (trackKey == TrackKey)
        {
            if (image is not null) TrySetImage(trackKey, image);
            return;
        }
        TrackKey = trackKey;
        Change(image, direction);
    }

    /// <summary>Delivers artwork that arrived late. Ignored, returning false, unless the track is still the current one.</summary>
    public bool TrySetImage(string trackKey, ImageSource image)
    {
        if (trackKey != TrackKey) return false;
        var layer = _layers[_swap.Current];
        if (layer.Image is null) layer.FadeIn(image);
        else if (!ReferenceEquals(layer.Image, image)) Change(image, SlideDirection.None);
        return true;
    }

    private void Change(ImageSource? image, SlideDirection direction)
    {
        var side = direction switch { SlideDirection.Next => 1, SlideDirection.Previous => -1, _ => 0 };
        var index = _swap.Advance(new Vector2((float)(side * Width * Travel), 0), side == 0 ? 1 : RestScale, MotionDefaults.Profile.Artwork, default);
        _layers[index].Show(image);
    }

    private sealed class Layer
    {
        private readonly Border _placeholder = new() { Background = Tokens.Brush(Tokens.Fill) };
        private readonly Border _picture = new();
        private readonly ImageBrush _brush = new() { Stretch = Stretch.UniformToFill };
        private readonly FontIcon _icon = Ui.Icon("\uE8D6", color: Tokens.TextTertiary);
        private readonly ElementMotion _motion;

        public Layer()
        {
            _placeholder.Child = _icon;
            _picture.Background = _brush;
            _motion = ElementMotion.For(_picture);
            Root.Children.Add(_placeholder);
            Root.Children.Add(_picture);
        }

        public Grid Root { get; } = new();
        public ImageSource? Image { get; private set; }

        public void SetTile(double size, double cornerRadius)
        {
            _placeholder.CornerRadius = _picture.CornerRadius = new CornerRadius(cornerRadius);
            _icon.FontSize = Math.Max(size * IconSize, 1);
        }

        public void Show(ImageSource? image)
        {
            _brush.ImageSource = Image = image;
            _motion.Opacity.Set(image is null ? 0 : 1);
        }

        public void FadeIn(ImageSource image)
        {
            Show(image);
            _motion.Opacity.Set(0);
            _motion.Opacity.Animate(1, MotionDefaults.Profile.FadeIn);
        }

        public void Clear() => Show(null);
    }
}
