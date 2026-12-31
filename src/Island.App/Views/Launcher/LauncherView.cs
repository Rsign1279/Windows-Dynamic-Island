using Island.App.Controls;
using Island.App.Views.Shelf;
using Island.Core.Activities;
using Island.Core.Launcher;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;

namespace Island.App.Views.Launcher;

/// <summary>Pinned and recent apps, and a ranked search over everything installed.</summary>
public sealed partial class LauncherView : IslandView
{
    private const string Hint = "Enter opens  ·  Ctrl+P pins";
    private const int Columns = 4, ResultLimit = 12;
    private const double TileHeight = 80, IconSize = 36, FullHeight = 400, EmptyHeight = 152, Chrome = 100;
    private const int MinRows = 3;

    private readonly AppServices _services;
    private readonly SearchList<LaunchItem> _search;
    private readonly StackPanel _home = new() { Spacing = Tokens.S2 };
    private readonly ScrollViewer _homeScroll;
    private readonly TextBlock _empty = Ui.Text(null, Tokens.TextBody, Tokens.TextTertiary);
    private readonly Button _add;
    private readonly Footer _footer = new();
    private bool _active, _loading, _launching, _homeIsEmpty;
    private double? _searchHeight;

    public LauncherView(AppServices services)
    {
        _services = services;
        RequestedTheme = ElementTheme.Dark;
        Padding = new Thickness(PanelUi.Padding, PanelUi.Padding, PanelUi.Padding, Tokens.S2);
        RowSpacing = Tokens.S2;
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled; // arrow keys move between tiles and up to the search box

        _search = new("Search apps", "Search results", CreateRow, BindRow, i => i.Id)
        {
            ItemKey = (item, key) =>
            {
                if (key != VirtualKey.P) return false;
                TogglePin(item);
                return true;
            },
            Menu = ShowMenu,
            MoveDown = () => _homeScroll!.Visibility == Visibility.Visible && FocusFirstTile(),
        };
        _search.Invoked += Launch;
        _search.QueryChanged += () => ShowContent(resetHighlight: true);
        _homeScroll = new ScrollViewer { Content = _home, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _home.CharacterReceived += _search.OnCharacter;
        _add = Ui.TextButton("Add as shortcut", AddShortcut);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;

        Children.Add(_search.BoxHost);
        Children.Add(_homeScroll.At(1));
        Children.Add(_search.List.At(1));
        Children.Add(_empty.At(1));
        Children.Add(_add.At(2));
        Children.Add(_footer.At(3));
    }

    public override UIElement InitialFocus => _search.Box;

    public override Size PreferredSize(IslandSize size) => new(PanelUi.Width, _searchHeight ?? (_homeIsEmpty ? EmptyHeight : FullHeight));

    public override void ApplySize(IslandSize size) { } // only shown expanded

    public override async void Activate()
    {
        _active = true;
        _launching = false;
        _services.Launcher.Changed += OnChanged;
        _search.Box.Text = "";
        _footer.Show(Hint);
        var refresh = _services.Launcher.RefreshAsync();
        _loading = !refresh.IsCompleted;
        ShowContent(resetHighlight: true);
        if (!_loading) return; // read a moment ago
        try
        {
            await refresh;
        }
        catch (Exception ex)
        {
            _services.Log.Error("launcher", "Could not refresh the apps", ex);
        }
        _loading = false;
        if (_active) ShowContent(resetHighlight: false);
    }

    public override void Deactivate()
    {
        _active = false;
        _services.Launcher.Changed -= OnChanged;
    }

    private void OnChanged() => DispatcherQueue.TryEnqueue(() => { if (_active) ShowContent(resetHighlight: false); });

    private void ShowContent(bool resetHighlight)
    {
        var query = _search.Box.Text.Trim();
        var searching = query.Length > 0;
        IReadOnlyList<LaunchItem> results = searching ? _services.Launcher.Search(query, ResultLimit) : [];
        _search.Show(results, resetHighlight);
        _search.List.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        _homeScroll.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
        _add.Visibility = searching && ShortcutRules.Recognize(query) is not null ? Visibility.Visible : Visibility.Collapsed;
        if (!searching) ShowHome();

        _empty.Text = searching ? (_loading ? "Reading installed apps…" : _add.Visibility == Visibility.Visible ? "" : "No matches") : "Type to find an app, or paste a path or link to add it.";
        _empty.Visibility = (searching ? results.Count == 0 : _homeIsEmpty) ? Visibility.Visible : Visibility.Collapsed;
        _searchHeight = searching
            ? Math.Min(FullHeight, Chrome + Math.Max(MinRows, results.Count) * ItemRow.RowHeight + (_add.Visibility == Visibility.Visible ? _add.MinHeight + Tokens.S2 : 0))
            : null;
        InvalidatePreferredSize();
    }

    // Home

    private void ShowHome()
    {
        var pinned = _services.Launcher.Pinned;
        var recent = _services.Launcher.Recent;
        var focused = PanelUi.ContainsFocus(_home);
        _home.Children.Clear();
        AddSection("Pinned", pinned);
        AddSection("Recent", recent.Take(2 * Columns).ToArray());
        _homeIsEmpty = _home.Children.Count == 0;
        if (focused && !FocusFirstTile()) _search.Box.Focus(FocusState.Programmatic);
    }

    private void AddSection(string title, IReadOnlyList<LaunchItem> items)
    {
        if (items.Count == 0) return;
        var heading = Ui.Text(title, Tokens.TextCaption, Tokens.TextTertiary, Tokens.Semibold);
        AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        _home.Children.Add(heading);
        var grid = new Grid();
        for (var i = 0; i < Columns; i++) grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < items.Count; i++)
        {
            if (i % Columns == 0) grid.RowDefinitions.Add(new() { Height = new GridLength(TileHeight) });
            grid.Children.Add(CreateTile(items[i]).At(i / Columns, i % Columns));
        }
        _home.Children.Add(grid);
    }

