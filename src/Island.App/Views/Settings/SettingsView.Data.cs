using Island.App.Controls;
using Island.Core.Agents;
using Island.Core.Platform;
using Island.Core.Usage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using VirtualKey = Windows.System.VirtualKey;

namespace Island.App.Views.Settings;

/// <summary>Pages that depend on what is found on this PC.</summary>
public sealed partial class SettingsView
{
    private Action? _refreshUsage;

    // Coding agents --------------------------------------------------------------------------------------------------

    private IEnumerable<UIElement> AgentsPage()
    {
        yield return Switch("Decide on approvals in Island", "Shows Allow and Deny for agents that support it. When off, or when you do not answer in time, the agent asks in its own window.",
            _shown.AgentApprovalsEnabled, (s, on) => s with { AgentApprovalsEnabled = on });

        yield return Ui.SectionHeader("Integrations");
        yield return Ui.Paragraph("Connecting an agent adds Island's hooks to that agent's own configuration file. Removing takes out only what Island added.");
        var outcome = Outcome();
        yield return outcome;
        var list = new StackPanel { Spacing = Tokens.S4 };
        yield return list;
        Button? check = null;
        check = Ui.SmallButton("Check again", () => Run(check!, outcome, "The integrations could not be read.", ct => ListIntegrations(list, outcome, ct)));
        yield return check;
        Run(check, outcome, "The integrations could not be read.", ct => ListIntegrations(list, outcome, ct));
    }

    private async Task ListIntegrations(StackPanel list, TextBlock outcome, CancellationToken ct)
    {
        if (list.Children.Count == 0) list.Children.Add(Ui.Paragraph("Looking for agents"));
        var integrations = await _host.Integrations.ListAsync(ct);
        ct.ThrowIfCancellationRequested();
        list.Children.Clear();
        foreach (var integration in integrations) list.Children.Add(IntegrationRow(integration, list, outcome));
    }

    private StackPanel IntegrationRow(AgentIntegration item, StackPanel list, TextBlock outcome)
    {
        Button? button = null;
        void Change(string failure, Func<CancellationToken, Task<IntegrationResult>> change) => Run(button!, outcome, failure, async ct =>
        {
            // Not cancelled when the page closes: a half-made change to another tool's file is worse than a late one.
            var result = await change(CancellationToken.None);
            ct.ThrowIfCancellationRequested();
            Report(outcome, result.BackupPath is { } backup ? $"{result.Message} Backup: {backup}" : result.Message, !result.Success);
            await ListIntegrations(list, outcome, ct);
        });
        void Install() => Change($"{item.Name} could not be connected.", ct => _host.Integrations.InstallAsync(item.Id, ct));
        void Uninstall() => Change($"{item.Name} could not be disconnected.", ct => _host.Integrations.UninstallAsync(item.Id, ct));

        (string status, string? label) = item.Status switch
        {
            IntegrationStatus.Installed => ("Connected", "Remove"),
            IntegrationStatus.NotInstalled => ("Not connected", "Connect"),
            IntegrationStatus.Outdated => ("Connected by another copy of Island", "Repair"),
            IntegrationStatus.ToolNotFound => ("Not found on this PC", null),
            _ => (item.Problem ?? "Its configuration could not be read, so Island leaves it alone.", null),
        };
        if (label is not null)
        {
            button = Ui.SmallButton(label, item.Status == IntegrationStatus.Installed ? Uninstall : Install);
            AutomationProperties.SetName(button, $"{label} {item.Name}");
        }
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(new SettingRow(item.Name, status, button));
        panel.Children.Add(Ui.Paragraph(item.Description));
        if (item.Status != IntegrationStatus.ToolNotFound) panel.Children.Add(FilePath("File: ", item.ConfigPath));
        return panel;
    }

    private static TextBlock FilePath(string label, string path)
    {
        var text = Ui.Paragraph(label + path, Tokens.TextTertiary);
        text.IsTextSelectionEnabled = true;
        return text;
    }

    // AI usage -------------------------------------------------------------------------------------------------------

    private IEnumerable<UIElement> UsagePage()
    {
        yield return new SliderRow("Refresh every", 1, 60, 1, _shown.UsageRefreshMinutes, v => Plural(v, "minute"), v => Set(s => s with { UsageRefreshMinutes = (int)v }));

        yield return Ui.SectionHeader("Warn when a limit reaches");
        foreach (var level in new[] { 50, 75, 90, 95 }.Union(_shown.UsageThresholds).Order())
        {
            var title = Percent(level / 100.0);
            yield return new SettingRow(title, null, Toggle.Create(title, _shown.UsageThresholds.Contains(level), on =>
            {
                Set(s => s with { UsageThresholds = [.. s.UsageThresholds.Where(t => t != level).Concat(on ? [level] : []).Order()] });
                if (_shown.UsageThresholds.Contains(level) != on) Reload(); // the store keeps five at most
            }));
        }

        yield return Ui.SectionHeader("Services");
        var refresh = new List<Action>();
        foreach (var provider in _host.UsageProviders)
        {
            var (panel, update) = UsageProviderRow(provider);
            refresh.Add(update);
            yield return panel;
        }
        _refreshUsage = () => refresh.ForEach(update => update());
    }

