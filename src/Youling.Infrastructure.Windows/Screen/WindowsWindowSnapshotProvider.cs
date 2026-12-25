using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Youling.Infrastructure.Windows.Screen;

[SupportedOSPlatform("windows")]
internal sealed class WindowsWindowSnapshotProvider : IWindowSnapshotProvider
{
    private const int SmRemoteSession = 0x1000;
    private const int MaximumClassNameCharacters = 256;
    private const int MaximumTitleCharacters = 512;

    public bool TryCapture(out NativeWindowSnapshot? snapshot)
    {
        snapshot = null;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        var windowHandle = GetForegroundWindow();
        if (windowHandle == 0)
        {
            return false;
        }

        _ = GetWindowThreadProcessId(windowHandle, out var processId);
        if (processId == 0)
        {
            return false;
        }

        var processName = "unknown";
        try
        {
            using var process = Process.GetProcessById(checked((int)processId));
            processName = process.ProcessName;
        }
        catch
        {
            // 进程可能已退出或不允许查询；只保留稳定占位名，不读取命令行或路径。
        }

        var windowClass = ReadWindowText(GetClassNameW, windowHandle, MaximumClassNameCharacters);
        var titleLength = GetWindowTextLengthW(windowHandle);
        var windowTitle = titleLength <= 0
            ? string.Empty
            : ReadWindowText(
                GetWindowTextW,
                windowHandle,
                Math.Min(titleLength + 1, MaximumTitleCharacters));
        var idleDuration = ReadIdleDuration();
        var isRemoteSession = GetSystemMetrics(SmRemoteSession) != 0;
        snapshot = new NativeWindowSnapshot(
            windowHandle,
            checked((int)processId),
            processName,
            windowClass,
            windowTitle,
            idleDuration,
            isRemoteSession);
        return true;
    }

    private delegate int WindowTextReader(nint windowHandle, StringBuilder text, int maximumCount);

    private static string ReadWindowText(
        WindowTextReader reader,
        nint windowHandle,
        int maximumCount)
    {
        var builder = new StringBuilder(maximumCount);
        var copied = reader(windowHandle, builder, builder.Capacity);
        return copied > 0 ? builder.ToString() : string.Empty;
    }

    private static TimeSpan ReadIdleDuration()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
        {
            return TimeSpan.Zero;
        }

        var currentTick = unchecked((uint)Environment.TickCount64);
        var elapsedMilliseconds = unchecked(currentTick - info.TickCount);
        return TimeSpan.FromMilliseconds(elapsedMilliseconds);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint TickCount;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(
        nint windowHandle,
        out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassNameW(
        nint windowHandle,
        StringBuilder className,
        int maximumCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetWindowTextLengthW(nint windowHandle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetWindowTextW(
        nint windowHandle,
        StringBuilder text,
        int maximumCount);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
