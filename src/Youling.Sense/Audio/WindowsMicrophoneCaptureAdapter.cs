using Youling.Contracts.Capabilities;
using Youling.Infrastructure.Windows.Audio;
using Youling.Sense.Capture;

namespace Youling.Sense.Audio;

/// <summary>
/// 麦克风能力适配器。构造时不打开设备；只有有效 Microphone 租约启动会话。
/// 原始帧同步送入本地 APM，关闭租约时先断开帧路径，再释放 WASAPI 句柄。
/// </summary>
public sealed class WindowsMicrophoneCaptureAdapter(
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

    public CapabilityKind Capability => CapabilityKind.Microphone;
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
        if (activation.Lease.Capability != CapabilityKind.Microphone)
        {
            throw new ArgumentException("Activation is not a microphone lease.", nameof(activation));
        }

        lock (_sync)
        {
            if (_session is not null)
            {
                throw new InvalidOperationException("A microphone capture session is already active.");
            }
        }

        var session = await _sessionFactory
            .CreateMicrophoneAsync(cancellationToken)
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
            _pipeline.BeginMicrophone();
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

            _pipeline.EndMicrophone();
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
            _pipeline.EndMicrophone();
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

        _pipeline.EndMicrophone();
    }

    private void OnFrame(AudioFrame frame)
    {
        if (Volatile.Read(ref _acceptingFrames) == 0)
        {
            return;
        }

        _ = ProbeObserved;
        _pipeline.ProcessMicrophone(frame.Samples);
    }
}
