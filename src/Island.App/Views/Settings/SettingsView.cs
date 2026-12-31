using Island.App.Controls;
using Island.Core.Activities;
using Island.Core.Settings;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using VirtualKey = Windows.System.VirtualKey;

namespace Island.App.Views.Settings;

/// <summary>
/// A list of sections, each opening a page. Changes apply as soon as they are made. The pages are in the other parts of
/// this class; each one returns its rows from top to bottom.
/// </summary>
public sealed partial class SettingsView : IslandView
{
    private const double Edge = 12, HeaderHeight = 52, BottomMargin = 16, MinHeightOpen = 180;

    private sealed record Section(string Title, string Glyph, Func<IEnumerable<UIElement>> Build);

    private readonly AppServices _services;
    private readonly SettingsHost _host;
    private readonly Section[] _sections;
    private readonly Button _back;
    private readonly TextBlock _title = Ui.Text(null, Tokens.TextTitle, weight: Tokens.Semibold);
    private readonly StackPanel _content = new() { VerticalAlignment = VerticalAlignment.Top }; // or it is never lower than the panel, which then never shrinks
    private readonly ScrollViewer _scroll;
    private Section? _open;
    private IslandSettings _shown;
    private double _height = Tokens.ExpandedMaxHeight;
    private CancellationTokenSource _pageLifetime = new();

    public SettingsView(AppServices services, SettingsHost host)
    {
        (_services, _host) = (services, host);
        _shown = services.Settings.Current;
        RequestedTheme = ElementTheme.Dark;
        _sections =
        [
            new("General", Icons.Settings, GeneralPage),
            new("Display and position", Icons.Display, DisplayPage),
            new("Motion", Icons.Motion, MotionPage),
            new("Notifications", Icons.Bell, NotificationsPage),
            new("Shortcuts", Icons.Keyboard, ShortcutsPage),
            new("Music", Icons.Music, MusicPage),
            new("Coding agents", Icons.Agents, AgentsPage),
            new("AI usage", Icons.Usage, UsagePage),
            new("Clipboard", Icons.Clipboard, ClipboardPage),
            new("Files", Icons.Files, FilesPage),
            new("Apps", Icons.Apps, AppsPage),
            new("Privacy and data", Icons.Lock, PrivacyPage),
        ];

        RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderHeight) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var header = new Grid { Padding = new Thickness(Edge, Edge, Edge, Tokens.S2), ColumnSpacing = Tokens.S1 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _back = Ui.IconButton(Icons.Back, "Back to all settings", () => Show(null), 14, Tokens.ControlHeight);
        AutomationProperties.SetHeadingLevel(_title, AutomationHeadingLevel.Level1);
        header.Children.Add(_back);
        header.Children.Add(_title.At(column: 1));
        header.Children.Add(Ui.IconButton(Icons.Close, "Close settings", services.Shell.Close, 12, Tokens.ControlHeight).At(column: 2));
        Children.Add(header);

        _scroll = Ui.Scroll(_content);
        // Keeps the scroll bar out of the rounded corner; the content adds 12 on its right so the bar never covers it.
        _scroll.Margin = new Thickness(0, 0, Tokens.S2, BottomMargin);
        Children.Add(_scroll.At(row: 1));
        _content.SizeChanged += (_, e) => Fit(e.NewSize.Height);
        KeyDown += OnKeyDown;
    }

    public override UIElement? InitialFocus => _open is null ? _content.Children.FirstOrDefault() : _back;

    public override Size PreferredSize(IslandSize size) => new(Tokens.ExpandedWidth, _height);

    public override void ApplySize(IslandSize size) { } // settings are only shown expanded

    public override void Activate()
    {
        _services.Settings.Changed += OnSettingsChanged;
        _services.Usage.Changed += OnUsageChanged;
        // Monitors, integrations and settings may have changed while this was off screen.
        Build();
    }

    public override void Deactivate()
    {
        _services.Settings.Changed -= OnSettingsChanged;
        _services.Usage.Changed -= OnUsageChanged;
        _pageLifetime.Cancel();
        _open = null;
    }

