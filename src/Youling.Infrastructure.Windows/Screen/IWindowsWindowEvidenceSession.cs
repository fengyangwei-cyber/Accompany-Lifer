using Youling.Contracts.Sensing;

namespace Youling.Infrastructure.Windows.Screen;

public sealed record WindowEvidenceCaptureOptions
{
    public TimeSpan CaptureInterval { get; init; } = TimeSpan.FromMilliseconds(250);
    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan ObservationTtl { get; init; } = TimeSpan.FromSeconds(5);
    public WindowEvidencePolicyOptions Policy { get; init; } = new();
}

public sealed class WindowActivityObservationEventArgs(
    WindowActivityObservation observation) : EventArgs
{
    public WindowActivityObservation Observation { get; } = observation;
}

public interface IWindowsWindowEvidenceSession : IAsyncDisposable
{
    bool IsObserving { get; }
    event EventHandler<WindowActivityObservationEventArgs>? ObservationAvailable;

    ValueTask StartAsync(CancellationToken cancellationToken);
    ValueTask StopAsync(CancellationToken cancellationToken);
}

public interface IWindowsWindowEvidenceSessionFactory
{
    IWindowsWindowEvidenceSession Create(WindowEvidenceCaptureOptions options);
}

public interface IWindowSnapshotProvider
{
    bool TryCapture(out NativeWindowSnapshot? snapshot);
}

public interface IWindowEvidenceClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemWindowEvidenceClock : IWindowEvidenceClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
