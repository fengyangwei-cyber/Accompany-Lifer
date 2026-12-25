using Youling.Contracts.Capabilities;
using Youling.Contracts.Sensing;
using Youling.Infrastructure.Windows.Screen;
using Youling.Sense.Capture;

namespace Youling.Sense.Screen;

/// <summary>
/// ScreenUnderstanding 的最小 B2 切片：只观察前台窗口元数据与空闲时长。
/// 只有有效租约才启动，撤销时等待观察循环停止；不会启动 WGC、键盘钩子或剪贴板读取。
/// </summary>
public sealed class WindowsWindowEvidenceCaptureAdapter(
    IWindowsWindowEvidenceSessionFactory sessionFactory,
    IWindowActivityObservationSink sink,
    WindowEvidenceCaptureOptions? options = null) : ICaptureAdapter
{
    private readonly IWindowsWindowEvidenceSessionFactory _sessionFactory =
        sessionFactory ?? throw new ArgumentNullException(nameof(sessionFactory));
    private readonly IWindowActivityObservationSink _sink =
        sink ?? throw new ArgumentNullException(nameof(sink));
    private readonly WindowEvidenceCaptureOptions _options = options ?? new();
    private readonly object _sync = new();
    private IWindowsWindowEvidenceSession? _session;
    private EventHandler<WindowActivityObservationEventArgs>? _handler;
    private int _accepting;

    public CapabilityKind Capability => CapabilityKind.ScreenUnderstanding;
    public event EventHandler<CaptureProbeObservedEventArgs>? ProbeObserved;

    public bool IsCapturing
    {
        get
        {
            lock (_sync)
            {
                return Volatile.Read(ref _accepting) != 0
                    && _session?.IsObserving == true;
            }
        }
    }

    public async ValueTask StartAsync(
        CaptureActivation activation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(activation);
        if (activation.Lease.Capability != CapabilityKind.ScreenUnderstanding)
        {
            throw new ArgumentException(
                "Activation is not a ScreenUnderstanding lease.",
                nameof(activation));
        }

        lock (_sync)
        {
            if (_session is not null)
            {
                throw new InvalidOperationException(
                    "A window evidence session is already active.");
            }
        }

        var session = _sessionFactory.Create(_options);
        EventHandler<WindowActivityObservationEventArgs> handler =
            (_, eventArgs) => OnObservation(eventArgs.Observation);
        lock (_sync)
        {
            _session = session;
            _handler = handler;
            Volatile.Write(ref _accepting, 1);
        }

        session.ObservationAvailable += handler;
        try
        {
            await session.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Volatile.Write(ref _accepting, 0);
            session.ObservationAvailable -= handler;
            await session.DisposeAsync().ConfigureAwait(false);
            lock (_sync)
            {
                _session = null;
                _handler = null;
            }

            throw;
        }
    }

    public async ValueTask StopAsync(CancellationToken cancellationToken)
    {
        IWindowsWindowEvidenceSession? session;
        EventHandler<WindowActivityObservationEventArgs>? handler;
        lock (_sync)
        {
            Volatile.Write(ref _accepting, 0);
            session = _session;
            handler = _handler;
        }

        if (session is null)
        {
            return;
        }

        if (handler is not null)
        {
            session.ObservationAvailable -= handler;
        }

        await session.StopAsync(cancellationToken).ConfigureAwait(false);
        await session.DisposeAsync().ConfigureAwait(false);
        lock (_sync)
        {
            _session = null;
            _handler = null;
        }
    }

    private void OnObservation(WindowActivityObservation observation)
    {
        if (Volatile.Read(ref _accepting) == 0)
        {
            return;
        }

        _ = ProbeObserved;
        _sink.Publish(observation);
    }
}
