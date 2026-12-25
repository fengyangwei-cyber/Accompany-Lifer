using Youling.Contracts.Capabilities;

namespace Youling.Infrastructure.Windows.Audio;

public readonly record struct AudioFrame(
    ReadOnlyMemory<float> Samples,
    long Sequence,
    DateTimeOffset ObservedAt);

public sealed class AudioFrameAvailableEventArgs(AudioFrame frame) : EventArgs
{
    public AudioFrame Frame { get; } = frame;
}

/// <summary>
/// WASAPI 句柄边界。帧只在事件回调期间有效，调用方不得把回调参数写入文件、
/// 日志、遥测或持久队列。
/// </summary>
public interface IWindowsAudioCaptureSession : IAsyncDisposable
{
    bool IsCapturing { get; }
    event EventHandler<AudioFrameAvailableEventArgs>? FrameAvailable;

    ValueTask StartAsync(CancellationToken cancellationToken);
    ValueTask StopAsync(CancellationToken cancellationToken);
}

public interface IWindowsAudioCaptureSessionFactory
{
    ValueTask<IWindowsAudioCaptureSession> CreateMicrophoneAsync(
        CancellationToken cancellationToken);

    ValueTask<IWindowsAudioCaptureSession> CreateSystemAudioAsync(
        SystemAudioCaptureScope scope,
        CancellationToken cancellationToken);
}

public enum AudioEndpointDirection
{
    Capture,
    Render
}

public sealed record AudioEndpointInfo(
    string Id,
    string FriendlyName,
    AudioEndpointDirection Direction,
    bool IsDefaultCapture,
    bool IsDefaultRender);

public interface IWindowsAudioDeviceCatalog
{
    IReadOnlyList<AudioEndpointInfo> GetActiveEndpoints();
}

public sealed record AudioProcessingStatus(
    bool IsMicrophoneProcessingActive,
    bool EchoCancellationEnabled,
    bool NoiseSuppressionEnabled,
    bool AutomaticGainControlEnabled,
    int SampleRateHz,
    int FrameSizeSamples,
    long MicrophoneFramesProcessed,
    long ReferenceFramesProcessed,
    long NativeErrors);

public sealed class ProcessedAudioFrameEventArgs(ReadOnlyMemory<float> samples) : EventArgs
{
    public ReadOnlyMemory<float> Samples { get; } = samples;
}

/// <summary>
/// 本地音频处理端口。当前 B3 只验证回声消除、降噪和增益控制；
/// 处理后的帧只在内存回调中短期存在，不自动上传或落盘。
/// </summary>
public interface IAudioProcessingPipeline : IDisposable
{
    AudioProcessingStatus Status { get; }
    event EventHandler<ProcessedAudioFrameEventArgs>? FrameProcessed;

    void BeginMicrophone();
    void EndMicrophone();
    void ProcessMicrophone(ReadOnlyMemory<float> samples);
    void ProcessReference(ReadOnlyMemory<float> samples);
}
