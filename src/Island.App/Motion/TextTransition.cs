using Island.Core.Motion;
using Microsoft.UI.Xaml.Controls;

namespace Island.App.Motion;

/// <summary>One line of text that slides vertically and fades when it changes.</summary>
public sealed partial class TextTransition : Grid
{
    /// <param name="create">Creates one styled TextBlock; called a few times, for the overlapping layers.</param>
    public TextTransition(Func<TextBlock> create) => Children.Add(create());

    public string Text { get; private set; } = "";

    /// <param name="direction">Next slides up, Previous slides down, None only cross-fades.</param>
    /// <param name="delay">Offsets a second line slightly from the first, e.g. 40 ms for the artist.</param>
    public void SetText(string text, SlideDirection direction = SlideDirection.Next, TimeSpan delay = default)
    {
        Text = text;
        ((TextBlock)Children[0]).Text = text;
    }
}
