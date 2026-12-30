using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.Text;

namespace Island.App.Controls;

/// <summary>Design tokens. Values are documented in DESIGN_SYSTEM.md; views use these, never literals.</summary>
public static class Tokens
{
    // Surface
    public static readonly Color Surface = Color.FromArgb(255, 0, 0, 0);
    public static readonly Color Fill = Color.FromArgb(255, 28, 28, 30);
    public static readonly Color FillHover = Color.FromArgb(255, 44, 44, 46);
    public static readonly Color FillPressed = Color.FromArgb(255, 36, 36, 38);
    public static readonly Color Track = Color.FromArgb(255, 58, 58, 60);

    // Text
    public static readonly Color TextPrimary = Color.FromArgb(255, 255, 255, 255);
    public static readonly Color TextSecondary = Color.FromArgb(255, 174, 174, 178);
    public static readonly Color TextTertiary = Color.FromArgb(255, 142, 142, 147);

    // Status
    public static readonly Color Attention = Color.FromArgb(255, 255, 159, 10);
    public static readonly Color Danger = Color.FromArgb(255, 255, 105, 97);
    public static readonly Color Success = Color.FromArgb(255, 48, 209, 88);
    public static readonly Color Info = Color.FromArgb(255, 100, 181, 255);

    // Type. Font families are properties: a FontFamily must be created on the UI thread.
    public static FontFamily Font => new("Segoe UI Variable Text, Segoe UI");
    public static FontFamily DisplayFont => new("Segoe UI Variable Display, Segoe UI");
    public static FontFamily IconFont => new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public const double TextCaption = 11, TextBody = 13, TextTitle = 15;
    public static FontWeight Regular => FontWeights.Normal;
    public static FontWeight Semibold => FontWeights.SemiBold;

    // Space: 4-DIP grid
    public const double S1 = 4, S2 = 8, S3 = 12, S4 = 16, S5 = 20, S6 = 24;

    // Geometry
    public const double DormantWidth = 120, DormantHeight = 10;
    public const double CompactHeight = 36, CompactMinWidth = 180;
    public const double ExpandedWidth = 400;
    public const double ExpandedRadius = 32;   // outer corner of expanded panels
    public const double PeekRadius = 26;
    public const double InnerRadius = 12;      // buttons and tiles inside a panel
    public const double ControlHeight = 32;

    public static SolidColorBrush Brush(Color c) => new(c);
}
