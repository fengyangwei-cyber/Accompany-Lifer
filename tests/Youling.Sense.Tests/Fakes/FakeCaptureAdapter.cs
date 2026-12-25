using Youling.Contracts.Capabilities;
using Youling.Sense.Capture;

namespace Youling.Sense.Tests.Fakes;

internal sealed class FakeCaptureAdapter(CapabilityKind capability) : ICaptureAdapter
{
    private readonly object _sync = new();
    private bool _isCapturing;

    public CapabilityKind Capability { get; } = capability;
    public bool IsCapturing
    {
        get
        {
            lock (_sync)
            {
                return _isCapturing;
            }
        }
    }

    public int StartAttempts { get; private set; }
    public int StopAttempts { get; private set; }
    public bool FailStart { get; set; }
    public bool ActivateBeforeStartFailure { get; set; }
    public bool FailStop { get; set; }
    public bool StayInactiveAfterStart { get; set; }
    public bool BlockStartUntilCancelled { get; set; }
    public event EventHandler<CaptureProbeObservedEventArgs>? ProbeObserved;

    public async ValueTask StartAsync(
        CaptureActivation activation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EventHandler<CaptureProbeObservedEventArgs>? handler;
        lock (_sync)
        {
            StartAttempts++;
            if (FailStart)
            {
                if (ActivateBeforeStartFailure)
                {
                    _isCapturing = true;
                }

                throw new InvalidOperationException("Simulated capture start failure.");
            }

            _isCapturing = !StayInactiveAfterStart;
            handler = ProbeObserved;
        }

        if (BlockStartUntilCancelled)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        _ = handler;
    }

    public ValueTask StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            StopAttempts++;
            if (FailStop)
            {
                throw new InvalidOperationException("Simulated capture stop failure.");
            }

            _isCapturing = false;
        }

        return ValueTask.CompletedTask;
    }

    public bool EmitProbe()
    {
        EventHandler<CaptureProbeObservedEventArgs>? handler;
        lock (_sync)
        {
            if (!_isCapturing)
            {
                return false;
            }

            handler = ProbeObserved;
        }

        if (handler is null)
        {
            return true;
        }

        handler(
            this,
            new CaptureProbeObservedEventArgs(
                new CaptureProbe(Guid.NewGuid(), DateTimeOffset.UtcNow)));
        return true;
    }
}
