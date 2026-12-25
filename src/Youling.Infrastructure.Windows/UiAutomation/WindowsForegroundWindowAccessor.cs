using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Youling.Infrastructure.Windows.UiAutomation;

[SupportedOSPlatform("windows")]
public static class WindowsForegroundWindowAccessor
{
    public static nint GetForegroundWindowHandle() => GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
}
