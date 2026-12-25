namespace Youling.Sense.Voice;

public readonly record struct GatedAudioFrame(
    Guid UtteranceId,
    long Sequence,
    ReadOnlyMemory<float> Samples,
    DateTimeOffset ObservedAt);

public sealed record SpeechRecognitionEvent(
    Guid UtteranceId,
    long Sequence,
    bool IsFinal,
    string Text,
    double Confidence,
    string? ErrorCode);

public interface IStreamingSpeechRecognizer
{
    IAsyncEnumerable<SpeechRecognitionEvent> RecognizeAsync(
        Guid utteranceId,
        IAsyncEnumerable<GatedAudioFrame> gatedFrames,
        CancellationToken cancellationToken);
}

public sealed record SpeechSynthesisChunk(
    long Sequence,
    ReadOnlyMemory<byte> Pcm48KhzMono16,
    bool IsFinal);

public interface IStreamingSpeechSynthesizer
{
    IAsyncEnumerable<SpeechSynthesisChunk> SynthesizeAsync(
        Guid utteranceId,
        string text,
        int maximumPcmBytes,
        CancellationToken cancellationToken);
}

public enum VoiceTransportState
{
    Idle,
    WaitingForNetwork,
    Streaming,
    Failed
}

public sealed record VoiceTransportEvent(
    VoiceTransportState State,
    string? ErrorCode = null);

/// <summary>
/// UI 可订阅的慢网络状态。等待期间先提供身体反馈；失败时保留文字入口，不谎报已识别。
/// </summary>
public interface IVoiceTransportStatus
{
    event EventHandler<VoiceTransportEvent>? StateChanged;
}
