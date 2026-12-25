using Youling.Infrastructure.Windows.Audio;

namespace Youling.Sense.Tests.Fakes;

internal sealed class FakeWindowsAudioBackend : IWindowsAudioBackend
{
    public FakeAudioCaptureSession MicrophoneSession { get; } = new();
    public FakeAudioCaptureSession ProcessSession { get; } = new();
    public FakeAudioCaptureSession DeviceSession { get; } = new();
    public bool FailProcessLoopback { get; set; }
    public List<uint> RequestedProcessIds { get; } = [];
    public int MicrophoneCalls { get; private set; }
    public int ProcessCalls { get; private set; }
    public int DeviceCalls { get; private set; }

    public ValueTask<IWindowsAudioCaptureSession> CreateMicrophoneAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        MicrophoneCalls++;
        return ValueTask.FromResult<IWindowsAudioCaptureSession>(MicrophoneSession);
    }

    public ValueTask<IWindowsAudioCaptureSession> CreateProcessLoopbackAsync(
        uint processId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ProcessCalls++;
        RequestedProcessIds.Add(processId);
        if (FailProcessLoopback)
        {
            throw new InvalidOperationException("Simulated process-loopback failure.");
        }

        return ValueTask.FromResult<IWindowsAudioCaptureSession>(ProcessSession);
    }

    public ValueTask<IWindowsAudioCaptureSession> CreateDeviceLoopbackAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DeviceCalls++;
        return ValueTask.FromResult<IWindowsAudioCaptureSession>(DeviceSession);
    }
}

internal sealed class FakeAudioCaptureSession : IWindowsAudioCaptureSession
{
    private bool _isCapturing;

    public bool IsCapturing => _isCapturing;
    public int StartCalls { get; private set; }
    public int StopCalls { get; private set; }
    public int DisposeCalls { get; private set; }
    public event EventHandler<AudioFrameAvailableEventArgs>? FrameAvailable;

    public ValueTask StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StartCalls++;
        _isCapturing = true;
        return ValueTask.CompletedTask;
    }

    public ValueTask StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StopCalls++;
        _isCapturing = false;
        return ValueTask.CompletedTask;
    }

    public bool EmitFrame(float[] samples)
    {
        if (!_isCapturing)
        {
            return false;
        }

        FrameAvailable?.Invoke(
            this,
            new AudioFrameAvailableEventArgs(
                new AudioFrame(samples, Sequence: 1, DateTimeOffset.UtcNow)));
        return true;
    }

    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        _isCapturing = false;
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakeAudioProcessingPipeline : IAudioProcessingPipeline
{
    public bool IsMicrophoneActive { get; private set; }
    public int BeginMicrophoneCalls { get; private set; }
    public int EndMicrophoneCalls { get; private set; }
    public int MicrophoneFrames { get; private set; }
    public int ReferenceFrames { get; private set; }
    public event EventHandler<ProcessedAudioFrameEventArgs>? FrameProcessed;

    public AudioProcessingStatus Status => new(
        IsMicrophoneActive,
        true,
        true,
        true,
        48_000,
        480,
        MicrophoneFrames,
        ReferenceFrames,
        0);

    public void BeginMicrophone()
    {
        BeginMicrophoneCalls++;
        IsMicrophoneActive = true;
    }

    public void EndMicrophone()
    {
        EndMicrophoneCalls++;
        IsMicrophoneActive = false;
    }

    public void ProcessMicrophone(ReadOnlyMemory<float> samples)
    {
        MicrophoneFrames++;
        FrameProcessed?.Invoke(this, new ProcessedAudioFrameEventArgs(samples));
    }

    public void ProcessReference(ReadOnlyMemory<float> samples)
    {
        _ = samples;
        ReferenceFrames++;
    }

    public void Dispose()
    {
    }
}
