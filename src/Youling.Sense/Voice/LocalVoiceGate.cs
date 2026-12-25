using Youling.Infrastructure.Windows.Audio;

namespace Youling.Sense.Voice;

public enum VoiceGateMode
{
    Disabled,
    PushToTalk,
    WakeWord,
    ExplicitContinuousSafety
}

public sealed record WakeWordMatch(
    bool Matched,
    string? WakeWordId = null,
    double Confidence = 0d);

/// <summary>
/// 本地唤醒词适配位。真实模型未选型时使用禁用实现，不能把能量阈值冒充唤醒词。
/// </summary>
public interface ILocalWakeWordDetector
{
    ValueTask<WakeWordMatch> DetectAsync(
        ReadOnlyMemory<float> frame,
        CancellationToken cancellationToken);
}

public sealed class DisabledWakeWordDetector : ILocalWakeWordDetector
{
    public ValueTask<WakeWordMatch> DetectAsync(
        ReadOnlyMemory<float> frame,
        CancellationToken cancellationToken)
    {
        _ = frame;
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(new WakeWordMatch(false));
    }
}

public sealed record VoiceGateDecision(
    VoiceGateMode Mode,
    bool ActivationPresent,
    bool SpeechDetected,
    bool UtteranceStarted,
    bool UtteranceEnded,
    bool AllowTranscription,
    bool AllowCloudTransmission,
    double RmsDbfs,
    long Sequence);

