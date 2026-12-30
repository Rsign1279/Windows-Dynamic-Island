namespace Island.Core.Shelf;

/// <summary>Lexical rules for Windows paths. Never touches the file system.</summary>
public static class WindowsPath
{
    private const int MaxLength = 32_000;

    /// <summary>
    /// Accepts absolute drive (<c>C:\a</c>) and UNC (<c>\\server\share\a</c>) paths. Rejects relative paths, device
    /// paths, alternate data streams, wildcards, quotes and <c>.</c> or <c>..</c> segments.
    /// </summary>
    public static bool TryNormalize(string? input, out string path)
    {
        path = "";
        if (string.IsNullOrWhiteSpace(input) || input.Length > MaxLength) return false;
        var s = input.Trim().Replace('/', '\\');
        var unc = s.StartsWith(@"\\", StringComparison.Ordinal);
        if (!unc && !(s.Length >= 3 && char.IsAsciiLetter(s[0]) && s[1] == ':' && s[2] == '\\')) return false;

        var rest = s[(unc ? 2 : 3)..];
        if (rest.Any(c => c < ' ' || c is '<' or '>' or '"' or '|' or '?' or '*' or ':')) return false;
        var segments = rest.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(x => x is "." or "..") || (unc && segments.Length < 2)) return false;

        path = (unc ? @"\\" : $@"{char.ToUpperInvariant(s[0])}:\") + string.Join('\\', segments);
        return true;
    }

    public static bool IsUnc(string path) => path.StartsWith(@"\\", StringComparison.Ordinal);

    /// <summary><c>C:\</c> or <c>\\server\share</c>: the unit that is reachable or not.</summary>
    public static string Root(string path) =>
        IsUnc(path) ? @"\\" + string.Join('\\', path[2..].Split('\\').Take(2)) : path[..3];

    public static string Name(string path) => path.TrimEnd('\\').Split('\\')[^1] is { Length: > 0 } name ? name : path;

    /// <summary>Lower-case extension with its dot. Windows ignores trailing dots and spaces, so "a.exe. " is an .exe.</summary>
    public static string Extension(string path)
    {
        var name = Name(path).TrimEnd('.', ' ');
        var dot = name.LastIndexOf('.');
        return dot < 0 ? "" : name[dot..].ToLowerInvariant();
    }
}
