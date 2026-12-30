using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.ViewManagement;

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
            IsTextScaleFactorEnabled = false, // icons sit in fixed-size hit targets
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
            MinHeight = Tokens.ControlHeight, // grows with the Windows text size
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(Tokens.InnerRadius),
        };
        Style(button, Tokens.Fill);
        button.Padding = new Thickness(Tokens.S3, Tokens.S1, Tokens.S3, Tokens.S1);
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>Filled text button as wide as its label, for the right side of a row.</summary>
    public static Button SmallButton(string label, Action onClick, Color? foreground = null)
    {
        var button = TextButton(label, onClick, foreground);
        button.HorizontalAlignment = HorizontalAlignment.Right;
        button.CornerRadius = new CornerRadius(8);
        return button;
    }

    /// <summary>Flat button with the token hover and pressed fills, the shared focus ring and a visible disabled state.</summary>
    public static void Style(Button b, Color rest)
    {
        b.Padding = new Thickness(0);
        b.BorderThickness = new Thickness(rest.A == 0 ? 0 : Tokens.ControlOutlineThickness);
        b.BorderBrush = Tokens.Brush(Tokens.Outline);
        b.Background = Tokens.Brush(rest);
        Override(b,
            ("ButtonBackground", rest),
            ("ButtonBackgroundPointerOver", Tokens.FillHover),
            ("ButtonBackgroundPressed", Tokens.FillPressed),
            ("ButtonBackgroundDisabled", rest),
            ("ButtonBorderBrushPointerOver", Tokens.Outline),
            ("ButtonBorderBrushPressed", Tokens.Outline),
            ("ButtonBorderBrushDisabled", Tokens.Outline),
            ("ButtonForegroundPointerOver", Tokens.TextPrimary),
            ("ButtonForegroundPressed", Tokens.TextPrimary),
            ("ButtonForegroundDisabled", Tokens.TextPrimary));
        FocusRing(b);
        // The content has its own foreground, which the template's Disabled state does not reach.
        b.IsEnabledChanged += (_, _) => b.Opacity = b.IsEnabled ? 1 : Tokens.DisabledOpacity;
    }

    /// <summary>
    /// Overrides brush resources of one control's template (lightweight styling). The key must be a brush in
    /// WinUI's generic.xaml; a few ToggleSwitch keys are colors, and a wrong type fails when the template loads.
    /// </summary>
    public static void Override(FrameworkElement element, params (string Key, Color Color)[] brushes)
    {
        foreach (var (key, color) in brushes) element.Resources[key] = Tokens.Brush(color);
    }

    /// <summary>2-DIP white ring with a black inner line, drawn inside the bounds so that nothing clips it.</summary>
    public static void FocusRing(FrameworkElement element)
    {
        element.FocusVisualPrimaryBrush = Tokens.Brush(Tokens.TextPrimary);
        element.FocusVisualPrimaryThickness = new Thickness(2);
        element.FocusVisualSecondaryBrush = Tokens.Brush(Tokens.Surface);
        element.FocusVisualSecondaryThickness = new Thickness(1);
        element.FocusVisualMargin = new Thickness(0);
    }

    /// <summary>Text that may take several lines, for descriptions and errors.</summary>
    public static TextBlock Paragraph(string? text, Color? color = null, int maxLines = 0)
    {
        var block = Text(text, Tokens.TextCaption, color ?? Tokens.TextSecondary);
        block.TextWrapping = TextWrapping.Wrap;
        block.MaxLines = maxLines;
        return block;
    }

    /// <summary>Text whose digits keep one width, for times, counts and percentages that change in place.</summary>
    public static TextBlock Number(string? text, double size = Tokens.TextCaption, Color? color = null, FontWeight? weight = null)
    {
        var block = Text(text, size, color ?? Tokens.TextSecondary, weight);
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return block;
    }

    /// <summary>Title of a group. Screen readers can jump between these.</summary>
    public static TextBlock SectionHeader(string text)
    {
        var block = Text(text, Tokens.TextCaption, Tokens.TextSecondary, Tokens.Semibold);
        AutomationProperties.SetHeadingLevel(block, AutomationHeadingLevel.Level2);
        return block;
    }

    /// <summary>
    /// Vertical scroller with WinUI's thin overlay bar. Leave 12 DIPs free on the right of the content, and keep the
    /// viewer 8 DIPs from the right and 16 from the bottom edge of an expanded panel so the corner does not cut the bar.
    /// </summary>
    public static ScrollViewer Scroll(FrameworkElement content)
    {
        var viewer = new ScrollViewer
        {
            Content = content,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var clear = Clear;
        Override(viewer,
            ("ScrollBarTrackFill", clear), ("ScrollBarTrackFillPointerOver", clear),
            ("ScrollBarTrackStroke", clear), ("ScrollBarTrackStrokePointerOver", clear),
            ("ScrollBarThumbBackground", Tokens.Outline), ("ScrollBarPanningThumbBackground", Tokens.Outline),
            ("ScrollBarThumbFill", Tokens.Outline), ("ScrollBarThumbFillPointerOver", Tokens.TextTertiary),
            ("ScrollBarThumbFillPressed", Tokens.TextTertiary));
        return viewer;
    }

    /// <summary>Single-line text field. <paramref name="name"/> is the accessible name.</summary>
    public static TextBox TextField(string name, string placeholder, int maxLength = 260)
    {
        var box = new TextBox { PlaceholderText = placeholder, MaxLength = maxLength, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
        StyleField(box, name);
        return box;
    }

    /// <summary>Field for a secret. Its content is masked and never leaves the control unless read by the caller.</summary>
    public static PasswordBox SecretField(string name, string placeholder, int maxLength = 512)
    {
        var box = new PasswordBox { PlaceholderText = placeholder, MaxLength = maxLength };
        StyleField(box, name);
        return box;
    }

    private static void StyleField(Control box, string name)
    {
        box.FontFamily = Tokens.Font;
        box.FontSize = Tokens.TextBody;
        box.MinHeight = Tokens.ControlHeight;
        box.CornerRadius = new CornerRadius(8);
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(box, name);
        Override(box,
            ("TextControlBackground", Tokens.Fill), ("TextControlBackgroundPointerOver", Tokens.FillHover), ("TextControlBackgroundFocused", Tokens.Fill),
            ("TextControlForeground", Tokens.TextPrimary), ("TextControlForegroundPointerOver", Tokens.TextPrimary), ("TextControlForegroundFocused", Tokens.TextPrimary),
            ("TextControlPlaceholderForeground", Tokens.TextTertiary), ("TextControlPlaceholderForegroundPointerOver", Tokens.TextTertiary), ("TextControlPlaceholderForegroundFocused", Tokens.TextTertiary),
            ("TextControlBorderBrush", Tokens.Outline), ("TextControlBorderBrushPointerOver", Tokens.Outline), ("TextControlBorderBrushFocused", Tokens.TextPrimary));
        box.Resources["TextControlBorderThemeThickness"] = new Thickness(1);
        box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(2);
    }

    /// <summary>
    /// Has a screen reader read the text without moving focus. WinUI gives panels no automation
    /// peer, so this only works on text blocks and controls.
    /// </summary>
    public static void Announce(TextBlock text)
    {
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        // Low priority, so that text which has just been shown is loaded and laid out first.
        text.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            FrameworkElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
    }

    /// <summary>Size the text will take, including the Windows text size setting. For views that size themselves to a message.</summary>
    public static Size MeasureText(string text, double size, FontWeight weight, double maxWidth = double.PositiveInfinity, int maxLines = 1)
    {
        var probe = Text(text, size, weight: weight);
        probe.TextWrapping = maxLines == 1 ? TextWrapping.NoWrap : TextWrapping.Wrap;
        probe.MaxLines = maxLines;
        probe.Measure(new Size(maxWidth, double.PositiveInfinity));
        return probe.DesiredSize;
    }

    /// <summary>The Windows "text size" setting, 1 to 2.25. Text blocks apply it themselves; fixed layouts must allow for it.</summary>
    public static double TextScale => new UISettings().TextScaleFactor;

    public static T At<T>(this T element, int row = 0, int column = 0, int columnSpan = 1) where T : FrameworkElement
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetColumnSpan(element, columnSpan);
        return element;
    }
}
