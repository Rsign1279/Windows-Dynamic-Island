namespace Island.Core.Media;

/// <summary>Interprets the app ids that media sessions carry (AppUserModelId, or an executable name).</summary>
public static class AppIdentity
{
    // Browsers whose app id says nothing about the executable. The Firefox id is the hash of its default install folder.
    private static readonly Dictionary<string, (string Name, string Exe)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Chrome"] = ("Google Chrome", "chrome"),
        ["MSEdge"] = ("Microsoft Edge", "msedge"),
        ["308046B0AF4A39CB"] = ("Firefox", "firefox"),
        ["Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic"] = ("Media Player", "Microsoft.Media.Player"),
    };

    /// <summary>One app can have several sessions; the first keeps the plain app id.</summary>
    public static string SessionId(string appId, int ordinal) => ordinal <= 1 ? appId : $"{appId}#{ordinal}";

    public static string AppIdOf(string sessionId)
    {
        var hash = sessionId.LastIndexOf('#');
        return hash > 0 && int.TryParse(sessionId.AsSpan(hash + 1), out _) ? sessionId[..hash] : sessionId;
    }

    /// <summary>A readable name when Windows knows none, e.g. "Spotify.exe" becomes "Spotify".</summary>
    public static string FallbackName(string appId)
    {
        if (Known.TryGetValue(appId, out var known)) return known.Name;
        var name = ExecutableName(appId);
        if (name.IndexOf('!') is >= 0 and var bang) name = name[..bang];   // package family name
        if (name.LastIndexOf('_') is > 0 and var hash) name = name[..hash];
        if (name.LastIndexOf('.') is > 0 and var dot && dot < name.Length - 1) name = name[(dot + 1)..];
        name = TextRules.Clean(name, 60) ?? "";
        return name.Length == 0 ? "Unknown app" : char.ToUpperInvariant(name[0]) + name[1..];
    }

    /// <summary>True when an unpackaged process with this executable name can be the owner of the session.</summary>
    public static bool MatchesExecutable(string appId, string executable)
    {
        var expected = Known.TryGetValue(appId, out var known) ? known.Exe : ExecutableName(appId);
        var actual = ExecutableName(executable);
        // Desktop apps often use reverse-domain ids, e.g. com.tidal.TIDAL for TIDAL.exe.
        return actual.Length > 0 && (string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase)
            || expected.EndsWith("." + actual, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Only plain ids are used to build a shell path.</summary>
    public static bool IsSafeForShell(string appId) =>
        appId.Length is > 0 and <= 256 && !appId.Contains("..", StringComparison.Ordinal)
        && appId.AsSpan().IndexOfAny(['/', ':', '"', '*', '?', '<', '>', '|']) < 0
        && !appId.Any(char.IsControl);

    private static string ExecutableName(string value)
    {
        value = value[(value.LastIndexOfAny(['\\', '/']) + 1)..];
        return value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? value[..^4] : value;
    }
}

internal static class TextRules
{
    /// <summary>Trims and bounds a string from another app, and removes control and direction-override characters.</summary>
    public static string? Clean(string? value, int max = 300)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = new System.Text.StringBuilder(Math.Min(value.Length, max));
        foreach (var c in value)
        {
            if (text.Length == max) break;
            if (char.IsControl(c)) { if (text.Length > 0 && text[^1] != ' ') text.Append(' '); }
            else if (c is not ((>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'))) text.Append(c);
        }
        if (text.Length > 0 && char.IsHighSurrogate(text[^1])) text.Length--;
        var result = text.ToString().Trim();
        return result.Length == 0 ? null : result;
    }
}
