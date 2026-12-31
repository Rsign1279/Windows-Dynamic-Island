using System.Globalization;
using System.Text.Json;

namespace Island.Core.Usage;

/// <summary>Reads untrusted JSON without throwing: a missing field or a wrong type is null.</summary>
internal static class JsonRead
{
    public static JsonElement? Obj(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    public static string? Str(this JsonElement e, string name, int maxLength = 128)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) return null;
        try
        {
            var s = v.GetString()!;
            return s.Length <= maxLength ? s : s[..maxLength];
        }
        catch (InvalidOperationException) { return null; } // half of a surrogate pair
    }

    public static double? Num(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;

    public static decimal? Dec(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            && v.TryGetDecimal(out var d) ? d : null;

    /// <summary>A decimal sent as a string, as Codex does for credits.</summary>
    public static decimal? DecStr(this JsonElement e, string name) =>
        decimal.TryParse(e.Str(name), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;

    public static bool Bool(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public static DateTimeOffset? Time(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            && v.TryGetDateTimeOffset(out var t) ? t : null;

    /// <summary>Unix seconds. Values outside a plausible range are treated as missing.</summary>
    public static DateTimeOffset? UnixTime(this JsonElement e, string name) =>
        e.Num(name) is { } s and > 0 and < 32_503_680_000 ? DateTimeOffset.FromUnixTimeSeconds((long)s) : null;

    /// <summary>A usage percentage. Providers may report a little over 100; nonsense is rejected.</summary>
    public static double? Percent(this JsonElement e, string name) =>
        e.Num(name) is { } p and >= 0 and <= 1000 ? p : null;
}
