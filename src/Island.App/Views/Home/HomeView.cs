using Island.App.Controls;
using Island.Core.Activities;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace Island.App.Views.Home;

/// <summary>
/// What the island shows when nothing else is active: one line of real status and the way to every panel.
/// Compact, it is the status line alone.
/// </summary>
public sealed partial class HomeView : IslandView
{
    private const double Edge = 12;      // tiles to the panel edge
    private const double Top = 14;
    private const double HeaderHeight = 32, HeaderGap = 6;
    private const double IconSize = 20, IconGap = 6, TilePadding = 11;
    private const double CompactIcon = 14;

    private readonly AppServices _services;
    private readonly Grid _full = new() { Margin = new Thickness(Edge, Top, Edge, Edge) };
    private readonly Grid _tiles = new() { XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled };
    private readonly TextBlock _status = Ui.Text(null, Tokens.TextTitle, weight: Tokens.Semibold);
    private readonly Grid _compact = new() { Padding = new Thickness(Tokens.S3, 0, Tokens.S3, 0), ColumnSpacing = Tokens.S2 };
    private readonly ContentPresenter _compactIcon = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _compactStatus = Ui.Text(null, Tokens.TextBody, weight: Tokens.Semibold);

    private HomeStatus? _shown;
    private bool _hasMusic;
    private double _textScale = 1;
    private double _compactWidth = Tokens.CompactMinWidth;

    public HomeView(AppServices services)
    {
        _services = services;
        RequestedTheme = ElementTheme.Dark;

        _full.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _full.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _full.RowSpacing = HeaderGap;
        var header = new Grid { MinHeight = HeaderHeight, ColumnSpacing = Tokens.S2 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _status.Margin = new Thickness(Edge, 0, 0, 0);
        AutomationProperties.SetHeadingLevel(_status, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        header.Children.Add(_status);
        header.Children.Add(Ui.IconButton(Icons.Settings, "Settings", () => Open(ActivityKind.Settings), 16, HeaderHeight).At(column: 1));
        _full.Children.Add(header);
        _full.Children.Add(_tiles.At(row: 1));
        Children.Add(_full);

        _compact.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _compact.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _compact.Children.Add(_compactIcon);
        _compact.Children.Add(_compactStatus.At(column: 1));
        Children.Add(_compact);

        Refresh();
    }

    public override UIElement? InitialFocus => _tiles.Children.FirstOrDefault();

    public override Size PreferredSize(IslandSize size) => size is IslandSize.Compact or IslandSize.Dormant
        ? new Size(_compactWidth, Tokens.CompactHeight)
        : new Size(Tokens.ExpandedWidth, Top + Math.Max(HeaderHeight, 20 * _textScale) + HeaderGap + Rows * TileHeight + Edge);

    public override void ApplySize(IslandSize size)
    {
        var compact = size is IslandSize.Compact or IslandSize.Dormant;
        _compact.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        _full.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
    }

    public override void Activate()
    {
        _services.Media.Changed += OnChanged;
        _services.Agents.Changed += OnChanged;
        _services.Shelf.Changed += OnChanged;
        Refresh();
    }

    public override void Deactivate()
    {
        _services.Media.Changed -= OnChanged;
        _services.Agents.Changed -= OnChanged;
        _services.Shelf.Changed -= OnChanged;
    }

    private void OnChanged() => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        var hasMusic = _services.Media.Current is not null;
        var textScale = Ui.TextScale;
        var rebuild = _tiles.Children.Count == 0 || hasMusic != _hasMusic || textScale != _textScale;
        if (rebuild)
        {
            (_hasMusic, _textScale) = (hasMusic, textScale);
            BuildTiles();
        }

        var status = HomeStatus.From(_services.Media.Current, _services.Agents.Sessions, _services.Agents.PendingApprovals.Count, _services.Shelf.Items.Count);
        if (status == _shown && !rebuild) return;
        _shown = status;
        var color = status.NeedsAttention ? Tokens.Attention : Tokens.TextPrimary;
        foreach (var text in (TextBlock[])[_status, _compactStatus])
        {
            text.Text = status.Text;
            text.Foreground = Tokens.Brush(color);
        }
        var glyph = Glyph(status.Kind);
        _compactIcon.Content = glyph is null ? null : Ui.Icon(glyph, CompactIcon, color);
        _compactIcon.Visibility = glyph is null ? Visibility.Collapsed : Visibility.Visible;
        _compactStatus.HorizontalAlignment = glyph is null ? HorizontalAlignment.Center : HorizontalAlignment.Left;

        var width = Ui.MeasureText(status.Text, Tokens.TextBody, Tokens.Semibold).Width + 2 * Tokens.S3 + (glyph is null ? 0 : CompactIcon + Tokens.S2);
        _compactWidth = Math.Clamp(Math.Ceiling(width), Tokens.CompactMinWidth, Tokens.CompactMaxWidth);
        InvalidatePreferredSize();
    }

    private static string? Glyph(ActivityKind kind) => kind switch
    {
        ActivityKind.Agents => Icons.Agents,
        ActivityKind.Media => Icons.Music,
        ActivityKind.FileShelf => Icons.Files,
        _ => null,
    };

    // A single row fits the labels up to about 115% text size; beyond that two rows keep them whole.
    private int Columns => _textScale > 1.15 ? 3 : _hasMusic ? 6 : 5;
    private int Rows => _textScale > 1.15 ? 2 : 1;
    private double TileHeight => 2 * TilePadding + IconSize + IconGap + Math.Ceiling(16 * _textScale);

    private void BuildTiles()
    {
        _tiles.Children.Clear();
        _tiles.ColumnDefinitions.Clear();
        _tiles.RowDefinitions.Clear();
        for (var c = 0; c < Columns; c++) _tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < Rows; r++) _tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        if (_hasMusic) Add(Icons.Music, "Music", ActivityKind.Media);
        Add(Icons.Agents, "Agents", ActivityKind.Agents);
        Add(Icons.Usage, "Usage", ActivityKind.Usage);
        Add(Icons.Files, "Files", ActivityKind.FileShelf);
        Add(Icons.Clipboard, "Clipboard", ActivityKind.Clipboard);
        Add(Icons.Apps, "Apps", ActivityKind.Launcher);
    }

    private void Add(string glyph, string label, ActivityKind kind)
    {
        var content = new StackPanel { Spacing = IconGap };
        content.Children.Add(Ui.Icon(glyph, IconSize));
        var text = Ui.Text(label, Tokens.TextCaption, Tokens.TextSecondary);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        content.Children.Add(text);

        var tile = new Button { Content = content, Height = TileHeight, HorizontalAlignment = HorizontalAlignment.Stretch };
        Ui.Style(tile, Tokens.Surface);
        tile.BorderThickness = new Thickness(0);
        tile.CornerRadius = new CornerRadius(Tokens.Concentric(Tokens.ExpandedRadius, Edge));
        AutomationProperties.SetName(tile, label);
        tile.Click += (_, _) => Open(kind);
        var index = _tiles.Children.Count;
        _tiles.Children.Add(tile.At(index / Columns, index % Columns));
    }

    private void Open(ActivityKind kind) => _services.Shell.Open(kind);
}
