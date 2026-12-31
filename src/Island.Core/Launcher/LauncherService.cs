using Island.Core.Clipboard;
using Island.Core.Platform;
using Island.Core.Settings;

namespace Island.Core.Launcher;

/// <summary>
/// Installed apps, custom shortcuts, pins and recents. An installed app can only be launched while it is present in the
/// system's own app list, so a stale or edited pin can never start something else.
/// </summary>
public sealed class LauncherService : ILauncherService, IDisposable
{
    internal const int MaxRecent = 12;
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);

    private sealed record Candidate(LaunchItem Item, string Folded, int[] WordStarts);

    private readonly IAppShell _shell;
    private readonly ISettingsService _settings;
    private readonly LaunchHistory _history;
    private readonly ILog _log;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private volatile IReadOnlyDictionary<string, Candidate>? _apps;
    private volatile Candidate[] _custom = [];
    private Task? _refresh;
    private DateTimeOffset _refreshedAt;

    public event Action? Changed;

    public LauncherService(IAppShell shell, ISettingsService settings, LaunchHistory history, ILog log, TimeProvider? clock = null)
    {
        (_shell, _settings, _history, _log) = (shell, settings, history, log);
        _clock = clock ?? TimeProvider.System;
        LoadCustom(settings.Current);
        settings.Changed += OnSettingsChanged;
        Task.Run(() => _ = history.Items); // the first read opens the database; keep that off the UI thread
    }

    /// <summary>Pins in the order they were added. Apps that have been uninstalled are left out.</summary>
    public IReadOnlyList<LaunchItem> Pinned => _settings.Current.PinnedApps.Select(Current).OfType<LaunchItem>().ToArray();

    /// <summary>Items launched from Island, most recent first, without the pinned ones.</summary>
    public IReadOnlyList<LaunchItem> Recent
    {
        get
        {
            var pinned = PinnedIds();
            return _history.Items.Values.Where(i => !pinned.Contains(i.Id)).OrderByDescending(i => i.LastLaunched)
                .Select(Current).OfType<LaunchItem>().Take(MaxRecent).ToArray();
        }
    }

    /// <summary>Re-reads the app list, at most once a minute. Concurrent calls share one read.</summary>
    public Task RefreshAsync()
    {
        lock (_gate)
        {
            if (_refresh is { IsCompleted: false }) return _refresh;
            if (_apps is not null && (_clock.GetUtcNow() - _refreshedAt).Duration() < RefreshInterval) return Task.CompletedTask;
            return _refresh = Read();
        }

        async Task Read()
        {
            try
            {
                var apps = await _shell.GetAppsAsync().ConfigureAwait(false);
                _apps = apps
                    .Select(a => new LaunchItem("app:" + a.AppId, DisplayText.Clean(a.Name, 120),
                        a.AppId.Contains('!') ? LaunchKind.PackagedApp : LaunchKind.Win32App, a.AppId))
                    .Where(i => i.Name.Length > 0)
                    .DistinctBy(i => i.Id)
                    .ToDictionary(i => i.Id, ToCandidate);
                lock (_gate) _refreshedAt = _clock.GetUtcNow();
                _log.Info("launcher", $"{_apps.Count} apps");
            }
            catch (Exception ex)
            {
                _log.Error("launcher", "Could not read the installed apps", ex);
                return;
            }
            Changed?.Invoke();
        }
    }

    public IReadOnlyList<LaunchItem> Search(string query, int limit = 12)
    {
        var folded = FuzzyMatcher.Fold(query);
        if (folded.Length == 0) return [];
        var now = _clock.GetUtcNow();
        var pinned = PinnedIds();
        return _custom.Concat(_apps?.Values ?? [])
            .Select(c => (c.Item, Score: FuzzyMatcher.Score(folded, c.Folded, c.WordStarts)))
            .Where(r => r.Score > 0)
            .Select(r => (Item: Decorate(r.Item, pinned), r.Score))
            .OrderByDescending(r => r.Score + UsageBoost(r.Item, now))
            .ThenBy(r => r.Item.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(limit)
            .Select(r => r.Item)
            .ToArray();
    }

    /// <summary>0 to 79, so with the length bonus it stays below the distance between match tiers.</summary>
    private static double UsageBoost(LaunchItem item, DateTimeOffset now) =>
        item.LastLaunched is not { } last ? 0
        : Math.Min(50, 12 * Math.Log2(1 + item.LaunchCount)) + 29 * Math.Exp(-Math.Max(0, (now - last).TotalDays) / 14);

    public Task<byte[]?> GetIconAsync(LaunchItem item, int size) => _shell.GetIconAsync(item, size);

    public async Task<string?> LaunchAsync(LaunchItem item)
    {
        if (item.Kind is LaunchKind.Win32App or LaunchKind.PackagedApp)
        {
            if (_apps is null) await RefreshAsync().ConfigureAwait(false);
            if (_apps is null) return "Windows did not return the list of installed apps.";
            if (!_apps.TryGetValue(item.Id, out var app)) return "This app is no longer installed.";
            item = app.Item;
        }
        else
        {
            if (ShortcutRules.Validate(item.Kind, item.Target, out var target) is { } problem) return problem;
            item = item with { Target = target };
        }

        if (await _shell.LaunchAsync(item).ConfigureAwait(false) is { } error) return error;
        await Task.Run(() => _history.Record(item)).ConfigureAwait(false);
        Changed?.Invoke();
        return null;
    }

    public void SetPinned(LaunchItem item, bool pinned) => _settings.Update(s =>
    {
        var others = s.PinnedApps.Where(p => p.Id != item.Id);
        return s with
        {
            PinnedApps = !pinned ? [.. others]
                : s.PinnedApps.Any(p => p.Id == item.Id) ? s.PinnedApps
                : [.. others, item with { Pinned = true, LaunchCount = 0, LastLaunched = null }],
        };
    });

    public string? AddCustom(string name, LaunchKind kind, string target)
    {
        if (ShortcutRules.Validate(kind, target, out var valid) is { } problem) return problem;
        if (_settings.Current.CustomShortcuts.Any(c => c.Kind == kind && string.Equals(c.Target, valid, StringComparison.OrdinalIgnoreCase)))
            return "This shortcut already exists.";
        var item = new LaunchItem("custom:" + Guid.NewGuid().ToString("N"), ShortcutRules.Name(name, kind, valid), kind, valid);
        _settings.Update(s => s with { CustomShortcuts = [.. s.CustomShortcuts, item] });
        return null;
    }

    public void RemoveCustom(string id) => _settings.Update(s => s with
    {
        CustomShortcuts = [.. s.CustomShortcuts.Where(c => c.Id != id)],
        PinnedApps = [.. s.PinnedApps.Where(p => p.Id != id)],
    });

    /// <summary>The up-to-date version of a stored item, or null when it no longer exists.</summary>
    private LaunchItem? Current(LaunchItem stored)
    {
        var pinned = PinnedIds();
        if (stored.Kind is not (LaunchKind.Win32App or LaunchKind.PackagedApp))
            return Array.Find(_custom, c => c.Item.Id == stored.Id) is { } custom ? Decorate(custom.Item, pinned) : null;
        if (_apps is not { } apps) return Decorate(stored, pinned); // not read yet; launching checks again
        return apps.TryGetValue(stored.Id, out var app) ? Decorate(app.Item, pinned) : null;
    }

    private LaunchItem Decorate(LaunchItem item, HashSet<string> pinned) =>
        _history.Items.TryGetValue(item.Id, out var used)
            ? item with { Pinned = pinned.Contains(item.Id), LaunchCount = used.LaunchCount, LastLaunched = used.LastLaunched }
            : item with { Pinned = pinned.Contains(item.Id) };

    private HashSet<string> PinnedIds() => [.. _settings.Current.PinnedApps.Select(p => p.Id)];

    private void OnSettingsChanged(IslandSettings before, IslandSettings after)
    {
        if (ReferenceEquals(before.PinnedApps, after.PinnedApps) && ReferenceEquals(before.CustomShortcuts, after.CustomShortcuts)) return;
        LoadCustom(after);
        Changed?.Invoke();
    }

    private void LoadCustom(IslandSettings settings) => _custom =
    [
        .. settings.CustomShortcuts
            .Where(c => ShortcutRules.Validate(c.Kind, c.Target, out _) is null)
            .Select(c => ToCandidate(c with { Name = DisplayText.Clean(c.Name, 80) })),
    ];

    private static Candidate ToCandidate(LaunchItem item)
    {
        var folded = FuzzyMatcher.Fold(item.Name);
        return new Candidate(item, folded, FuzzyMatcher.WordStarts(item.Name, folded));
    }

    public void Dispose() => _settings.Changed -= OnSettingsChanged;
}
