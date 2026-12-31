using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Island.Core.Launcher;
using Island.Core.Platform;

namespace Island.Core.Settings;

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(IslandSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;

/// <summary>
/// Settings in a versioned JSON file. A file that cannot be understood is moved aside as settings.corrupt-*.json and
/// defaults are used. One bad value resets only that value. A file from a newer version, or one that another program
/// had locked, is backed up before it is written.
/// </summary>
public sealed class SettingsStore : ISettingsService
{
    private readonly AppPaths _paths;
    private readonly ILog _log;
    private readonly Lock _gate = new();
    private IslandSettings _current;
    /// <summary>Set while the file holds something we did not write and must not lose.</summary>
    private string? _keepAs;

    public SettingsStore(AppPaths paths, ILog log)
    {
        (_paths, _log) = (paths, log);
        _current = Load();
    }

    public IslandSettings Current { get { lock (_gate) return _current; } }
    public event Action<IslandSettings, IslandSettings>? Changed;

    /// <summary>True when the last save failed, e.g. disk full. Settings still apply for this run.</summary>
    public bool LastSaveFailed { get; private set; }

    public void Update(Func<IslandSettings, IslandSettings> change)
    {
        IslandSettings old, next;
        lock (_gate)
        {
            old = _current;
            next = Normalize(change(old));
            if (Serialize(next) == Serialize(old)) return;
            _current = next;
            Save(next);
        }
        Changed?.Invoke(old, next);
    }

    private static string Serialize(IslandSettings s) => JsonSerializer.Serialize(s, SettingsJson.Default.IslandSettings);

    private IslandSettings Load()
    {
        string text;
        try
        {
            if (!File.Exists(_paths.Settings)) return new();
            using var reader = new StreamReader(new FileStream(_paths.Settings, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            text = reader.ReadToEnd();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Error("settings", "cannot read settings, using defaults", e);
            _keepAs = "unread";
            return new();
        }

        JsonObject? json;
        try { json = JsonNode.Parse(text, null, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, AllowDuplicateProperties = false }) as JsonObject; }
        catch (JsonException) { json = null; }
        if (json is null)
        {
            if (!Keep("corrupt", File.Move)) _keepAs = "corrupt";
            return new();
        }
        if (json["version"] is JsonValue v && v.TryGetValue(out int version) && version > IslandSettings.CurrentVersion) _keepAs = $"v{version}";
        return Normalize(Read(json));
    }

    /// <summary>
    /// Overlays the file onto the defaults one property at a time and skips values that do not parse. The overlay is
    /// needed because source-generated JSON sets a missing init-only property to default(T), not to its initializer.
    /// </summary>
    private IslandSettings Read(JsonObject json)
    {
        var merged = JsonSerializer.SerializeToNode(new IslandSettings(), SettingsJson.Default.IslandSettings)!.AsObject();
        foreach (var name in merged.Select(p => p.Key).ToList())
        {
            if (!json.TryGetPropertyValue(name, out var value)) continue;
            var fallback = merged[name]?.DeepClone();
            merged[name] = value?.DeepClone();
            try { merged.Deserialize(SettingsJson.Default.IslandSettings); }
            catch (JsonException)
            {
                merged[name] = fallback;
                _log.Error("settings", $"ignored invalid value for '{name}'");
            }
        }
        return merged.Deserialize(SettingsJson.Default.IslandSettings)!;
    }

    private bool Keep(string tag, Action<string, string, bool> how)
    {
        try
        {
            how(_paths.Settings, Path.Combine(_paths.Root, $"settings.{tag}-{DateTime.UtcNow:yyyyMMddHHmmssfff}.json"), true);
            return true;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log.Error("settings", "backup failed", e); return false; }
    }

    private void Save(IslandSettings s)
    {
        if (_keepAs is { } tag)
        {
            if (!Keep(tag, File.Copy)) { LastSaveFailed = true; return; }
            _keepAs = null;
        }
        try
        {
            Directory.CreateDirectory(_paths.Root);
            var temp = _paths.Settings + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
            {
                stream.Write(System.Text.Encoding.UTF8.GetBytes(Serialize(s)));
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, _paths.Settings, overwrite: true);
            LastSaveFailed = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LastSaveFailed = true;
            _log.Error("settings", "save failed", e);
        }
    }

    /// <summary>Clamps every value to its supported range. Null collections come from hand-edited files.</summary>
    public static IslandSettings Normalize(IslandSettings s)
    {
        var d = new IslandSettings();
        static double Clamp(double v, double lo, double hi, double fallback) => double.IsFinite(v) ? Math.Clamp(v, lo, hi) : fallback;
        static T Known<T>(T v, T fallback) where T : struct, Enum => Enum.IsDefined(v) ? v : fallback;
        static IReadOnlyList<LaunchItem> Items(IReadOnlyList<LaunchItem>? list) =>
            [.. (list ?? []).Where(i => i is { Id.Length: > 0, Name: not null, Target: not null }).DistinctBy(i => i.Id).Take(64)];
        return s with
        {
            Version = IslandSettings.CurrentVersion,
            OffsetX = Clamp(s.OffsetX, -4000, 4000, d.OffsetX),
            OffsetY = Clamp(s.OffsetY, 0, 400, d.OffsetY),
            Scale = Clamp(s.Scale, 0.75, 1.5, d.Scale),
            AnimationIntensity = Clamp(s.AnimationIntensity, 0, 1, d.AnimationIntensity),
            Fullscreen = Known(s.Fullscreen, d.Fullscreen),
            Visualizer = Known(s.Visualizer, d.Visualizer),
            Quiet = Known(s.Quiet, d.Quiet),
            ClipboardRetentionDays = Math.Clamp(s.ClipboardRetentionDays, 1, 365),
            ClipboardMaxItems = Math.Clamp(s.ClipboardMaxItems, 10, 1000),
            ClipboardExcludedApps = [.. (s.ClipboardExcludedApps ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(100)],
            PinnedApps = Items(s.PinnedApps),
            CustomShortcuts = Items(s.CustomShortcuts),
            DisabledUsageProviders = [.. (s.DisabledUsageProviders ?? []).Where(p => p is not null).Distinct()],
            UsageRefreshMinutes = Math.Clamp(s.UsageRefreshMinutes, 1, 120),
            UsageThresholds = [.. (s.UsageThresholds ?? []).Where(t => t is > 0 and <= 100).Distinct().Order().Take(5)],
            HotkeyToggle = s.HotkeyToggle ?? "",
            HotkeyLauncher = s.HotkeyLauncher ?? "",
            HotkeyClipboard = s.HotkeyClipboard ?? "",
        };
    }
}
