using Youling.Contracts.Capabilities;
using Youling.Infrastructure.Windows.Audio;
using Youling.Sense.Capture;

namespace Youling.Sense.Audio;

/// <summary>
/// 系统声音能力适配器。目标进程优先；只有授权范围明确允许时才回退整机设备回环。
/// 回环帧仅作为本地回声参考，不写入普通日志、遥测或持久队列。
/// </summary>
public sealed class WindowsSystemAudioCaptureAdapter(
    IWindowsAudioCaptureSessionFactory sessionFactory,
    IAudioProcessingPipeline pipeline) : ICaptureAdapter
{
    private readonly IWindowsAudioCaptureSessionFactory _sessionFactory =
        sessionFactory ?? throw new ArgumentNullException(nameof(sessionFactory));
    private readonly IAudioProcessingPipeline _pipeline =
        pipeline ?? throw new ArgumentNullException(nameof(pipeline));
    private readonly object _sync = new();
    private IWindowsAudioCaptureSession? _session;
    private EventHandler<AudioFrameAvailableEventArgs>? _frameHandler;
    private int _acceptingFrames;

    public CapabilityKind Capability => CapabilityKind.SystemAudio;
    public event EventHandler<CaptureProbeObservedEventArgs>? ProbeObserved;

    public bool IsCapturing
    {
        get
        {
            lock (_sync)
            {
                return Volatile.Read(ref _acceptingFrames) != 0
                    && _session?.IsCapturing == true;
            }
        }
    }

    public async ValueTask StartAsync(
        CaptureActivation activation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(activation);
        if (activation.Lease.Capability != CapabilityKind.SystemAudio
            || activation.SystemAudioScope is null)
        {
            throw new ArgumentException(
                "Activation does not contain a structured system-audio scope.",
                nameof(activation));
        }

        lock (_sync)
        {
            if (_session is not null)
            {
                throw new InvalidOperationException("A system-audio capture session is already active.");
            }
        }

        var session = await _sessionFactory
            .CreateSystemAudioAsync(activation.SystemAudioScope, cancellationToken)
            .ConfigureAwait(false);
        EventHandler<AudioFrameAvailableEventArgs> handler =
            (_, eventArgs) => OnFrame(eventArgs.Frame);
        lock (_sync)
        {
            _session = session;
            _frameHandler = handler;
            Volatile.Write(ref _acceptingFrames, 1);
        }

        session.FrameAvailable += handler;
        try
        {
            await session.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Volatile.Write(ref _acceptingFrames, 0);
            session.FrameAvailable -= handler;
            await session.DisposeAsync().ConfigureAwait(false);
            lock (_sync)
            {
                _session = null;
                _frameHandler = null;
            }

            throw;
        }
    }

    public async ValueTask StopAsync(CancellationToken cancellationToken)
    {
        IWindowsAudioCaptureSession? session;
        EventHandler<AudioFrameAvailableEventArgs>? handler;
        lock (_sync)
        {
            Volatile.Write(ref _acceptingFrames, 0);
            session = _session;
            handler = _frameHandler;
        }

        if (session is null)
        {
            return;
        }

        if (handler is not null)
        {
            session.FrameAvailable -= handler;
        }

        await session.StopAsync(cancellationToken).ConfigureAwait(false);
        await session.DisposeAsync().ConfigureAwait(false);
        lock (_sync)
        {
            _session = null;
            _frameHandler = null;
        }
    }

    private void OnFrame(AudioFrame frame)
    {
        if (Volatile.Read(ref _acceptingFrames) == 0)
        {
            return;
        }

        _ = ProbeObserved;
        _pipeline.ProcessReference(frame.Samples);
    }
}