    private Button CreateTile(LaunchItem item)
    {
        var glyph = Ui.Icon(Glyph(item), 24, Tokens.TextSecondary);
        var picture = new Image { Width = IconSize, Height = IconSize, Stretch = Stretch.Uniform };
        var icon = new Grid { Height = IconSize };
        icon.Children.Add(glyph);
        icon.Children.Add(picture);
        var name = Ui.Text(item.Name, Tokens.TextCaption);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        var content = new StackPanel { Spacing = Tokens.S1 };
        content.Children.Add(icon);
        content.Children.Add(name);

        var tile = new Button
        {
            Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(Tokens.InnerRadius),
        };
        Ui.Style(tile, global::Windows.UI.Color.FromArgb(0, 0, 0, 0));
        tile.Padding = new Thickness(Tokens.S1);
        AutomationProperties.SetName(tile, item.Name);
        ToolTipService.SetToolTip(tile, item.Name);
        tile.Click += (_, _) => Launch(item);
        tile.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            ShowMenu(item, tile, PanelUi.MenuPosition(e, tile));
        };
        tile.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.P || !PanelUi.IsControlDown()) return;
            e.Handled = true;
            TogglePin(item);
        };
        LoadIcon();
        return tile;

        async void LoadIcon()
        {
            try
            {
                if (await GetIconAsync(item, IconSize) is not { } png) return;
                picture.Source = await PanelUi.DecodeAsync(png, IconSize);
                glyph.Visibility = Visibility.Collapsed;
            }
            catch (Exception)
            {
                // An undecodable icon leaves the glyph in place.
            }
        }
    }

    private bool FocusFirstTile() =>
        _home.Children.OfType<Grid>().FirstOrDefault()?.Children.OfType<Button>().FirstOrDefault()?.Focus(FocusState.Keyboard) == true;

    // Results

    private ItemRow CreateRow()
    {
        var row = new ItemRow();
        row.AddAction("\uE718", "Pin", () => { if (row.Item is LaunchItem item) TogglePin(item); });
        return row;
    }

    private string BindRow(ItemRow row, LaunchItem item)
    {
        row.Title.Text = item.Name;
        row.Caption.Text = item.Kind switch
        {
            LaunchKind.Website => item.Target,
            LaunchKind.Folder => "Folder",
            LaunchKind.Executable => "Program",
            _ => "App",
        };
        row.Badge.Visibility = item.Pinned ? Visibility.Visible : Visibility.Collapsed;
        var pin = (Button)row.Actions.Children[0];
        ((FontIcon)pin.Content).Glyph = item.Pinned ? "\uE77A" : "\uE718";
        AutomationProperties.SetName(pin, item.Pinned ? "Unpin" : "Pin");
        ToolTipService.SetToolTip(pin, item.Pinned ? "Unpin" : "Pin");
        row.SetPicture(Glyph(item), item.Kind == LaunchKind.Website ? null : item.Id, () => GetIconAsync(item, 28));
        return $"{item.Name}, {row.Caption.Text}{(item.Pinned ? ", pinned" : "")}";
    }

    private Task<byte[]?> GetIconAsync(LaunchItem item, double size) =>
        _services.Launcher.GetIconAsync(item, (int)Math.Ceiling(size * (XamlRoot?.RasterizationScale ?? 1)));

    private static string Glyph(LaunchItem item) => item.Kind switch
    {
        LaunchKind.Website => "\uE774",
        LaunchKind.Folder => "\uE8B7",
        _ => "\uE71D",
    };

    // Actions

    private async void Launch(LaunchItem item)
    {
        if (_launching) return;
        _launching = true;
        _footer.Show($"Opening {item.Name}…", announce: true);
        var problem = await _services.Launcher.LaunchAsync(item);
        _launching = false;
        if (problem is null)
        {
            if (_active) _services.Shell.Close();
            return;
        }
        _footer.Show(Hint);
        _services.Shell.Notify($"Could not open {item.Name}", problem);
    }

    private void TogglePin(LaunchItem item) => _services.Launcher.SetPinned(item, !item.Pinned);

    private void ShowMenu(LaunchItem item, FrameworkElement target, Point? at)
    {
        (string, string, Action) open = ("\uE8A7", "Open", () => Launch(item)),
            pin = (item.Pinned ? "\uE77A" : "\uE718", item.Pinned ? "Unpin" : "Pin", () => TogglePin(item));
        if (item.Kind is LaunchKind.Win32App or LaunchKind.PackagedApp) PanelUi.ShowMenu(target, at, _services.Shell, open, pin);
        else PanelUi.ShowMenu(target, at, _services.Shell, open, pin, ("\uE74D", "Remove shortcut", () => _services.Launcher.RemoveCustom(item.Id)));
    }

    private void AddShortcut()
    {
        var target = _search.Box.Text.Trim();
        if (ShortcutRules.Recognize(target) is not { } kind) return;
        var problem = _services.Launcher.AddCustom("", kind, target);
        _footer.Show(problem ?? "Shortcut added", announce: true);
        if (problem is not null) return;
        // Show the new shortcut, which can now be opened or pinned like any other result.
        _search.Box.Text = ShortcutRules.Validate(kind, target, out var valid) is null ? ShortcutRules.Name("", kind, valid) : "";
        _search.Box.Focus(FocusState.Programmatic);
    }
}
