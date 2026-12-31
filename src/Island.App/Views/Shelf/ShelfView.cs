using Island.App.Controls;
using Island.Core.Activities;
using Island.Core.Shelf;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;
using Windows.System;

namespace Island.App.Views.Shelf;

/// <summary>
/// Files parked for later. The shelf only holds references: dragging out copies or links, and removing an item never
/// touches the file.
/// </summary>
public sealed partial class ShelfView : IslandView, IDropTarget
{
    private const string Hint = "Files stay where they are";
    private const double TileWidth = 114, TileHeight = 84, HeaderHeight = 28, RingRoom = 4;
    private const int Columns = 3, MaxRows = 3;

    private readonly AppServices _services;
    private readonly Grid _expanded = new() { RowSpacing = Tokens.S2 }, _summary = new() { ColumnSpacing = Tokens.S3 };
    // The padding leaves room for the focus ring, which is drawn around a tile and would be cut off at the edge of the list.
    private readonly GridView _tiles = new() { Padding = new Thickness(RingRoom, RingRoom, 0, RingRoom), Margin = new Thickness(-RingRoom, -RingRoom, -Tokens.S2, -RingRoom) };
    private readonly TextBlock _count = Ui.Text(null, Tokens.TextBody, Tokens.TextSecondary);
    private readonly TextBlock _empty = Ui.Text("Drop files on the island to keep them here.", Tokens.TextBody, Tokens.TextTertiary);
    private readonly TextBlock _summaryTitle = Ui.Text(null, weight: Tokens.Semibold), _summaryDetail = Ui.Text(null, Tokens.TextCaption, Tokens.TextSecondary);
    private readonly Button _clear;
    private readonly Footer _footer = new();
    private IDisposable? _dragHold;
    private IslandSize _size = IslandSize.Expanded;
    private bool _active, _dragging;
    private int _dragCount;

    public ShelfView(AppServices services)
    {
        _services = services;
        RequestedTheme = ElementTheme.Dark;

        _clear = Ui.IconButton("\uE74D", "Remove all from shelf", services.Shelf.Clear, 14, HeaderHeight);
        var header = new Grid { ColumnSpacing = Tokens.S2 };
        header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.Children.Add(Ui.Text("File Shelf", Tokens.TextTitle, weight: Tokens.Semibold));
        header.Children.Add(_count.At(column: 1));
        header.Children.Add(_clear.At(column: 2));

        PanelUi.StyleList(_tiles, "GridViewItem", Tokens.Track);
        _tiles.SelectionMode = ListViewSelectionMode.None;
        AutomationProperties.SetName(_tiles, "Files on the shelf");
        _tiles.ContainerContentChanging += OnContainerContentChanging;
        _tiles.ItemClick += (_, e) => { if (e.ClickedItem is ShelfItem item) Open(item); };
        _tiles.ContextRequested += OnContextRequested;
        _tiles.KeyDown += OnKeyDown;
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _footer.Dismissed += () =>
        {
            ShowHint();
            _tiles.Focus(FocusState.Programmatic);
        };

        _expanded.Padding = new Thickness(PanelUi.Padding, Tokens.S4, PanelUi.Padding, Tokens.S2);
        _expanded.RowDefinitions.Add(new() { Height = new GridLength(HeaderHeight) });
        _expanded.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        _expanded.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _expanded.Children.Add(header);
        _expanded.Children.Add(_tiles.At(1));
        _expanded.Children.Add(_empty.At(1));
        _expanded.Children.Add(_footer.At(2));

        _summary.Padding = new Thickness(Tokens.S4, 0, Tokens.S4, 0);
        _summary.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _summary.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_summaryTitle);
        text.Children.Add(_summaryDetail);
        _summary.Children.Add(Ui.Icon("\uE8B7", 18));
        _summary.Children.Add(text.At(column: 1));