/// <summary>
/// 48 kHz/10 ms 本地 VAD 与传输门。云传输只有在显式激活模式且本地 VAD
/// 已开始一段语音后才可能为 true；连续安全模式永远不允许直接上传原始音频。
/// </summary>
public sealed class LocalVoiceGate(
    ILocalWakeWordDetector? wakeWordDetector = null,
    Func<DateTimeOffset>? clock = null)
{
    public const int RequiredFrameSamples = WebRtcAudioProcessingPipeline.FrameSizeSamples;
    private const double MinimumActivationDbfs = -42d;
    private const double NoiseFloorMarginDb = 10d;
    private const int SpeechFramesToStart = 2;
    private const int SilenceFramesToEnd = 12;

    private readonly ILocalWakeWordDetector _wakeWordDetector =
        wakeWordDetector ?? new DisabledWakeWordDetector();
    private readonly Func<DateTimeOffset> _clock =
        clock ?? (() => DateTimeOffset.UtcNow);
    private readonly object _sync = new();
    private VoiceGateMode _mode = VoiceGateMode.Disabled;
    private DateTimeOffset? _continuousDeadline;
    private double? _noiseFloorDbfs;
    private int _consecutiveSpeech;
    private int _consecutiveSilence;
    private bool _utteranceActive;
    private bool _wakeActivated;
    private long _sequence;
    private long _generation;

    public VoiceGateMode Mode
    {
        get
        {
            lock (_sync)
            {
                ExpireContinuousIfNeeded();
                return _mode;
            }
        }
    }

    public long ActivationGeneration
    {
        get
        {
            lock (_sync)
            {
                return _generation;
            }
        }
    }

    public VoiceActivation OpenPushToTalk()
    {
        lock (_sync)
        {
            SetModeLocked(VoiceGateMode.PushToTalk, deadline: null);
            _generation++;
            return new VoiceActivation(this, _generation);
        }
    }

    public void EnableWakeWord()
    {
        lock (_sync)
        {
            SetModeLocked(VoiceGateMode.WakeWord, deadline: null);
        }
    }

    public VoiceActivation EnableContinuousSafety(TimeSpan duration)
    {
        if (duration < TimeSpan.FromMinutes(1) || duration > TimeSpan.FromHours(8))
        {
            throw new ArgumentOutOfRangeException(nameof(duration));
        }

        lock (_sync)
        {
            SetModeLocked(
                VoiceGateMode.ExplicitContinuousSafety,
                _clock().Add(duration));
            _generation++;
            return new VoiceActivation(this, _generation);
        }
    }

    public void Disable()
    {
        lock (_sync)
        {
            SetModeLocked(VoiceGateMode.Disabled, deadline: null);
            _generation++;
        }
    }

    public async ValueTask<VoiceGateDecision> ProcessFrameAsync(
        ReadOnlyMemory<float> frame,
        CancellationToken cancellationToken = default)
    {
        if (frame.Length != RequiredFrameSamples)
        {
            throw new ArgumentException(
                $"Voice gate requires {RequiredFrameSamples}-sample frames.",
                nameof(frame));
        }

        var rms = CalculateRms(frame.Span);
        var rmsDbfs = rms <= 1e-9
            ? -180d
            : 20d * Math.Log10(rms);
        VoiceGateMode mode;
        bool activationPresent;
        bool wakeMatched = false;
        lock (_sync)
        {
            ExpireContinuousIfNeeded();
            mode = _mode;
            if (mode == VoiceGateMode.WakeWord && !_wakeActivated)
            {
                mode = VoiceGateMode.WakeWord;
            }
        }

        if (mode == VoiceGateMode.WakeWord)
        {
            var match = await _wakeWordDetector
                .DetectAsync(frame, cancellationToken)
                .ConfigureAwait(false);
            wakeMatched = match.Matched
                && match.Confidence is >= 0.5d and <= 1d
                && !string.IsNullOrWhiteSpace(match.WakeWordId)
                && match.WakeWordId.Length <= 64;
        }

        lock (_sync)
        {
            ExpireContinuousIfNeeded();
            if (mode != _mode)
            {
                return NeutralLocked(rmsDbfs);
            }

            if (wakeMatched)
            {
                _wakeActivated = true;
                _generation++;
                _utteranceActive = false;
                _consecutiveSpeech = 0;
                _consecutiveSilence = 0;
            }

            activationPresent = _mode switch
            {
                VoiceGateMode.PushToTalk => true,
                VoiceGateMode.WakeWord => _wakeActivated,
                VoiceGateMode.ExplicitContinuousSafety => _continuousDeadline > _clock(),
                _ => false
            };
            var threshold = Math.Max(
                MinimumActivationDbfs,
                (_noiseFloorDbfs ?? -65d) + NoiseFloorMarginDb);
            var speechAboveThreshold = rmsDbfs >= threshold;
            if (!activationPresent)
            {
                UpdateNoiseFloorLocked(rmsDbfs, activationPresent: false);
                ResetUtteranceLocked();
                return NeutralLocked(rmsDbfs);
            }

            if (speechAboveThreshold)
            {
                _consecutiveSpeech++;
                _consecutiveSilence = 0;
                if (!_utteranceActive
                    && _consecutiveSpeech >= SpeechFramesToStart)
                {
                    _utteranceActive = true;
                }
            }
            else
            {
                _consecutiveSpeech = 0;
                _consecutiveSilence++;
                if (_utteranceActive && _consecutiveSilence >= SilenceFramesToEnd)
                {
                    _utteranceActive = false;
                    _wakeActivated = false;
                }

                UpdateNoiseFloorLocked(rmsDbfs, activationPresent);
            }

            var utteranceStarted = _utteranceActive
                && _consecutiveSpeech == SpeechFramesToStart;
            var utteranceEnded = !_utteranceActive
                && _consecutiveSilence == SilenceFramesToEnd;
            var allowTranscription = _utteranceActive || utteranceStarted;
            var allowCloud = allowTranscription
                && _mode is VoiceGateMode.PushToTalk or VoiceGateMode.WakeWord;
            return new(
                _mode,
                activationPresent,
                speechAboveThreshold,
                utteranceStarted,
                utteranceEnded,
                allowTranscription,
                allowCloud,
                rmsDbfs,
                ++_sequence);
        }
    }

    private void SetModeLocked(VoiceGateMode mode, DateTimeOffset? deadline)
    {
        _mode = mode;
        _continuousDeadline = deadline;
        _wakeActivated = false;
        ResetUtteranceLocked();
    }

    private void ExpireContinuousIfNeeded()
    {
        if (_mode == VoiceGateMode.ExplicitContinuousSafety
            && _continuousDeadline <= _clock())
        {
            SetModeLocked(VoiceGateMode.Disabled, deadline: null);
            _generation++;
        }
    }

    private void ResetUtteranceLocked()
    {
        _utteranceActive = false;
        _consecutiveSpeech = 0;
        _consecutiveSilence = 0;
    }

    private void UpdateNoiseFloorLocked(double rmsDbfs, bool activationPresent)
    {
        if (activationPresent && rmsDbfs > MinimumActivationDbfs)
        {
            return;
        }

        _noiseFloorDbfs = _noiseFloorDbfs is null
            ? Math.Clamp(rmsDbfs, -90d, -42d)
            : Math.Clamp(
                (_noiseFloorDbfs.Value * 0.95d) + (rmsDbfs * 0.05d),
                -90d,
                -42d);
    }

    private VoiceGateDecision NeutralLocked(double rmsDbfs) =>
        new(
            _mode,
            ActivationPresent: false,
            SpeechDetected: false,
            UtteranceStarted: false,
            UtteranceEnded: false,
            AllowTranscription: false,
            AllowCloudTransmission: false,
            rmsDbfs,
            ++_sequence);

    private static double CalculateRms(ReadOnlySpan<float> samples)
    {
        double sumSquares = 0;
        foreach (var sample in samples)
        {
            sumSquares += sample * sample;
        }

        return Math.Sqrt(sumSquares / samples.Length);
    }

    private void CloseActivation(long generation)
    {
        lock (_sync)
        {
            if (_generation != generation)
            {
                return;
            }

            SetModeLocked(VoiceGateMode.Disabled, deadline: null);
            _generation++;
        }
    }

    public sealed class VoiceActivation : IDisposable
    {
        private LocalVoiceGate? _gate;
        private readonly long _generation;

        internal VoiceActivation(LocalVoiceGate gate, long generation)
        {
            _gate = gate;
            _generation = generation;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _gate, null)?.CloseActivation(_generation);
        }
    }
}
