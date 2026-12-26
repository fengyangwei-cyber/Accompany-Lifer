using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Youling.Infrastructure.Windows.UiAutomation;

[SupportedOSPlatform("windows")]
public static class WindowsForegroundWindowAccessor
{
    public static nint GetForegroundWindowHandle() => GetForegroundWindow();

    public static bool BelongsToCurrentProcess(nint handle)
    {
        if (handle == 0) return false;
        _ = GetWindowThreadProcessId(handle, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    public static bool RestoreForeground(nint handle) =>
        handle != 0 && SetForegroundWindow(handle);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);
}
