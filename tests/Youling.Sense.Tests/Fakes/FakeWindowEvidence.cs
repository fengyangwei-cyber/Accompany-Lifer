using Youling.Contracts.Sensing;
using Youling.Infrastructure.Windows.Screen;
using Youling.Infrastructure.Windows.UiAutomation;

namespace Youling.Sense.Tests.Fakes;

internal sealed class FakeWindowEvidenceClock(DateTimeOffset utcNow) : IWindowEvidenceClock
{
    public DateTimeOffset UtcNow { get; private set; } = utcNow;

    public void Advance(TimeSpan duration)
    {
        UtcNow += duration;
    }
}

internal sealed class FakeWindowSnapshotProvider : IWindowSnapshotProvider
{
    public NativeWindowSnapshot? Snapshot { get; set; }

    public bool TryCapture(out NativeWindowSnapshot? snapshot)
    {
        snapshot = Snapshot;
        return snapshot is not null;
    }
}

internal sealed class FakeWindowEvidenceSession : IWindowsWindowEvidenceSession
{
    private bool _isObserving;

    public bool IsObserving => _isObserving;
    public int StartCalls { get; private set; }
    public int StopCalls { get; private set; }
    public int DisposeCalls { get; private set; }
    public event EventHandler<WindowActivityObservationEventArgs>? ObservationAvailable;

    public ValueTask StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StartCalls++;
        _isObserving = true;
        return ValueTask.CompletedTask;
    }

    public ValueTask StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StopCalls++;
        _isObserving = false;
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        _isObserving = false;
        return ValueTask.CompletedTask;
    }

    public bool Emit(WindowActivityObservation observation)
    {
        if (!_isObserving)
        {
            return false;
        }

        ObservationAvailable?.Invoke(
            this,
            new WindowActivityObservationEventArgs(observation));
        return true;
    }
}

internal sealed class FakeWindowEvidenceSessionFactory(
    FakeWindowEvidenceSession session) : IWindowsWindowEvidenceSessionFactory
{
    public FakeWindowEvidenceSession Session { get; } = session;
    public int CreateCalls { get; private set; }
    public WindowEvidenceCaptureOptions? LastOptions { get; private set; }

    public IWindowsWindowEvidenceSession Create(WindowEvidenceCaptureOptions options)
    {
        CreateCalls++;
        LastOptions = options;
        return Session;
    }
}

internal sealed class FakeUiAutomationProbeClient(
    Func<nint, UiAutomationProbeResponse> responseFactory) : IUiAutomationProbeClient
{
    public int Calls { get; private set; }

    public ValueTask<UiAutomationProbeResponse> ProbeAsync(
        nint windowHandle,
        UiAutomationLimits? limits = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = limits;
        Calls++;
        return ValueTask.FromResult(responseFactory(windowHandle));
    }
}
