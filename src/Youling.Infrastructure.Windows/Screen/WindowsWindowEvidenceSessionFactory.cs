namespace Youling.Infrastructure.Windows.Screen;

public sealed class WindowsWindowEvidenceSessionFactory(
    IWindowSnapshotProvider? snapshotProvider = null,
    IWindowEvidenceClock? clock = null) : IWindowsWindowEvidenceSessionFactory
{
    private readonly IWindowSnapshotProvider? _snapshotProvider = snapshotProvider;
    private readonly IWindowEvidenceClock _clock = clock ?? new SystemWindowEvidenceClock();

    public IWindowsWindowEvidenceSession Create(WindowEvidenceCaptureOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (_snapshotProvider is null && !OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Window activity observation is supported on Windows only.");
        }

        var provider = _snapshotProvider ?? new WindowsWindowSnapshotProvider();
        return new WindowsWindowEvidenceSession(
            provider,
            new WindowEvidencePolicy(options.Policy),
            options,
            _clock);
    }
}