    /// <summary>The panel is as tall as the page needs, up to the limit; beyond that it scrolls.</summary>
    private void Fit(double contentHeight)
    {
        var height = Math.Clamp(Math.Ceiling(HeaderHeight + contentHeight + BottomMargin), MinHeightOpen, Tokens.ExpandedMaxHeight);
        if (height == _height) return;
        _height = height;
        InvalidatePreferredSize();
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape || _open is null) return; // on the section list, Escape closes the panel
        e.Handled = true;
        Show(null);
    }

    private void Show(Section? section)
    {
        var from = _open;
        _open = section;
        Build();
        _scroll.ChangeView(null, 0, null, true);
        var target = section is null ? _content.Children[Math.Max(0, Array.IndexOf(_sections, from))] as Control : _back;
        FocusLater(target);
    }

    private void FocusLater(Control? target) =>
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => target?.Focus(FocusState.Programmatic));

    private void Build()
    {
        _pageLifetime.Cancel();
        _pageLifetime = new CancellationTokenSource();
        _shown = _services.Settings.Current;
        _refreshUsage = null;
        _back.Visibility = _open is null ? Visibility.Collapsed : Visibility.Visible;
        _title.Text = _open?.Title ?? "Settings";
        _title.Margin = new Thickness(_open is null ? Tokens.S2 : 0, 0, 0, 0);
        _content.Children.Clear();
        _content.Spacing = _open is null ? 0 : Tokens.S3;
        _content.Padding = _open is null ? new Thickness(Edge, 0, Tokens.S1, 0) : new Thickness(Tokens.ExpandedInset, Tokens.S1, Edge, Tokens.S1);
        if (_open is null)
            foreach (var section in _sections) _content.Children.Add(SectionButton(section));
        else
            foreach (var row in _open.Build()) _content.Children.Add(row);
    }

    /// <summary>Rebuilds the page after a list on it changed. The scroll position stays.</summary>
    private void Reload()
    {
        Build();
        FocusLater(_back);
    }

    private Button SectionButton(Section section)
    {
        var row = new Grid { ColumnSpacing = Tokens.S3 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(Ui.Icon(section.Glyph, 16));
        row.Children.Add(Ui.Text(section.Title).At(column: 1));
        row.Children.Add(Ui.Icon(Icons.ChevronRight, 10, Tokens.TextTertiary).At(column: 2));
        var button = new Button
        {
            Content = row, MinHeight = 40, CornerRadius = new CornerRadius(Tokens.InnerRadius),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        Ui.Style(button, Tokens.Surface);
        button.BorderThickness = new Thickness(0);
        button.Padding = new Thickness(Tokens.S2, 0, Tokens.S3, 0);
        AutomationProperties.SetName(button, section.Title);
        button.Click += (_, _) => Show(section);
        return button;
    }

    // Changes ------------------------------------------------------------------------------------------------------

    private void Set(Func<IslandSettings, IslandSettings> change)
    {
        _services.Settings.Update(change);
        _shown = _services.Settings.Current;
    }

    // Another panel or a hotkey may change settings while this page is open. Its own changes are already on screen.
    private void OnSettingsChanged(IslandSettings before, IslandSettings after) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_open is not null && !ReferenceEquals(_shown, _services.Settings.Current)) Reload();
    });

    private SettingRow Switch(string title, string? description, bool isOn, Func<IslandSettings, bool, IslandSettings> set) =>
        new(title, description, (Environment.GetEnvironmentVariable("ISLAND_PROBE") == "stock" ? StockToggle.Create : (Func<string, bool, Action<bool>, Microsoft.UI.Xaml.Controls.ToggleSwitch>)Toggle.Create)(title, isOn, on => Set(s => set(s, on))));

    /// <summary>A labelled choice across the full width, for up to four short options.</summary>
    private static StackPanel Choice(string title, string? description, IReadOnlyList<string> options, int selected, Action<int> changed, bool vertical = false)
    {
        var panel = new StackPanel { Spacing = 6 };
        var label = Ui.Text(title);
        AutomationProperties.SetAccessibilityView(label, AccessibilityView.Raw); // the picker has the same name
        panel.Children.Add(label);
        if (description is not null) panel.Children.Add(Ui.Paragraph(description));
        panel.Children.Add(new SegmentedPicker(title, options, selected, changed, vertical));
        return panel;
    }

    /// <summary>A choice stored as an enum, with one label per member in order.</summary>
    private StackPanel Choice<T>(string title, string? description, IReadOnlyList<string> labels, T value, Func<IslandSettings, T, IslandSettings> set) where T : struct, Enum
    {
        var values = Enum.GetValues<T>();
        return Choice(title, description, labels, Array.IndexOf(values, value), i => Set(s => set(s, values[i])));
    }

    /// <summary>One entry of an editable list.</summary>
    private static SettingRow Entry(string title, string? description, string removeLabel, Action remove) =>
        new(title, description, Ui.IconButton(Icons.Close, removeLabel, remove, 10, Tokens.ControlHeight));

    /// <summary>Text for the outcome of an action. Empty and hidden until there is one.</summary>
    private static TextBlock Outcome()
    {
        var text = Ui.Paragraph(null);
        text.Visibility = Visibility.Collapsed;
        return text;
    }

    private static void Report(TextBlock outcome, string? message, bool isError)
    {
        outcome.Text = message ?? "";
        outcome.Foreground = Tokens.Brush(isError ? Tokens.Danger : Tokens.TextSecondary);
        outcome.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        if (!string.IsNullOrEmpty(message)) Ui.Announce(outcome);
    }

    /// <summary>Runs an action from a click, with the button disabled meanwhile, and shows a failure instead of losing it.</summary>
    private async void Run(Button? button, TextBlock outcome, string failure, Func<CancellationToken, Task> action)
    {
        var page = _pageLifetime.Token;
        if (button is not null) button.IsEnabled = false;
        try
        {
            await action(page);
        }
        catch (OperationCanceledException) when (page.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _services.Log.Error("settings", failure, ex);
            if (!page.IsCancellationRequested) Report(outcome, failure, true);
        }
        finally
        {
            if (button is not null) button.IsEnabled = true;
        }
    }
}
