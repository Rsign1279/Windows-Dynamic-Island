using Island.App.Controls;
using Island.App.Motion;
using Island.Core.Media;
using Island.Core.Motion;
using Island.Core.Settings;
using Island.Core.Activities;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.System.Power;
using Windows.UI;
using Windows.UI.Text;

namespace Island.App.Views.Media;

/// <summary>What is playing, in all sizes. One set of elements is rearranged, so it can move between sizes.</summary>
public sealed partial class MediaView : IslandView
{
    private const double PeekHeight = 56, PeekMinWidth = 240, PeekMaxWidth = 380;
    private const double CompactArt = 24, PeekArt = 36, ExpandedArt = 40;
    private const double Pad = Tokens.S5, WaveHeight = 28, TransportHeight = 44, TimesHeight = 14, ExtrasHeight = 28;
    private const int SmallBars = 5, WideBars = 25;
    private const int CachedImages = 8;
    private static readonly TimeSpan ArtistDelay = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan SeekStep = TimeSpan.FromSeconds(5);

    private readonly AppServices _services;
    private readonly ColorTransition _accent = new(ToColor(Palette.Neutral.Primary));
    private readonly Grid _panel = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    private readonly ArtworkTransition _art = new(CompactArt, 6) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextTransition _title = new(() => Ui.Text("", Tokens.TextTitle, Tokens.TextPrimary, Tokens.Semibold)) { VerticalAlignment = VerticalAlignment.Top };
    private readonly TextTransition _artist = new(() => Ui.Text("", Tokens.TextBody, Tokens.TextSecondary)) { VerticalAlignment = VerticalAlignment.Top };
    private readonly WaveformVisualizer _wave;
    private readonly StackPanel _details = new() { VerticalAlignment = VerticalAlignment.Top };
    private readonly LineSlider _seek, _volume;
    private readonly TextBlock _elapsed = Time(HorizontalAlignment.Left), _total = Time(HorizontalAlignment.Right);
    private readonly Button _previous, _play, _next, _switcher;
    private readonly TextBlock _switcherText = Ui.Text("", Tokens.TextCaption, Tokens.TextSecondary);
    private readonly Grid _extras = new() { Height = ExtrasHeight, Margin = new Thickness(0, Tokens.S2, 0, 0) };
    private readonly StackPanel _volumeRow = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = Tokens.S2 };
    private readonly DispatcherQueueTimer _clock;
    private readonly List<(string Hash, BitmapImage Image)> _images = []; // most recent last

    private readonly record struct Shown(string Key, string? Hash, string Title, string Subtitle);
    private Shown? _requested;
    private MediaSnapshot? _media;
    private IslandSize _size = IslandSize.Compact;
    private double _peekWidth = PeekMinWidth;
    private bool _active, _hasExtras;
    private int _refreshQueued;
    private IDisposable? _hold;

    public MediaView(AppServices services)
    {
        _services = services;
        _wave = new(services.Spectrum, _accent.Brush);
        _seek = new(_accent.Brush, "Position", 0.02, DescribePosition);
        _seek.Dragging += OnSeekDragging;
        _seek.Committed += OnSeekCommitted;
        _volume = new(_accent.Brush.Compositor.CreateColorBrush(Tokens.TextSecondary), "App volume", 0.05, v => $"{v:P0}") { Width = 110 };
        _volume.Dragging += v => { Hold(v is not null); if (v is { } level) _services.Media.SetVolume(level); };
        _volume.Committed += v => _services.Media.SetVolume(v);

        _previous = HoverMotion.Attach(Ui.IconButton("\uE892", "Previous track", () => Run(m => m.PreviousAsync()), 18, 40));
        _play = HoverMotion.Attach(Ui.IconButton("\uE768", "Play", () => Run(m => m.PlayPauseAsync()), 18, TransportHeight));
        Ui.Style(_play, Tokens.Fill);
        _next = HoverMotion.Attach(Ui.IconButton("\uE893", "Next track", () => Run(m => m.NextAsync()), 18, 40));

        _switcher = new Button { HorizontalAlignment = HorizontalAlignment.Left, Height = ExtrasHeight, CornerRadius = new CornerRadius(ExtrasHeight / 2) };
        Ui.Style(_switcher, Tokens.Fill);
        _switcher.Padding = new Thickness(Tokens.S3, 0, Tokens.S3, 0);
        _switcherText.MaxWidth = 130;
        _switcher.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = Tokens.S2,
            Children = { _switcherText, Ui.Icon("\uE70D", 10, Tokens.TextSecondary) },
        };
        _switcher.Click += (_, _) => ShowSessions();

        _volumeRow.Children.Add(Ui.Icon("\uE767", 14, Tokens.TextSecondary));
        _volumeRow.Children.Add(_volume);
        _extras.Children.Add(_switcher);
        _extras.Children.Add(_volumeRow);

        var transport = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = Tokens.S5, HorizontalAlignment = HorizontalAlignment.Center,
            Height = TransportHeight, Children = { _previous, _play, _next },
        };
        _details.Children.Add(_seek);
        _details.Children.Add(new Grid { Height = TimesHeight, Children = { _elapsed, _total } });
        _details.Children.Add(transport);
        _details.Children.Add(_extras);

        foreach (var child in (UIElement[])[_art, _title, _artist, _wave, _details]) _panel.Children.Add(child);
        Children.Add(_panel);

        _clock = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(1);
        _clock.Tick += (_, _) => ShowTimes();
        ApplySize(IslandSize.Compact);
    }

    public override UIElement? InitialFocus => _play;

    public override Size PreferredSize(IslandSize size) => size switch
    {
        IslandSize.Expanded => new(Tokens.ExpandedWidth, DetailsTop + LineSlider.HitHeight + TimesHeight + TransportHeight
            + (_hasExtras ? ExtrasHeight + Tokens.S2 : 0) + Tokens.S4),
        IslandSize.Peek => new(_peekWidth, PeekHeight),
        _ => new(Tokens.CompactMinWidth, Tokens.CompactHeight),
    };

    private static double WaveTop => Pad + ExpandedArt + Tokens.S3;
    private static double DetailsTop => WaveTop + WaveHeight + Tokens.S1;

    public override void ApplySize(IslandSize size)
    {
        var opening = _active && size == IslandSize.Expanded && _size != IslandSize.Expanded;
        _size = size;
        LayoutMotion.Animate(this, [_art, _title, _artist, _wave], Arrange);
        if (opening) EntranceMotion.Play([_seek, _elapsed, _total, _previous, _play, _next, _extras]);
        UpdateClock();
    }

    private void Arrange()
    {
        var size = PreferredSize(_size);
        (_panel.Width, _panel.Height) = (size.Width, size.Height);
        var text = _size is IslandSize.Peek or IslandSize.Expanded;
        _title.Visibility = _artist.Visibility = text ? Visibility.Visible : Visibility.Collapsed;
        _details.Visibility = _size == IslandSize.Expanded ? Visibility.Visible : Visibility.Collapsed;

        if (_size == IslandSize.Expanded)
        {
            _art.SetTile(ExpandedArt, 10);
            _art.Margin = new Thickness(Pad, Pad, 0, 0);
            Texts(Pad + ExpandedArt + Tokens.S3, Pad + 1, Pad);
            _wave.SetShape(WideBars, WaveHeight);
            _wave.HorizontalAlignment = HorizontalAlignment.Center;
            _wave.VerticalAlignment = VerticalAlignment.Top;
            _wave.Margin = new Thickness(0, WaveTop, 0, 0);
            _details.Margin = new Thickness(Pad, DetailsTop, Pad, 0);
            return;
        }

        var (tile, radius, inset) = _size == IslandSize.Peek ? (PeekArt, 9.0, 10.0) : (CompactArt, 6.0, Tokens.S2);
        _art.SetTile(tile, radius);
        _art.Margin = new Thickness(inset, (size.Height - tile) / 2, 0, 0);
        _wave.SetShape(SmallBars, 16);
        _wave.HorizontalAlignment = HorizontalAlignment.Right;
        _wave.VerticalAlignment = VerticalAlignment.Center;
        _wave.Margin = new Thickness(0, 0, _size == IslandSize.Peek ? Tokens.S4 : Tokens.S3, 0);
        if (_size == IslandSize.Peek) Texts(inset + PeekArt + Tokens.S3, 9, Tokens.S4 + _wave.Width + Tokens.S3);

        void Texts(double left, double top, double right)
        {
            _title.Margin = new Thickness(left, top, right, 0);
            _artist.Margin = new Thickness(left, top + 20, right, 0);
        }
    }

    public override void Activate()
    {
        if (_active) return;
        _active = true;
        _requested = null; // whatever changed while hidden appears without a transition
        _services.Media.Changed += OnMediaChanged;
        _services.Settings.Changed += OnSettingsChanged;
        PowerManager.EnergySaverStatusChanged += OnPowerChanged;
        MotionDefaults.ProfileChanged += ApplySettings;
        Refresh();
        ApplySettings();
        _wave.Activate();
        UpdateClock();
    }

    public override void Deactivate()
    {
        if (!_active) return;
        _active = false;
        _services.Media.Changed -= OnMediaChanged;
        _services.Settings.Changed -= OnSettingsChanged;
        PowerManager.EnergySaverStatusChanged -= OnPowerChanged;
        MotionDefaults.ProfileChanged -= ApplySettings;
        _wave.Deactivate();
        _clock.Stop();
        Hold(false);
    }

    // These arrive on other threads. A burst leads to one refresh.
    private void OnMediaChanged()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 0 && !DispatcherQueue.TryEnqueue(RunQueued)) _refreshQueued = 0;
        void RunQueued()
        {
            _refreshQueued = 0;
            if (_active) Refresh();
        }
    }

    private void OnSettingsChanged(IslandSettings before, IslandSettings after) => DispatcherQueue.TryEnqueue(ApplySettings);
    private void OnPowerChanged(object? sender, object e) => DispatcherQueue.TryEnqueue(ApplySettings);

    private void ApplySettings()
    {
        if (!_active) return;
        var settings = _services.Settings.Current;
        var saving = settings.BatterySaver && PowerManager.EnergySaverStatus == EnergySaverStatus.On;
        _wave.Configure(settings.Visualizer, still: saving || settings.ReducedMotion || MotionDefaults.Profile.ReducedMotion);
        ShowAccent(_media);
    }

    private void Refresh()
    {
        var media = _media = _services.Media.Current;
        var playing = media?.State == PlaybackState.Playing;
        _wave.SetPlaying(playing);

        var commands = media?.Commands ?? MediaCommands.None;
        Enable(_previous, commands.HasFlag(MediaCommands.Previous));
        Enable(_next, commands.HasFlag(MediaCommands.Next));
        Enable(_play, commands.HasFlag(playing ? MediaCommands.Pause : MediaCommands.Play));
        var action = playing ? "Pause" : "Play";
        if (AutomationProperties.GetName(_play) != action)
        {
            ((FontIcon)_play.Content).Glyph = playing ? "\uE769" : "\uE768";
            AutomationProperties.SetName(_play, action);
            ToolTipService.SetToolTip(_play, action);
        }

        ShowProgress();
        ShowExtras(commands);
        UpdateClock();

        var shown = media is null
            ? new Shown("", null, "Nothing playing", "Start music or a video in any app")
            : new Shown(media.TrackKey, media.Artwork?.Hash, media.Title ?? "No title available", Subtitle(media));
        if (shown != _requested) ShowTrack(shown, media);
    }

    private static string Subtitle(MediaSnapshot media) => media switch
    {
        { Artist: { } artist, Album: { } album } => $"{artist} \u00B7 {album}",
        { Artist: { } artist } => artist,
        _ => $"No artist \u00B7 {media.AppName}",
    };

    /// <summary>Decodes the picture first, so that artwork, text and color change in the same frame.</summary>
    private async void ShowTrack(Shown shown, MediaSnapshot? media)
    {
        // Without a previous track there is nothing to slide away from.
        var direction = _requested is null or { Key: "" } || media is null || !IsLoaded ? SlideDirection.None
            : _services.Media.Direction == NavigationDirection.Previous ? SlideDirection.Previous : SlideDirection.Next;
        var animate = _active;
        _requested = shown;
        var image = media?.Artwork is { } artwork ? await DecodeAsync(artwork) : null;
        if (_requested != shown) return; // a newer track took over while decoding

        var isNew = _art.TrackKey != shown.Key;
        if (!animate || !isNew) direction = SlideDirection.None;
        if (isNew) _art.Show(shown.Key, image, direction);
        else if (image is not null) _art.TrySetImage(shown.Key, image);
        _title.SetText(shown.Title, direction);
        _artist.SetText(shown.Subtitle, direction, isNew ? ArtistDelay : default);
        ShowAccent(media);
        AutomationProperties.SetName(this, media is null ? shown.Title : $"{shown.Title}, {shown.Subtitle}, {media.AppName}");

        var width = Math.Clamp(Math.Ceiling(10 + PeekArt + Tokens.S3 + TextWidth(shown) + Tokens.S3
            + WaveformVisualizer.WidthFor(SmallBars) + Tokens.S4), PeekMinWidth, PeekMaxWidth);
        if (Math.Abs(width - _peekWidth) < 1) return;
        _peekWidth = width;
        if (_size == IslandSize.Peek)
        {
            Arrange();
            InvalidatePreferredSize();
        }
    }

    private static double TextWidth(Shown shown)
    {
        static double Measure(string text, double size, FontWeight weight)
        {
            var block = Ui.Text(text, size, null, weight);
            block.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            return block.DesiredSize.Width;
        }
        return Math.Max(Measure(shown.Title, Tokens.TextTitle, Tokens.Semibold), Measure(shown.Subtitle, Tokens.TextBody, Tokens.Regular));
    }

    private async Task<BitmapImage?> DecodeAsync(Artwork artwork)
    {
        var index = _images.FindIndex(i => i.Hash == artwork.Hash);
        if (index >= 0)
        {
            var known = _images[index];
            _images.RemoveAt(index);
            _images.Add(known);
            return known.Image;
        }
        try
        {
            using var memory = new MemoryStream(artwork.Bytes, writable: false);
            using var stream = memory.AsRandomAccessStream();
            var image = new BitmapImage { DecodePixelHeight = 128, DecodePixelType = DecodePixelType.Physical }; // sharp at 40 DIPs and 300 %
            await image.SetSourceAsync(stream);
            // The same picture must stay the same instance, or it would cross-fade with itself.
            if (_images.Find(i => i.Hash == artwork.Hash) is { Image: { } other }) return other;
            _images.Add((artwork.Hash, image));
            if (_images.Count > CachedImages) _images.RemoveAt(0);
            return image;
        }
        catch (Exception ex)
        {
            _services.Log.Error("media", "Artwork could not be shown", ex);
            return null;
        }
    }

    private void ShowAccent(MediaSnapshot? media)
    {
        var palette = _services.Settings.Current.AdaptiveColor && media?.Artwork is { } artwork ? artwork.Palette : Palette.Neutral;
        _accent.To(ToColor(palette.Primary));
    }

    private void ShowProgress()
    {
        var media = _media;
        var now = DateTimeOffset.UtcNow;
        if (media is { Duration: { } duration } && PlaybackClock.Progress(media, now) is { } progress)
        {
            var rate = media.State == PlaybackState.Playing ? media.PlaybackRate / duration.TotalSeconds : 0;
            _seek.SetValue(progress, rate, tolerance: 0.75 / Math.Max(1, duration.TotalSeconds));
            _seek.KeyboardStep = Math.Clamp(SeekStep / duration, 0.0001, 0.5);
            _seek.IsEnabled = media.Commands.HasFlag(MediaCommands.Seek);
            ToolTipService.SetToolTip(_total, null);
        }
        else
        {
            _seek.SetValue(0);
            _seek.IsEnabled = false;
            ToolTipService.SetToolTip(_total, media is null ? null : $"{media.AppName} does not report a position");
        }
        ShowTimes();
    }

    private void ShowTimes()
    {
        if (_size != IslandSize.Expanded) return;
        var duration = _media?.Duration;
        _total.Text = duration is { } d ? PlaybackClock.Format(d) : "--:--";
        _elapsed.Text = duration is { } length && _seek.IsDragging ? PlaybackClock.Format(length * _seek.Value)
            : duration is not null && PlaybackClock.PositionAt(_media!, DateTimeOffset.UtcNow) is { } p ? PlaybackClock.Format(p) : "--:--";
        if (_hasExtras && !_volume.IsDragging && _services.Media.GetVolume() is { } volume) _volume.SetValue(volume, tolerance: 0.005);
    }

    private string DescribePosition(double value) =>
        _media?.Duration is { } d ? $"{PlaybackClock.Format(d * value)} of {PlaybackClock.Format(d)}" : "Unknown";

    /// <summary>The line moves by itself; this only updates the digits, and only while they can be seen.</summary>
    private void UpdateClock()
    {
        if (_active && _size == IslandSize.Expanded) ShowTimes();
        if (_active && _size == IslandSize.Expanded && _media?.State == PlaybackState.Playing) _clock.Start();
        else _clock.Stop();
    }

    private void ShowExtras(MediaCommands commands)
    {
        var several = _services.Media.Sessions.Count > 1;
        var volume = commands.HasFlag(MediaCommands.Volume);
        _switcher.Visibility = several ? Visibility.Visible : Visibility.Collapsed;
        _volumeRow.Visibility = volume ? Visibility.Visible : Visibility.Collapsed;
        _extras.Visibility = several || volume ? Visibility.Visible : Visibility.Collapsed;
        _switcherText.Text = _media?.AppName ?? "Choose app";
        AutomationProperties.SetName(_switcher, $"Playing from {_switcherText.Text}. Choose another app.");
        if (_hasExtras == (several || volume)) return;
        _hasExtras = !_hasExtras;
        if (_size != IslandSize.Expanded) return;
        Arrange();
        InvalidatePreferredSize();
    }

    private void ShowSessions()
    {
        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
        Add("Automatic", null, _services.Media.PinnedSessionId is null);
        menu.Items.Add(new MenuFlyoutSeparator());
        foreach (var session in _services.Media.Sessions) Add(session.AppName, session.Id, _services.Media.PinnedSessionId == session.Id);
        Hold(true);
        menu.Closed += (_, _) => Hold(false);
        menu.ShowAt(_switcher);

        void Add(string name, string? id, bool chosen)
        {
            var item = new ToggleMenuFlyoutItem { Text = name, IsChecked = chosen };
            item.Click += (_, _) => _services.Media.PinnedSessionId = id;
            menu.Items.Add(item);
        }
    }

    private void OnSeekDragging(double? value)
    {
        Hold(value is not null);
        ShowTimes();
    }

    private void OnSeekCommitted(double value)
    {
        if (_media?.Duration is { } duration) Run(m => m.SeekAsync(duration * value));
    }

    private async void Run(Func<IMediaService, Task<bool>> command)
    {
        var app = _media?.AppName;
        if (await command(_services.Media) || !_active) return;
        ShowProgress(); // a refused seek goes back to where playback is
        _services.Shell.Notify("The player did not respond", app);
    }

    private void Hold(bool hold)
    {
        if (hold) _hold ??= _services.Shell.HoldOpen();
        else
        {
            _hold?.Dispose();
            _hold = null;
        }
    }

    private static void Enable(Button button, bool enabled)
    {
        if (button.IsEnabled == enabled) return;
        button.IsEnabled = enabled;
        ((FontIcon)button.Content).Foreground = Tokens.Brush(enabled ? Tokens.TextPrimary : Tokens.Track);
    }

    private static TextBlock Time(HorizontalAlignment side)
    {
        var text = Ui.Text("--:--", Tokens.TextCaption, Tokens.TextSecondary);
        text.HorizontalAlignment = side;
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular); // digits must not shift as they change
        return text;
    }

    private static Color ToColor(Rgb c) => Color.FromArgb(255, c.R, c.G, c.B);
}
