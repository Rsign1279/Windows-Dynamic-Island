using System.Runtime.InteropServices;

namespace Island.E2E;

/// <summary>
/// "Animation effects" in Windows' settings. It is off on Windows Server, where ISLAND then rightly does not move. So the tests
/// turn it on, or they would test and measure an island without motion, and put it back at the end.
/// </summary>
internal sealed partial class WindowsAnimations : IDisposable
{
    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool Read(uint action, uint parameter, out int value, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool Write(uint action, uint parameter, nint value, uint flags);

    public bool WereOn { get; } = IsOn;
    public static bool IsOn => Read(0x1042, 0, out var on, 0) && on != 0;

    public static void Set(bool on)
    {
        Write(0x1043, 0, on ? 1 : 0, 3 /* save it and tell every program, as the Settings app does; Windows does not tell without saving */);
        if (IsOn != on) throw new InvalidOperationException($"Windows did not turn its animations {(on ? "on" : "off")} (error {Marshal.GetLastPInvokeError()})");
    }

    public void Dispose() => Set(WereOn);
}
