using Microsoft.Win32;

namespace Island.Windows.Shell;

/// <summary>Start at sign-in through the per-user Run key. The installer uses the same value name.</summary>
public static class Startup
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "ISLAND";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void Set(bool enabled, string executable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        if (enabled) key.SetValue(ValueName, $"\"{executable}\" --startup");
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
