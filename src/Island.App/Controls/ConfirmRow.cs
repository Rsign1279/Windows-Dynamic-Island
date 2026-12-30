using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Island.App.Controls;

/// <summary>A setting row whose button deletes something: the first click asks, the second does it.</summary>
public sealed partial class ConfirmRow : StackPanel
{
    private readonly Button _ask;
    private readonly Grid _confirm = new() { ColumnSpacing = Tokens.S2, Visibility = Visibility.Collapsed };
    private readonly Button _cancel;

    /// <param name="confirm">Label of the second button. Says what happens, e.g. "Delete everything".</param>
    public ConfirmRow(string title, string description, string label, string confirm, Action confirmed)
    {
        Spacing = Tokens.S1;
        _ask = Ui.SmallButton(label, () => Show(true), Tokens.Danger);
        _cancel = Ui.TextButton("Cancel", () => Show(false));
        _confirm.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _confirm.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _confirm.Children.Add(_cancel);
        _confirm.Children.Add(Ui.TextButton(confirm, () => { Show(false); confirmed(); }, Tokens.Danger).At(column: 1));
        Children.Add(new SettingRow(title, description, _ask));
        Children.Add(_confirm);
    }

    private void Show(bool asking)
    {
        _confirm.Visibility = asking ? Visibility.Visible : Visibility.Collapsed;
        _ask.Visibility = asking ? Visibility.Collapsed : Visibility.Visible;
        // Focus starts on the harmless choice.
        DispatcherQueue.TryEnqueue(() => (asking ? _cancel : _ask).Focus(FocusState.Programmatic));
    }
}
