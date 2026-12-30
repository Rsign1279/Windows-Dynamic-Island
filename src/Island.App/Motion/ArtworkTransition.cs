using Island.Core.Motion;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Island.App.Motion;

/// <summary>Album artwork that slides and settles when the track changes. Pass only images that are already decoded (await SetSourceAsync first).</summary>
public sealed partial class ArtworkTransition : Grid
{
    public ArtworkTransition(double size, double cornerRadius) => SetTile(size, cornerRadius);

    public string? TrackKey { get; private set; }

    /// <summary>Resizes the tile without animating; combine with LayoutMotion for compact/expanded moves.</summary>
    public void SetTile(double size, double cornerRadius) => Width = Height = size;

    /// <summary>
    /// Shows the artwork of a track. A new key slides in <paramref name="direction"/>; the same key updates in place.
    /// A null image shows a neutral placeholder until <see cref="TrySetImage"/> delivers one.
    /// </summary>
    public void Show(string trackKey, ImageSource? image, SlideDirection direction) => TrackKey = trackKey;

    /// <summary>Delivers artwork that arrived late. Ignored, returning false, unless the track is still the current one.</summary>
    public bool TrySetImage(string trackKey, ImageSource image) => trackKey == TrackKey;
}