        Children.Add(_expanded);
        Children.Add(_summary);
        ApplySize(IslandSize.Expanded);
    }

    public override UIElement? InitialFocus => _services.Shelf.Items.Count > 0 ? _tiles : null;

    public override Size PreferredSize(IslandSize size)
    {
        if (size == IslandSize.Peek) return new(280, 64);
        if (size != IslandSize.Expanded) return new(Tokens.CompactMinWidth, Tokens.CompactHeight);
        var rows = Math.Clamp((_services.Shelf.Items.Count + Columns - 1) / Columns, 1, MaxRows);
        return new(PanelUi.Width, Tokens.S4 + HeaderHeight + rows * (TileHeight + Tokens.S2) + Tokens.S2 + PanelUi.FooterHeight + Tokens.S2);
    }

    public override void ApplySize(IslandSize size)
    {
        _size = size;
        _expanded.Visibility = size == IslandSize.Expanded ? Visibility.Visible : Visibility.Collapsed;
        _summary.Visibility = size == IslandSize.Expanded ? Visibility.Collapsed : Visibility.Visible;
        ShowSummary();
    }

    /// <summary>Files are being dragged over the island.</summary>
    /// <param name="count">How many files are being dragged, or 0 when unknown.</param>
    public void SetDropState(bool dragging, int count)
    {
        (_dragging, _dragCount) = (dragging, count);
        ShowSummary();
        ShowHint();
    }

    public override void Activate()
    {
        _active = true;
        _services.Shelf.Changed += OnChanged;
        ShowHint();
        ShowItems();
        _ = RefreshStatusAsync();
    }

    public override void Deactivate()
    {
        _active = false;
        _services.Shelf.Changed -= OnChanged;
        _footer.Cancel();
    }

    private async Task RefreshStatusAsync()
    {
        try { await _services.Shelf.RefreshStatusAsync(); }
        catch (Exception ex) { _services.Log.Error("shelf", "Could not check the files", ex); }
    }

    private void OnChanged() => DispatcherQueue.TryEnqueue(() => { if (_active) ShowItems(); });

    private void ShowItems()
    {
        var items = _services.Shelf.Items;
        var focused = PanelUi.ContainsFocus(_tiles);
        _tiles.ItemsSource = items.ToList();
        _count.Text = Count(items.Count);
        _empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _clear.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (focused && items.Count > 0) _tiles.Focus(FocusState.Programmatic);
        ShowSummary();
        InvalidatePreferredSize();
    }

    private void ShowSummary()
    {
        _summaryTitle.Text = _dragging ? "Drop to keep here" : _size == IslandSize.Compact ? Count(_services.Shelf.Items.Count) : "File Shelf";
        _summaryDetail.Text = !_dragging ? Count(_services.Shelf.Items.Count) : _dragCount > 0 ? $"{Count(_dragCount)}  ·  {Hint}" : Hint;
        _summaryDetail.Visibility = _size == IslandSize.Peek ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowHint() => _footer.Show(_dragging ? "Drop to keep here" : Hint);

    private static string Count(int count) => count == 1 ? "1 item" : $"{count} items";

    // Tiles

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (e.ItemContainer.ContentTemplateRoot is not Grid root) return;
        if (root.Children.FirstOrDefault() is not Tile tile)
        {
            if (_tiles.ItemsPanelRoot is ItemsWrapGrid panel)
                (panel.ItemWidth, panel.ItemHeight, panel.MaximumRowsOrColumns) = (TileWidth + Tokens.S2, TileHeight + Tokens.S2, Columns);
            tile = new Tile();
            tile.DragStarting += OnDragStarting;
            tile.DropCompleted += (_, _) => EndDrag();
            root.Children.Add(tile);
            e.ItemContainer.Padding = new Thickness(0);
            e.ItemContainer.Margin = new Thickness(0, 0, Tokens.S2, Tokens.S2);
            (e.ItemContainer.Width, e.ItemContainer.Height, e.ItemContainer.MinHeight) = (TileWidth, TileHeight, 0);
            (e.ItemContainer.HorizontalAlignment, e.ItemContainer.VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
            (e.ItemContainer.HorizontalContentAlignment, e.ItemContainer.VerticalContentAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
        }
        e.Handled = true;
        if (e.InRecycleQueue || e.Item is not ShelfItem item)
        {
            tile.Item = null;
            return;
        }
        AutomationProperties.SetName(e.ItemContainer, tile.Bind(item, _services.Shelf, XamlRoot?.RasterizationScale ?? 1));
        ToolTipService.SetToolTip(e.ItemContainer, item.Path);
    }

    private sealed partial class Tile : Grid
    {
        private const double PictureSize = 36;
        private readonly FontIcon _glyph = Ui.Icon("", 24), _warning = Ui.Icon("\uE7BA", 12, Tokens.Attention);
        private readonly Image _picture = new() { Width = PictureSize, Height = PictureSize, Stretch = Stretch.Uniform };
        private readonly TextBlock _name = Ui.Text(null, Tokens.TextCaption), _status = Ui.Text(null, Tokens.TextCaption, Tokens.Attention);
        private string? _loaded;

        public ShelfItem? Item { get; set; }

        public Tile()
        {
            (Width, Height, CanDrag) = (TileWidth, TileHeight, true);
            Background = Tokens.Brush(Tokens.Fill);
            CornerRadius = new CornerRadius(Tokens.InnerRadius);
            Padding = new Thickness(Tokens.S2);
            RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new() { Height = GridLength.Auto });
            RowDefinitions.Add(new() { Height = GridLength.Auto });
            _name.HorizontalAlignment = _status.HorizontalAlignment = HorizontalAlignment.Center;
            (_warning.HorizontalAlignment, _warning.VerticalAlignment) = (HorizontalAlignment.Right, VerticalAlignment.Top);
            Children.Add(_glyph);
            Children.Add(_picture);
            Children.Add(_warning);
            Children.Add(_name.At(1));
            Children.Add(_status.At(2));
            PointerEntered += (_, _) => Background = Tokens.Brush(Tokens.FillHover);
            PointerExited += (_, _) => Background = Tokens.Brush(Tokens.Fill);
        }

        /// <summary>Returns the accessible name.</summary>
        public string Bind(ShelfItem item, IShelfService shelf, double scale)
        {
            Item = item;
            var problem = item.Status switch { ShelfItemStatus.Missing => "Missing", ShelfItemStatus.Inaccessible => "Unavailable", _ => null };
            _name.Text = item.Name;
            _status.Text = problem ?? "";
            _status.Visibility = _warning.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
            _glyph.Opacity = _picture.Opacity = _name.Opacity = problem is null ? 1 : 0.5;
            _glyph.Glyph = item.IsFolder ? "\uE8B7" : "\uE8A5";
            if (_loaded != item.Path)
            {
                _loaded = null;
                _picture.Source = null;
                _glyph.Visibility = Visibility.Visible;
                if (item.Status == ShelfItemStatus.Available) Load(item, shelf, (int)Math.Ceiling(PictureSize * scale));
            }
            return $"{item.Name}, {(item.IsFolder ? "folder" : "file")}{(problem is null ? "" : ", " + problem.ToLowerInvariant())}";
        }

        private async void Load(ShelfItem item, IShelfService shelf, int pixels)
        {
            try
            {
                if (await shelf.GetImageAsync(item, pixels) is not { } png) return;
                var source = await PanelUi.DecodeAsync(png, PictureSize);
                if (Item?.Path != item.Path) return; // the tile was reused meanwhile
                _picture.Source = source;
                _glyph.Visibility = Visibility.Collapsed;
                _loaded = item.Path;
            }
            catch (Exception)
            {
                // An undecodable picture leaves the glyph in place.
            }
        }
    }

    // Actions

    private void Open(ShelfItem item)
    {
        if (_services.Shelf.CanRunCode(item))
            _footer.Ask($"This {WindowsPath.Extension(item.Path)} file can run code. Open it?".Replace("  ", " "), "Open", () => Run(item, _services.Shelf.OpenAsync));
        else Run(item, _services.Shelf.OpenAsync);
    }

    private async void Run(ShelfItem item, Func<ShelfItem, Task<string?>> action)
    {
        if (await action(item) is { } problem) _services.Shell.Notify(item.Name, problem);
    }

    private void CopyPath(ShelfItem item)
    {
        var data = new DataPackage();
        data.SetText(item.Path);
        try
        {
            global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
            _footer.Show("Path copied", announce: true);
        }
        catch (Exception ex)
        {
            // The clipboard can be locked by another program.
            _services.Log.Error("shelf", "Could not copy a path", ex);
            _footer.Show("Another program is using the clipboard. Try again.", announce: true);
        }
    }

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        while (source is not null and not GridViewItem && source != _tiles) source = VisualTreeHelper.GetParent(source);
        if (source is not GridViewItem container || _tiles.ItemFromContainer(container) is not ShelfItem item) return;
        e.Handled = true;
        PanelUi.ShowMenu(container, PanelUi.MenuPosition(e, container), _services.Shell,
            ("\uE8E5", "Open", () => Open(item)),
            ("\uE838", "Show in File Explorer", () => Run(item, _services.Shelf.RevealAsync)),
            ("\uE8C8", "Copy path", () => CopyPath(item)),
            ("\uE711", "Remove from shelf", () => _services.Shelf.Remove(item.Id)));
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Delete || e.OriginalSource is not GridViewItem container || _tiles.ItemFromContainer(container) is not ShelfItem item) return;
        e.Handled = true;
        _services.Shelf.Remove(item.Id);
    }

    private async void OnDragStarting(UIElement sender, DragStartingEventArgs e)
    {
        if (sender is not Tile { Item: { Status: ShelfItemStatus.Available } item })
        {
            e.Cancel = true;
            return;
        }
        // Never Move: the shelf promises that originals stay put.
        e.AllowedOperations = DataPackageOperation.Copy | DataPackageOperation.Link;
        e.Data.RequestedOperation = DataPackageOperation.Copy;
        var deferral = e.GetDeferral();
        EndDrag();
        _dragHold = _services.Shell.HoldOpen();
        try
        {
            var timeout = TimeSpan.FromSeconds(3);
            IStorageItem original = item.IsFolder
                ? await StorageFolder.GetFolderFromPathAsync(item.Path).AsTask().WaitAsync(timeout)
                : await StorageFile.GetFileFromPathAsync(item.Path).AsTask().WaitAsync(timeout);
            e.Data.SetStorageItems([original]);
        }
        catch (Exception ex)
        {
            _services.Log.Error("shelf", "Could not start a drag", ex);
            e.Cancel = true;
            EndDrag();
            _footer.Show("This item cannot be dragged right now.", announce: true);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void EndDrag()
    {
        _dragHold?.Dispose();
        _dragHold = null;
    }
}
