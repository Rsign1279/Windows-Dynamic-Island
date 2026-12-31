using Island.App.Controls;
using Island.Core.Activities;
using Island.Core.Usage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.UI;

namespace Island.App.Views.Usage;

/// <summary>AI usage: a list of providers, the details of one provider, and a small warning.</summary>
public sealed partial class UsageView : IslandView
{
    private const double HeaderHeight = 36, RowHeight = 36, QuietRowHeight = 32, SectionHeight = 26, MetricHeight = 42;
    private const double LineHeight = 16, MaxPanelHeight = 460;
    private const string Back = "\uE72B", Chevron = "\uE76C", Gauge = "\uEC4A", Refresh = "\uE72C";

    private readonly AppServices _services;
    private readonly IUsageControl? _control;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(30) };
    private IslandSize _size = IslandSize.Expanded;
    private UsageWarning? _warning;
    private string? _selected;   // provider whose details are open
    private bool _showQuiet;     // the providers that are not connected
    private bool _editingKey;
    private bool _active;
    private string? _focusTarget; // rebuilding the panel must not lose keyboard focus
    private FocusState _focusState;
    private double _height = 120;

    public UsageView(AppServices services)
    {
        _services = services;
        _control = services.Usage as IUsageControl;
        _clock.Tick += (_, _) => { if (!_editingKey) Render(); }; // "Resets in" counts down
    }

    public override Size PreferredSize(IslandSize size) => size switch
    {
        IslandSize.Dormant => new(Tokens.DormantWidth, Tokens.DormantHeight),
        IslandSize.Compact => new(220, Tokens.CompactHeight),
        IslandSize.Peek => new(340, 76),
        _ => new(Tokens.ExpandedWidth, _height),
    };

    public override void ApplySize(IslandSize size)
    {
        _size = size;
        if (_active) Render(); // otherwise Activate does
    }

    public override void Bind(Activity activity)
    {
        // Called for every change on the island. Building the panel again would wipe a key being typed and scroll to the top.
        var warning = activity.Payload as UsageWarning;
        if (warning == _warning) return;
        _warning = warning;
        if (_active && !_editingKey) Render(); // Activate renders otherwise
    }

    public override void Activate()
    {
        _active = true;
        _services.Usage.Changed += OnChanged;
        if (_control is not null && _size == IslandSize.Expanded) _control.IsForeground = true;
        _clock.Start();
        Render();
    }

    public override void Deactivate()
    {
        _active = false;
        _services.Usage.Changed -= OnChanged;
        if (_control is not null) _control.IsForeground = false;
        _clock.Stop();
        (_selected, _showQuiet, _editingKey) = (null, false, false);
        Children.Clear(); // also drops a half-typed key
    }

    private void OnChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        // A refresh must not wipe a key while it is being typed.
        if (_active && !_editingKey) Render();
    });

    private void Render()
    {
        if (_active && XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is Control { Tag: string tag } focused)
            (_focusTarget, _focusState) = (_focusTarget ?? tag, focused.FocusState);
        Children.Clear();
        if (_active && _control is not null) _control.IsForeground = _size == IslandSize.Expanded;
        switch (_size)
        {
            case IslandSize.Dormant: break;
            case IslandSize.Compact: RenderCompact(); break;
            case IslandSize.Peek: RenderPeek(); break;
            default: RenderExpanded(); break;
        }
        (_focusTarget, _focusState) = (null, FocusState.Unfocused);
    }

    /// <summary>Names a control, and gives it the focus if its predecessor had it before the panel was rebuilt.</summary>
    private T Focusable<T>(T control, string tag) where T : Control
    {
        control.Tag = tag;
        if (tag == _focusTarget && _focusState != FocusState.Unfocused)
        {
            var state = _focusState;
            control.Loaded += (_, _) => control.Focus(state);
        }
        return control;
    }

    // ---- Compact and peek ----

    /// <summary>The metric of the warning, or the limit closest to running out.</summary>
    private (UsageSnapshot Snapshot, UsageMetric Metric)? Spotlight()
    {
        if (_warning is { } w) return (w.Snapshot, w.Metric);
        return _services.Usage.Snapshots.Where(UsageFormat.IsConnected)
            .Select(s => (Snapshot: s, Metric: UsageFormat.Headline(s)))
            .Where(x => x.Metric is not null)
            .OrderByDescending(x => x.Metric!.UsedPercent ?? -1)
            .Select(x => ((UsageSnapshot, UsageMetric)?)(x.Snapshot, x.Metric!)).FirstOrDefault();
    }

    private Color AccentFor(UsageSnapshot s) => _warning is not null ? Tokens.Attention : ProviderColor(s.ProviderId);

    private void RenderCompact()
    {
        var row = Columns(GridLength.Auto, Star(), GridLength.Auto);
        row.Padding = new Thickness(Tokens.S3, 0, Tokens.S4, 0);
        row.ColumnSpacing = Tokens.S2;
        if (Spotlight() is var (snapshot, metric))
        {
            row.Children.Add(Ui.Icon(Gauge, 14, AccentFor(snapshot)));
            row.Children.Add(Ui.Text(snapshot.DisplayName, weight: Tokens.Semibold).At(column: 1));
            row.Children.Add(Ui.Text(UsageFormat.Value(metric), color: _warning is null ? Tokens.TextSecondary : Tokens.Attention, weight: Tokens.Semibold).At(column: 2));
        }
        else
        {
            row.Children.Add(Ui.Icon(Gauge, 14, Tokens.TextTertiary));
            row.Children.Add(Ui.Text("AI Usage", weight: Tokens.Semibold).At(column: 1));
        }
        Children.Add(row);
    }

    private void RenderPeek()
    {
        if (Spotlight() is not var (snapshot, metric)) { RenderCompact(); return; }
        var now = DateTimeOffset.UtcNow;
        var row = Columns(GridLength.Auto, Star(), GridLength.Auto);
        row.Padding = new Thickness(Tokens.S5, 0, Tokens.S5, 0);
        row.ColumnSpacing = Tokens.S3;
        row.Children.Add(Ui.Icon(Gauge, 20, AccentFor(snapshot)));

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        text.Children.Add(Ui.Text(snapshot.DisplayName, Tokens.TextTitle, weight: Tokens.Semibold));
        text.Children.Add(Ui.Text(string.Join(" · ", new[] { metric.Label, UsageFormat.Resets(metric, now) }.OfType<string>()),
            Tokens.TextCaption, Tokens.TextSecondary));
        if (metric.UsedPercent is { } used)
        {
            var bar = Bar(used, AccentFor(snapshot));
            bar.Margin = new Thickness(0, Tokens.S1, 0, 0);
            text.Children.Add(bar);
        }
        row.Children.Add(text.At(column: 1));
        row.Children.Add(Ui.Text(UsageFormat.Value(metric), Tokens.TextTitle, _warning is null ? null : Tokens.Attention, Tokens.Semibold).At(column: 2));
        Children.Add(row);
    }

    // ---- Expanded ----

    private void RenderExpanded()
    {
        var snapshots = _services.Usage.Snapshots;
        var content = new Column();
        FrameworkElement header;
        if (snapshots.FirstOrDefault(s => s.ProviderId == _selected) is { } selected)
        {
            header = Header(selected.DisplayName, UsageFormat.State(selected, DateTimeOffset.UtcNow), () => Navigate(null));
            RenderDetails(content, selected);
        }
        else
        {
            header = Header("AI Usage", null, null);
            RenderList(content, snapshots);
        }

        var root = new Grid { Padding = new Thickness(Tokens.S5, Tokens.S3, Tokens.S5, Tokens.S4) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderHeight) });
        root.RowDefinitions.Add(new RowDefinition { Height = Star() });
        root.Children.Add(header);
        // Rows light up a little beyond their text. The scroll area would cut that off, also inside its own padding.
        content.Panel.Padding = new Thickness(Tokens.S2, 0, Tokens.S2, 0);
        root.Children.Add(new ScrollViewer
        {
            Content = content.Panel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            Margin = new Thickness(-Tokens.S2, 0, -Tokens.S2, 0),
        }.At(row: 1));
        Children.Add(root);

        double height = Math.Min(Tokens.S3 + HeaderHeight + content.Height + Tokens.S4, MaxPanelHeight);
        if (height == _height) return;
        _height = height;
        InvalidatePreferredSize();
    }

    private Grid Header(string title, string? state, Action? back)
    {
        var header = Columns(GridLength.Auto, Star(), GridLength.Auto, GridLength.Auto);
        header.ColumnSpacing = Tokens.S2;
        if (back is null) header.Margin = new Thickness(-Tokens.S2, 0, 0, 0); // the empty first column still has its spacing
        else header.Children.Add(Focusable(Ui.IconButton(Back, "Back to all providers", back, 12, 28), "back"));
        var text = Ui.Text(title, Tokens.TextTitle, weight: Tokens.Semibold).At(column: 1);
        AutomationProperties.SetHeadingLevel(text, AutomationHeadingLevel.Level1);
        header.Children.Add(text);
        if (state is not null) header.Children.Add(Ui.Text(state, Tokens.TextCaption, Tokens.TextSecondary).At(column: 2));
        header.Children.Add(Focusable(Ui.IconButton(Refresh, "Refresh usage", RefreshNow, 12, 28), "refresh").At(column: 3));
        return header;
    }

    private void RenderList(Column content, IReadOnlyList<UsageSnapshot> snapshots)
    {
        var connected = snapshots.Where(UsageFormat.IsConnected).ToList();
        var quiet = snapshots.Where(s => !UsageFormat.IsConnected(s)).ToList();
        if (snapshots.Count == 0)
        {
            AddParagraph(content, "Reading usage. If every provider is turned off, turn one on in Settings.");
            return;
        }
        if (connected.Count == 0)
            AddParagraph(content, "Nothing to show yet. Claude Code, Codex and Gemini CLI appear here once you have used them on this PC. "
                + "GitHub Copilot and OpenRouter need a key; open them below to add one.");
        foreach (var snapshot in connected) content.Add(ProviderRow(snapshot), RowHeight);

        if (quiet.Count == 0) return;
        if (connected.Count == 0 || _showQuiet)
            foreach (var snapshot in quiet) content.Add(QuietRow(snapshot), QuietRowHeight);
        else
            content.Add(RowButton("quiet", $"{quiet.Count} not connected", () => { _showQuiet = true; Render(); }, null, QuietRowHeight), QuietRowHeight);
    }

    private Button ProviderRow(UsageSnapshot s)
    {
        var now = DateTimeOffset.UtcNow;
        var metric = UsageFormat.Headline(s);
        var state = UsageFormat.State(s, now);
        bool stale = state == "Stale";
        var row = Columns(new GridLength(108), Star(), metric?.UsedPercent is null ? GridLength.Auto : new GridLength(44));
        row.ColumnSpacing = Tokens.S3;
        row.Children.Add(Ui.Text(s.DisplayName, color: stale ? Tokens.TextSecondary : null));
        string spoken;
        if (metric?.UsedPercent is { } used)
        {
            row.Children.Add(Bar(used, ProviderColor(s.ProviderId), stale ? 0.5 : 1).At(column: 1));
            spoken = $"{s.DisplayName}, {metric.Label}, {UsageFormat.Percent(used)} used, {state}";
        }
        else
        {
            var caption = metric is null ? s.Message ?? state : $"{metric.Label}, {(metric.Kind == MetricKind.Tokens ? "tokens" : metric.Kind == MetricKind.ApiCost ? "cost" : metric.Unit)}";
            row.Children.Add(Ui.Text(caption, Tokens.TextCaption, Tokens.TextTertiary).At(column: 1));
            spoken = $"{s.DisplayName}, {caption}, {(metric is null ? "" : UsageFormat.Value(metric))} {state}";
        }
        var value = Ui.Text(metric is null ? "–" : UsageFormat.Value(metric with { Unit = metric.Unit is "USD" or "tokens" ? metric.Unit : null }),
            color: metric?.UsedPercent >= 90 && !stale ? Tokens.Attention : stale || metric is null ? Tokens.TextSecondary : null, weight: Tokens.Semibold);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        row.Children.Add(value.At(column: 2));
        var button = RowButton(s.ProviderId, spoken, () => Navigate(s.ProviderId), row, RowHeight);
        ToolTipService.SetToolTip(button, metric is null ? state : $"{metric.Label} · {state}");
        return button;
    }

    private Button QuietRow(UsageSnapshot s)
    {
        var row = Columns(Star(), GridLength.Auto, GridLength.Auto);
        row.ColumnSpacing = Tokens.S2;
        var state = _control?.Keyed(s.ProviderId) is { HasKey: false } ? "Add key" : UsageFormat.State(s, DateTimeOffset.UtcNow);
        row.Children.Add(Ui.Text(s.DisplayName, color: Tokens.TextTertiary));
        row.Children.Add(Ui.Text(state, Tokens.TextCaption, Tokens.TextTertiary).At(column: 1));
        row.Children.Add(Ui.Icon(Chevron, 9, Tokens.TextTertiary).At(column: 2));
        return RowButton(s.ProviderId, $"{s.DisplayName}, {state}", () => Navigate(s.ProviderId), row, QuietRowHeight);
    }

    private void RenderDetails(Column content, UsageSnapshot s)
    {
        var now = DateTimeOffset.UtcNow;
        // A subscription allowance, a token count and money are different things, so they never share a section.
        foreach (var (kind, title) in (ReadOnlySpan<(MetricKind, string)>)
            [(MetricKind.SubscriptionWindow, "Subscription limits"), (MetricKind.Credits, "Credits"), (MetricKind.ApiCost, "Cost"), (MetricKind.Tokens, "Tokens")])
        {
            var metrics = s.Metrics.Where(m => m.Kind == kind).ToList();
            if (metrics.Count == 0) continue;
            var heading = Ui.Text(title, Tokens.TextCaption, Tokens.TextTertiary, Tokens.Semibold);
            heading.VerticalAlignment = VerticalAlignment.Bottom;
            heading.Margin = new Thickness(0, 0, 0, Tokens.S1);
            AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
            content.Add(heading, SectionHeight);
            foreach (var metric in metrics) content.Add(MetricRow(s, metric, now), metric.UsedPercent is null ? MetricHeight : MetricHeight + 8);
        }

        if (s.Message is { } message) AddParagraph(content, message);
        if (s.Status != ProviderStatus.Unsupported)
            AddParagraph(content, string.Join(" · ", new[] { UsageFormat.Updated(s, now), s.Source }.OfType<string>().Where(t => t.Length > 0)), Tokens.TextTertiary);
        if (_control?.Keyed(s.ProviderId) is { } keyed) RenderKey(content, keyed);
    }

    private Grid MetricRow(UsageSnapshot s, UsageMetric m, DateTimeOffset now)
    {
        var grid = Columns(Star(), GridLength.Auto);
        grid.ColumnSpacing = Tokens.S2;
        for (int i = 0; i < 3; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(Ui.Text(m.Label));
        grid.Children.Add(Ui.Text(UsageFormat.Value(m), weight: Tokens.Semibold, color: m.Confidence == MetricConfidence.Unavailable ? Tokens.TextTertiary : null).At(column: 1));
        if (m.UsedPercent is { } used)
        {
            var bar = Bar(used, ProviderColor(s.ProviderId));
            bar.Margin = new Thickness(0, Tokens.S1, 0, 2);
            grid.Children.Add(bar.At(row: 1, columnSpan: 2));
        }
        var facts = Ui.Text(string.Join(" · ", new[] { UsageFormat.Resets(m, now), m.Note }.OfType<string>()), Tokens.TextCaption, Tokens.TextSecondary);
        grid.Children.Add(facts.At(row: 2));
        grid.Children.Add(Ui.Text(UsageFormat.Confidence(m), Tokens.TextCaption, Tokens.TextTertiary).At(row: 2, column: 1));
        return grid;
    }

    private void RenderKey(Column content, IKeyedUsageProvider provider)
    {
        if (provider.HasKey && !_editingKey)
        {
            var buttons = Columns(Star(), Star());
            buttons.ColumnSpacing = Tokens.S2;
            buttons.Children.Add(Focusable(Ui.TextButton("Replace key", () => { _editingKey = true; Render(); }), "replace"));
            buttons.Children.Add(Focusable(Ui.TextButton("Remove key", () => SaveKey(provider, null), Tokens.Danger), "remove").At(column: 1));
            content.Add(buttons, Tokens.ControlHeight + Tokens.S2);
            return;
        }
        _editingKey = true;
        AddParagraph(content, $"Stored in Windows Credential Manager and sent only to {provider.DisplayName}.", Tokens.TextTertiary);
        var row = Columns(Star(), new GridLength(80));
        row.ColumnSpacing = Tokens.S2;
        var box = new PasswordBox { PlaceholderText = "Key", MaxLength = 512, FontFamily = Tokens.Font, FontSize = Tokens.TextBody, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, $"{provider.DisplayName} key");
        void Save() { if (box.Password.Length > 0) SaveKey(provider, box.Password); }
        box.KeyDown += (_, e) =>
        {
            if (e.Key != global::Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            Save();
        };
        row.Children.Add(box);
        row.Children.Add(Ui.TextButton("Save", Save).At(column: 1));
        content.Add(row, Tokens.ControlHeight + Tokens.S2);
    }

    // ---- Actions ----

    private void Navigate(string? providerId)
    {
        _focusTarget = providerId is null ? _selected : "back";
        (_selected, _editingKey) = (providerId, false);
        Render();
    }

    private async void RefreshNow()
    {
        try { await _services.Usage.RefreshAsync(); }
        catch (OperationCanceledException) { }
    }

    private async void SaveKey(IKeyedUsageProvider provider, string? key)
    {
        using var hold = _services.Shell.HoldOpen();
        try
        {
            await _control!.SetKeyAsync(provider.Id, key);
            _editingKey = false;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            // Messages from the store and the key check never contain the key.
            _services.Log.Error("usage", $"Saving a key for {provider.Id} failed: {ex.GetType().Name}");
            _services.Shell.Notify(ex is ArgumentException ? "Key not saved" : "Windows could not save the key", ex.Message);
        }
        if (_active && !_editingKey) Render();
    }

    // ---- Building blocks ----

    /// <summary>A vertical stack that knows its height, so the size of the panel needs no layout pass.</summary>
    private sealed class Column
    {
        public StackPanel Panel { get; } = new();
        public double Height { get; private set; }

        public void Add(FrameworkElement element, double height)
        {
            element.Height = height;
            Panel.Children.Add(element);
            Height += height;
        }
    }

    private static void AddParagraph(Column content, string text, Color? color = null)
    {
        const int charactersPerLine = 56; // on the low side for this size and width, so text is not cut off
        var block = Ui.Text(text, Tokens.TextCaption, color ?? Tokens.TextSecondary);
        block.TextWrapping = TextWrapping.WrapWholeWords;
        block.LineHeight = LineHeight;
        block.VerticalAlignment = VerticalAlignment.Top;
        content.Add(block, LineHeight * (1 + text.Length / charactersPerLine) + Tokens.S1);
    }

    private Button RowButton(string tag, string name, Action onClick, UIElement? content, double height)
    {
        var button = new Button
        {
            Content = content ?? Ui.Text(name, Tokens.TextCaption, Tokens.TextTertiary),
            Height = height,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = content is null ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(Tokens.S2),
        };
        Ui.Style(button, Color.FromArgb(0, 0, 0, 0));
        // The highlight reaches a little past the text, which stays aligned with the rest of the panel.
        button.Padding = new Thickness(Tokens.S2, 0, Tokens.S2, 0);
        button.Margin = new Thickness(-Tokens.S2, 0, -Tokens.S2, 0);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => onClick();
        return Focusable(button, tag);
    }

    private static Grid Bar(double percent, Color color, double opacity = 1)
    {
        double used = Math.Clamp(percent, 0, 100);
        var bar = Columns(new GridLength(used, GridUnitType.Star), new GridLength(100 - used, GridUnitType.Star));
        bar.Height = 6;
        bar.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(new Border { Background = Tokens.Brush(Tokens.Track), CornerRadius = new CornerRadius(3) }.At(columnSpan: 2));
        // At least a dot, so that a little usage is visible.
        if (used > 0) bar.Children.Add(new Border { Background = Tokens.Brush(color), CornerRadius = new CornerRadius(3), MinWidth = 6, Opacity = opacity });
        AutomationProperties.SetAccessibilityView(bar, AccessibilityView.Raw); // the number next to it says the same
        return bar;
    }

    private static Grid Columns(params GridLength[] widths)
    {
        var grid = new Grid();
        foreach (var width in widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }

    private static GridLength Star() => new(1, GridUnitType.Star);

    /// <summary>Muted colors that tell providers apart. They are not brand colors.</summary>
    private static Color ProviderColor(string id) => id switch
    {
        "claude-code" or "anthropic-api" => Color.FromArgb(255, 201, 126, 98),
        "codex" or "openai-api" => Color.FromArgb(255, 104, 162, 142),
        "gemini-cli" => Color.FromArgb(255, 112, 146, 201),
        "github-copilot" => Color.FromArgb(255, 146, 130, 190),
        "openrouter" => Color.FromArgb(255, 176, 160, 112),
        _ => Color.FromArgb(255, 142, 142, 147),
    };
}
