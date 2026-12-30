using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace Island.App.Controls;

/// <summary>Small status pill such as "1 pending": colored text on a dark tint of the same color.</summary>
public sealed partial class Capsule : Grid
{
    private readonly TextBlock _text;

    public Capsule(string text, Color color)
    {
        _text = Ui.Number(text, Tokens.TextCaption, color, Tokens.Semibold);
        Children.Add(_text);
        MinHeight = 22;
        Padding = new Thickness(Tokens.S2, 2, Tokens.S2, 3);
        CornerRadius = new CornerRadius(11);
        Background = Tokens.Brush(Tokens.Tint(color, 0.2));
        BorderBrush = Tokens.Brush(color);
        BorderThickness = new Thickness(Tokens.ControlOutlineThickness);
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public string Text { get => _text.Text; set => _text.Text = value; }
}
