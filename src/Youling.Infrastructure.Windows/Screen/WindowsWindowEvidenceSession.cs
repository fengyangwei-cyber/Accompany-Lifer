using Youling.Contracts.Sensing;
using Youling.Infrastructure.Windows.UiAutomation;

namespace Youling.Infrastructure.Windows.Screen;

internal sealed class WindowsWindowEvidenceSession(
    IWindowSnapshotProvider snapshotProvider,
    WindowEvidencePolicy policy,
    WindowEvidenceCaptureOptions options,
    IWindowEvidenceClock clock,
    IUiAutomationProbeClient? probeClient = null) : IWindowsWindowEvidenceSession
{
    private readonly IWindowSnapshotProvider _snapshotProvider =
        snapshotProvider ?? throw new ArgumentNullException(nameof(snapshotProvider));
    private readonly WindowEvidencePolicy _policy =
        policy ?? throw new ArgumentNullException(nameof(policy));
    private readonly IWindowEvidenceClock _clock =
        clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IUiAutomationProbeClient? _probeClient = probeClient;
    private readonly WindowEvidenceCaptureOptions _options = Validate(options);
    private CancellationTokenSource? _cancellation;
    private Task? _runTask;
    private long _sequence;
    private int _isObserving;

    public bool IsObserving => Volatile.Read(ref _isObserving) != 0;
    public event EventHandler<WindowActivityObservationEventArgs>? ObservationAvailable;

    public ValueTask StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _isObserving, 1) != 0)
        {
            throw new InvalidOperationException("The window evidence session is already active.");
        }

        _cancellation = new CancellationTokenSource();
        _runTask = Task.Run(
            () => RunAsync(_cancellation.Token),
            CancellationToken.None);
        return ValueTask.CompletedTask;
    }

    public async ValueTask StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Exchange(ref _isObserving, 0);
        _cancellation?.Cancel();
        if (_runTask is not null)
        {
            try
            {
                await _runTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 正常停采路径。
            }
        }

        _runTask = null;
        _cancellation?.Dispose();
        _cancellation = null;
        Interlocked.Exchange(ref _isObserving, 0);
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_options.CaptureInterval);
        NativeWindowSnapshot? lastSnapshot = null;
        WindowPolicyDecision? lastDecision = null;
        DateTimeOffset lastEmittedAt = DateTimeOffset.MinValue;
        var inputCadence = new InputCadenceAggregator(_options.HeartbeatInterval);

        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!IsObserving
                || !_snapshotProvider.TryCapture(out var snapshot)
                || snapshot is null)
            {
                continue;
            }

            var decision = _policy.Evaluate(snapshot);
            if (decision.Disposition == WindowPolicyDisposition.ExcludePetSelf)
            {
                lastSnapshot = null;
                lastDecision = null;
                inputCadence.Reset();
                continue;
            }

            var now = _clock.UtcNow;
            inputCadence.Observe(snapshot.LastInputTick);
            var windowChanged = lastSnapshot is null
                || lastSnapshot.WindowHandle != snapshot.WindowHandle
                || lastSnapshot.ProcessId != snapshot.ProcessId;
            var uiAutomationAvailability =
                UiAutomationObservationAvailability.NotRequested;
            bool? containsPasswordField = null;
            if (windowChanged
                && decision.Disposition == WindowPolicyDisposition.AllowFutureCapture
                && _probeClient is not null)
            {
                var probe = await _probeClient
                    .ProbeAsync(snapshot.WindowHandle, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                uiAutomationAvailability = probe.Status switch
                {
                    UiAutomationProbeStatus.Ok =>
                        UiAutomationObservationAvailability.Available,
                    UiAutomationProbeStatus.NoElement =>
                        UiAutomationObservationAvailability.NoElement,
                    UiAutomationProbeStatus.AccessDenied =>
                        UiAutomationObservationAvailability.AccessDenied,
                    UiAutomationProbeStatus.TimedOut =>
                        UiAutomationObservationAvailability.TimedOut,
                    _ => UiAutomationObservationAvailability.Unavailable
                };
                containsPasswordField = probe.Status == UiAutomationProbeStatus.Ok
                    ? probe.ContainsPasswordField
                    : null;
                var passwordFieldDetected =
                    probe.Status == UiAutomationProbeStatus.Ok
                    && probe.ContainsPasswordField;
                if (probe.Status != UiAutomationProbeStatus.Ok
                    || passwordFieldDetected)
                {
                    decision = new(
                        WindowPolicyDisposition.Block,
                        passwordFieldDetected
                            ? WindowSensitivityReason.PasswordField
                            : WindowSensitivityReason.UiAutomationUnavailable);
                }
            }

            var sensitivityChanged = lastDecision != decision;
            var heartbeatDue = now - lastEmittedAt >= _options.HeartbeatInterval;
            if (!windowChanged && !sensitivityChanged && !heartbeatDue)
            {
                continue;
            }

            var observation = new WindowActivityObservation(
                Interlocked.Increment(ref _sequence),
                now,
                snapshot.ProcessName,
                snapshot.WindowClass,
                IsForeground: true,
                snapshot.IdleDuration,
                decision.Reason,
                decision.Disposition == WindowPolicyDisposition.Block
                    ? WindowCaptureDisposition.Blocked
                    : WindowCaptureDisposition.AllowedForFutureCapture,
                now.Add(_options.ObservationTtl),
                uiAutomationAvailability,
                containsPasswordField,
                WindowContentClassifier.Classify(snapshot),
                inputCadence.ConsumeBurstsPerSecond());
            lastSnapshot = snapshot;
            lastDecision = decision;
            lastEmittedAt = now;
            if (IsObserving)
            {
                ObservationAvailable?.Invoke(
                    this,
                    new WindowActivityObservationEventArgs(observation));
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private static WindowEvidenceCaptureOptions Validate(
        WindowEvidenceCaptureOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.CaptureInterval < TimeSpan.FromMilliseconds(50)
            || options.CaptureInterval > TimeSpan.FromSeconds(30)
            || options.HeartbeatInterval < options.CaptureInterval
            || options.HeartbeatInterval > TimeSpan.FromMinutes(1)
            || options.ObservationTtl <= TimeSpan.Zero
            || options.ObservationTtl > TimeSpan.FromMinutes(5))
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        return options;
    }
}
