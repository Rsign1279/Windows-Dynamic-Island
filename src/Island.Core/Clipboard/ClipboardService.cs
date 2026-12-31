using System.Security.Cryptography;
using Island.Core.Platform;
using Island.Core.Settings;
using Microsoft.Data.Sqlite;

namespace Island.Core.Clipboard;

/// <summary>Clipboard history policy: what is recorded, for how long, and what happens when storage fails.</summary>
public sealed class ClipboardService : IClipboardService, IDisposable
{
    private readonly ClipboardStore _store;
    private readonly IClipboardMonitor _monitor;
    private readonly ISettingsService _settings;
    private readonly ILog _log;
    private readonly ITimer _prune;
    private volatile bool _paused;

    public event Action? Changed;

    public ClipboardService(ClipboardStore store, IClipboardMonitor monitor, ISettingsService settings, ILog log, TimeProvider? clock = null)
    {
        (_store, _monitor, _settings, _log) = (store, monitor, settings, log);
        _monitor.Accept = Accepts;
        _monitor.Captured += OnCaptured;
        _settings.Changed += OnSettingsChanged;
        if (settings.Current.ClipboardEnabled) _monitor.Start();
        // Retention is a promise about what is on disk, so it must hold even when nothing new is copied.
        _prune = (clock ?? TimeProvider.System).CreateTimer(_ => Prune(), null, TimeSpan.Zero, TimeSpan.FromHours(1));
    }

    /// <summary>Lasts until resumed or until Island restarts.</summary>
    public bool IsPaused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            Changed?.Invoke();
        }
    }

    public IReadOnlyList<ClipItem> Search(string? query, int limit = 100) => Try("search", () => _store.Search(query, limit), []);
    public ClipItem? Load(long id) => Try("load", () => _store.Load(id), null);

    public async Task<bool> CopyAsync(long id)
    {
        if (await Task.Run(() => Load(id)) is not { } item || !await _monitor.WriteAsync(item)) return false;
        await Task.Run(() => Change("touch", () => _store.Touch(id)));
        return true;
    }

    public void SetPinned(long id, bool pinned) => Change("pin", () => _store.SetPinned(id, pinned));
    public void Delete(long id) => Change("delete", () => _store.Delete(id));
    public void Clear(bool includePinned) => Change("clear", () => _store.Clear(includePinned));

    private bool Accepts(string? sourceApp) =>
        !_paused && _settings.Current.ClipboardEnabled && !IsExcluded(_settings.Current.ClipboardExcludedApps, sourceApp);

    internal static bool IsExcluded(IEnumerable<string> excluded, string? app)
    {
        static string Name(string s) => s.Trim().EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s.Trim()[..^4] : s.Trim();
        return app is not null && excluded.Any(e => string.Equals(Name(e), Name(app), StringComparison.OrdinalIgnoreCase));
    }

    private void OnCaptured(ClipContent content)
    {
        if (!Accepts(content.SourceApp)) return; // paused while the content was being read
        if (_settings.Current.ClipboardSkipSensitive && content.Kind is ClipKind.Text or ClipKind.Url
            && SensitiveContentDetector.Detect(content.Text!) is not null)
        {
            _log.Info("clipboard", "Skipped an item that looks sensitive");
            return;
        }
        Change("add", () => _store.Add(content, Retention));
    }

    private void OnSettingsChanged(IslandSettings before, IslandSettings after)
    {
        if (before.ClipboardEnabled != after.ClipboardEnabled)
        {
            if (after.ClipboardEnabled) _monitor.Start(); else _monitor.Stop();
        }
        if (before.ClipboardMaxItems != after.ClipboardMaxItems || before.ClipboardRetentionDays != after.ClipboardRetentionDays)
            Task.Run(Prune);
    }

    private ClipRetention Retention => new(Math.Max(1, _settings.Current.ClipboardMaxItems), TimeSpan.FromDays(Math.Clamp(_settings.Current.ClipboardRetentionDays, 1, 3650)));

    private void Prune()
    {
        if (Try("prune", () => _store.Prune(Retention), false)) Changed?.Invoke();
    }

    private void Change(string operation, Action action)
    {
        if (Try(operation, () => { action(); return true; }, false)) Changed?.Invoke();
    }

    /// <summary>History is a convenience: a full disk or broken key store is logged, never allowed to take the app down.</summary>
    private T Try<T>(string operation, Func<T> action, T fallback)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is SqliteException or CryptographicException or IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            _log.Error("clipboard", $"Could not {operation}", ex);
            return fallback;
        }
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        _monitor.Captured -= OnCaptured;
        _monitor.Stop();
        _prune.Dispose();
    }
}
