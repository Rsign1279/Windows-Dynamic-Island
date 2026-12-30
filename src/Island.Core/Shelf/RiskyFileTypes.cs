namespace Island.Core.Shelf;

/// <summary>File types that run code when opened, so opening them needs a confirmation.</summary>
public static class RiskyFileTypes
{
    private static readonly HashSet<string> Extensions =
    [
        ".exe", ".com", ".scr", ".pif", ".cpl", ".msi", ".msp", ".mst", ".msix", ".msixbundle", ".appx", ".appxbundle", ".appinstaller",
        ".bat", ".cmd", ".ps1", ".ps1xml", ".psm1", ".psd1", ".psc1", ".vbs", ".vbe", ".js", ".jse", ".ws", ".wsf", ".wsc", ".wsh", ".sct",
        ".hta", ".jar", ".jnlp", ".py", ".pyw", ".pyz", ".rb", ".pl", ".sh", ".reg", ".inf", ".lnk", ".url", ".website", ".scf", ".library-ms",
        ".search-ms", ".settingcontent-ms", ".application", ".appref-ms", ".gadget", ".msc", ".chm", ".hlp", ".dll", ".sys", ".xll", ".xlam",
        ".docm", ".dotm", ".xlsm", ".xltm", ".pptm", ".potm", ".ppsm", ".iso", ".img", ".vhd", ".vhdx", ".rdp", ".theme", ".themepack", ".diagcab",
    ];

    public static bool Contains(string path) => Extensions.Contains(WindowsPath.Extension(path));
}
