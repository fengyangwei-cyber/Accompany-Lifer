namespace Youling.Infrastructure.Windows.Platform;

public static class WindowsPlatformProbe
{
    public static string Describe() =>
        OperatingSystem.IsWindows()
            ? $"Windows {Environment.OSVersion.Version}; process={Environment.ProcessArchitecture}"
            : "Non-Windows runtime; Windows capture and audio adapters are unavailable.";
}

