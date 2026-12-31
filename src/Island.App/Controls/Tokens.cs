using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.Text;

namespace Island.App.Controls;

/// <summary>Design tokens. Values are documented in DESIGN_SYSTEM.md; views use these, never literals.</summary>
public static class Tokens
{
    /// <summary>
    /// Set by the shell from Microsoft.UI.System.ThemeSettings before it builds any view, and again (followed by
    /// rebuilding the views) when it changes. The surface stays black; text, tracks and outlines get stronger.
    /// </summary>
    public static bool HighContrast { get; set; }

    // Surface
    public static readonly Color Surface = Gray(0);
    public static Color Fill => HighContrast ? Gray(0) : Color.FromArgb(255, 28, 28, 30);
    public static readonly Color FillHover = Color.FromArgb(255, 44, 44, 46);
    public static readonly Color FillPressed = Color.FromArgb(255, 36, 36, 38);
    /// <summary>Empty part of a progress bar. Decorative: never the only sign of a state.</summary>
    public static Color Track => HighContrast ? Gray(110) : Color.FromArgb(255, 58, 58, 60);
    /// <summary>Edge of a control that would otherwise be invisible, e.g. a toggle that is off. 4.1:1 on black.</summary>
    public static Color Outline => HighContrast ? Gray(255) : Color.FromArgb(255, 110, 110, 115);

    // Text
    public static readonly Color TextPrimary = Gray(255);
    public static Color TextSecondary => HighContrast ? TextPrimary : Color.FromArgb(255, 174, 174, 178);
    public static Color TextTertiary => HighContrast ? TextPrimary : Color.FromArgb(255, 152, 152, 157);

    // Status
    public static readonly Color Attention = Color.FromArgb(255, 255, 159, 10);
    public static readonly Color Danger = Color.FromArgb(255, 255, 105, 97);
    public static readonly Color Success = Color.FromArgb(255, 48, 209, 88);
    public static readonly Color Info = Color.FromArgb(255, 100, 181, 255);

    /// <summary>Selected or switched-on controls: a white fill with black content.</summary>
    public static readonly Color Selected = Gray(255);
    public static readonly Color OnSelected = Gray(0);
    public const double DisabledOpacity = 0.4;

    /// <summary>Edge of the whole surface. Zero outside high contrast.</summary>
    public static double SurfaceOutlineThickness => HighContrast ? 2 : 0;
    public static readonly Color SurfaceOutline = Gray(255);
    /// <summary>Edge of filled controls. Zero outside high contrast.</summary>
    public static double ControlOutlineThickness => HighContrast ? 1 : 0;

    // Type. Font families are properties: a FontFamily must be created on the UI thread.
    public static FontFamily Font => new("Segoe UI Variable Text, Segoe UI");
    public static FontFamily DisplayFont => new("Segoe UI Variable Display, Segoe UI");
    public static FontFamily IconFont => new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public const double TextCaption = 12, TextBody = 13, TextTitle = 15;
    public static FontWeight Regular => FontWeights.Normal;
    public static FontWeight Semibold => FontWeights.SemiBold;

    // Space: 4-DIP grid
    public const double S1 = 4, S2 = 8, S3 = 12, S4 = 16, S5 = 20, S6 = 24;

    // Geometry
    public const double DormantWidth = 120, DormantHeight = 10;
    public const double CompactHeight = 36, CompactMinWidth = 180, CompactMaxWidth = 300;
    public const double CompactInset = 8;      // from the end of the pill to its first element
    public const double CompactThumb = 24, CompactThumbRadius = 6;
    public const double HoverGrowX = 12, HoverGrowY = 4;
    public const double SatelliteSize = 36, SatelliteGap = 8;
    public const double PeekWidth = 360;
    public const double PeekInset = 16;
    public const double ExpandedWidth = 400;
    public const double ExpandedMaxHeight = 460;
    public const double ExpandedRadius = 32;   // outer corner of expanded panels
    public const double ExpandedInset = 20;    // content margin; ExpandedRadius - ExpandedInset = InnerRadius
    public const double PeekRadius = 26;
    public const double InnerRadius = 12;      // buttons and tiles inside a panel
    public const double ControlHeight = 32;

    public static SolidColorBrush Brush(Color c) => new(c);

    /// <summary>Corner radius of a shape that sits <paramref name="inset"/> inside a corner of <paramref name="outer"/>.</summary>
    public static double Concentric(double outer, double inset) => Math.Max(4, outer - inset);

    /// <summary><paramref name="c"/> at <paramref name="amount"/> over the black surface, as an opaque color.</summary>
    public static Color Tint(Color c, double amount) =>
        Color.FromArgb(255, (byte)(c.R * amount), (byte)(c.G * amount), (byte)(c.B * amount));

    private static Color Gray(byte v) => Color.FromArgb(255, v, v, v);
}