    private void OnUsageChanged() => DispatcherQueue.TryEnqueue(() => _refreshUsage?.Invoke());

    private (UIElement Panel, Action Update) UsageProviderRow(IUsageProvider provider)
    {
        var id = provider.Id;
        var keyed = _host.Usage.Keyed(id);
        var keyArea = new StackPanel { Spacing = Tokens.S2 };
        SettingRow? row = null;
        void Update()
        {
            var enabled = !_shown.DisabledUsageProviders.Contains(id);
            var snapshot = _services.Usage.Snapshots.FirstOrDefault(s => s.ProviderId == id);
            row!.Description = !enabled ? "Off. Nothing is read." : snapshot is null ? "Not read yet" : snapshot.Message ?? snapshot.Source;
            keyArea.Visibility = enabled && keyed is not null ? Visibility.Visible : Visibility.Collapsed;
        }
        row = new SettingRow(provider.DisplayName, null, Toggle.Create(provider.DisplayName, !_shown.DisabledUsageProviders.Contains(id), on =>
        {
            Set(s => s with { DisabledUsageProviders = [.. s.DisabledUsageProviders.Where(p => p != id).Concat(on ? [] : [id])] });
            Update();
        }));
        if (keyed is not null) BuildKeyArea(keyArea, keyed);
        Update();
        var panel = new StackPanel { Spacing = Tokens.S1 };
        panel.Children.Add(row);
        panel.Children.Add(keyArea);
        return (panel, Update);
    }

    private void BuildKeyArea(StackPanel area, IKeyedUsageProvider provider)
    {
        area.Children.Clear();
        var outcome = Outcome();
        Button? button = null;
        void Store(string? key) => Run(button!, outcome, "Windows could not store the key.", async ct =>
        {
            try
            {
                await _host.Usage.SetKeyAsync(provider.Id, key);
            }
            catch (ArgumentException ex) // the text cannot be a key; the message is written for the user
            {
                if (!ct.IsCancellationRequested) Report(outcome, ex.Message, true);
                return;
            }
            if (!ct.IsCancellationRequested) BuildKeyArea(area, provider);
        });

        if (provider.HasKey)
        {
            button = Ui.SmallButton("Remove key", () => Store(null));
            area.Children.Add(new SettingRow("Key saved", "Kept in Windows Credential Manager.", button));
        }
        else
        {
            area.Children.Add(Ui.Paragraph(provider.KeyHelp));
            var field = Ui.SecretField($"{provider.DisplayName} key", "Paste the key");
            void Save()
            {
                var key = field.Password;
                field.Password = "";
                Store(key);
            }
            button = Ui.SmallButton("Save key", Save);
            field.KeyDown += (_, e) =>
            {
                if (e.Key != VirtualKey.Enter) return;
                e.Handled = true;
                Save();
            };
            area.Children.Add(field);
            area.Children.Add(button);
        }
        area.Children.Add(outcome);
    }

    // Privacy --------------------------------------------------------------------------------------------------------

    private IEnumerable<UIElement> PrivacyPage()
    {
        yield return Ui.Paragraph("Island keeps its data on this PC. It has no account and sends no usage statistics or crash reports.");
        yield return new SettingRow("Data folder", "Settings, clipboard history, shelf, launch history and logs.", Ui.SmallButton("Open", _host.OpenDataFolder));
        yield return FilePath("", AppPaths.Default.Root);

        yield return Ui.SectionHeader("Network connections");
        yield return Ui.Paragraph("Island connects to these addresses only, and only after you add a key for the service under AI usage.");
        foreach (var connection in NetworkConnections.All) yield return new SettingRow(connection.Host, connection.Purpose);

        yield return Ui.SectionHeader("Delete");
        yield return Ui.Paragraph("Hooks in your coding agents are not data and stay in place. Remove them first under Coding agents if you want them gone.");
        var outcome = Outcome();
        yield return new ConfirmRow("Delete all local data", "Deletes settings, history, the shelf, logs and saved keys, then restarts Island. This cannot be undone.",
            "Delete", "Delete everything", DeleteAll);
        yield return outcome;

        async void DeleteAll()
        {
            try
            {
                Report(outcome, await _host.DeleteAllData(), true);
            }
            catch (Exception ex)
            {
                _services.Log.Error("settings", "Deleting local data failed", ex);
                Report(outcome, "Some data could not be deleted. Close Island and delete the data folder yourself.", true);
            }
        }
    }
}
