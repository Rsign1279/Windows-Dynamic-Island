using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;
using Windows.UI.Text;

namespace Island.App.Controls;

/// <summary>Factories for the few primitives every view shares.</summary>
public static class Ui
{
    private static readonly Color Clear = Color.FromArgb(0, 0, 0, 0);

    public static TextBlock Text(string? text, double size = Tokens.TextBody, Color? color = null, FontWeight? weight = null) => new()
    {
        Text = text ?? "",
        FontSize = size,
        FontFamily = Tokens.Font,
        FontWeight = weight ?? Tokens.Regular,
        Foreground = Tokens.Brush(color ?? Tokens.TextPrimary),
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A Segoe Fluent Icons glyph. Decorative, so hidden from screen readers.</summary>
    public static FontIcon Icon(string glyph, double size = 16, Color? color = null)
    {
        var icon = new FontIcon
        {
            Glyph = glyph, FontSize = size, FontFamily = Tokens.IconFont,
            Foreground = Tokens.Brush(color ?? Tokens.TextPrimary),
        };
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        return icon;
    }

    /// <summary>Icon-only button. <paramref name="name"/> is both the tooltip and the accessible name.</summary>
    public static Button IconButton(string glyph, string name, Action onClick, double iconSize = 16, double hitSize = 36)
    {
        var button = new Button { Content = Icon(glyph, iconSize), Width = hitSize, Height = hitSize, CornerRadius = new CornerRadius(hitSize / 2) };
        Style(button, Clear);
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>Filled text button, as in "Review request".</summary>
    public static Button TextButton(string label, Action onClick, Color? foreground = null)
    {
        var button = new Button
        {
            Content = Text(label, Tokens.TextBody, foreground, Tokens.Semibold),
            Height = Tokens.ControlHeight,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(Tokens.InnerRadius),
        };
        Style(button, Tokens.Fill);
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>Flat, borderless button with the token hover and pressed fills.</summary>
    public static void Style(Button b, Color rest)
    {
        b.Padding = new Thickness(0);
        b.BorderThickness = new Thickness(0);
        b.Background = Tokens.Brush(rest);
        void Set(string key, Color c) => b.Resources[key] = Tokens.Brush(c);
        Set("ButtonBackground", rest);
        Set("ButtonBackgroundPointerOver", Tokens.FillHover);
        Set("ButtonBackgroundPressed", Tokens.FillPressed);
        Set("ButtonBackgroundDisabled", rest);
        Set("ButtonForegroundPointerOver", Tokens.TextPrimary);
        Set("ButtonForegroundPressed", Tokens.TextPrimary);
        Set("ButtonForegroundDisabled", Tokens.Track);
    }

    public static T At<T>(this T element, int row = 0, int column = 0, int columnSpan = 1) where T : FrameworkElement
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetColumnSpan(element, columnSpan);
        return element;
    }
}
