using Island.Core.Clipboard;
using Island.Core.Shelf;

namespace Island.Core.Launcher;

/// <summary>
/// What a custom shortcut may be: a local .exe, a folder, or an http(s) address. A target is only ever a single path or
/// address; there is no way to attach arguments. Checked when a shortcut is added and again before every launch,
/// because the settings file can be edited by hand.
/// </summary>
public static class ShortcutRules
{
    /// <summary>Null when valid, otherwise the reason to show.</summary>
    public static string? Validate(LaunchKind kind, string? input, out string target)
    {
        target = "";
        switch (kind)
        {
            case LaunchKind.Website:
                var text = input?.Trim() ?? "";
                if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
                if (text.Length > 2048 || !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Host.Length == 0
                    || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                    return "Enter a web address that starts with https:// or http://.";
                if (uri.UserInfo.Length > 0) return "Web addresses with a user name or password are not supported.";
                target = uri.AbsoluteUri;
                return null;

            case LaunchKind.Executable:
                if (!WindowsPath.TryNormalize(input, out var program)) return "Enter the full path of a program, without quotes or arguments.";
                if (WindowsPath.IsUnc(program)) return "Programs on a network path are not supported.";
                if (WindowsPath.Extension(program) != ".exe") return "Only .exe programs can be added. Scripts and installers are not supported.";
                target = program;
                return null;

            case LaunchKind.Folder:
                if (!WindowsPath.TryNormalize(input, out target)) return "Enter the full path of a folder.";
                return null;

            default:
                return "Only programs, folders and websites can be added.";
        }
    }

    /// <summary>A name for the shortcut: the given one, or one derived from the target.</summary>
    public static string Name(string? given, LaunchKind kind, string target) =>
        DisplayText.Clean(given, 80) is { Length: > 0 } name ? name
        : kind == LaunchKind.Website ? new Uri(target).Host
        : kind == LaunchKind.Executable ? DisplayText.Clean(Path.GetFileNameWithoutExtension(WindowsPath.Name(target)), 80)
        : DisplayText.Clean(WindowsPath.Name(target), 80);

    /// <summary>What a typed query could be added as, or null when it is just a search.</summary>
    public static LaunchKind? Recognize(string query)
    {
        var text = query.Trim();
        if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return Validate(LaunchKind.Website, text, out _) is null ? LaunchKind.Website : null;
        if (!WindowsPath.TryNormalize(text, out var path)) return null;
        return WindowsPath.Extension(path) == ".exe" ? LaunchKind.Executable : LaunchKind.Folder;
    }
}
