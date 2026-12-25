using SoundFlow.Extensions.WebRtc.Apm;

namespace Youling.Infrastructure.Windows.Audio;

/// <summary>
/// 直接使用 WebRTC APM 的近端/参考流接口。
/// 不使用 SoundFlow 的 WebRtcApmModifier：其 1.4.x 集成层存在未向原生模块送入
/// 播放参考流的问题，本类会显式调用 ProcessReverseStream。
/// </summary>
public sealed class WebRtcAudioProcessingPipeline : IAudioProcessingPipeline
{
    public const int SampleRateHz = 48_000;
    public const int FrameSizeSamples = 480;
    private const int ReferenceStreamDelayMilliseconds = 40;

    private readonly object _sync = new();
    private readonly StreamConfig _nearInputConfig = new(SampleRateHz, 1);
    private readonly StreamConfig _nearOutputConfig = new(SampleRateHz, 1);
    private readonly StreamConfig _referenceInputConfig = new(SampleRateHz, 1);
    private readonly StreamConfig _referenceOutputConfig = new(SampleRateHz, 1);
    private AudioProcessingModule? _apm;
    private long _microphoneFramesProcessed;
    private long _referenceFramesProcessed;
    private long _nativeErrors;
    private bool _disposed;

    public AudioProcessingStatus Status
    {
        get
        {
            lock (_sync)
            {
                return new AudioProcessingStatus(
                    _apm is not null,
                    EchoCancellationEnabled: true,
                    NoiseSuppressionEnabled: true,
                    AutomaticGainControlEnabled: true,
                    SampleRateHz,
                    FrameSizeSamples,
                    _microphoneFramesProcessed,
                    _referenceFramesProcessed,
                    _nativeErrors);
            }
        }
    }

    public event EventHandler<ProcessedAudioFrameEventArgs>? FrameProcessed;

    public void BeginMicrophone()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_apm is not null)
            {
                throw new InvalidOperationException("Microphone processing is already active.");
            }

            AudioProcessingModule? apm = null;
            try
            {
                apm = new AudioProcessingModule();
                EnsureNoError(apm.Initialize(), "initialize");

                using var config = new ApmConfig();
                config.SetEchoCanceller(enabled: true, mobileMode: false);
                config.SetNoiseSuppression(
                    enabled: true,
                    NoiseSuppressionLevel.High);
                config.SetGainController1(
                    enabled: true,
                    GainControlMode.AdaptiveDigital,
                    targetLevelDbfs: -3,
                    compressionGainDb: 9,
                    enableLimiter: true);
                config.SetGainController2(enabled: false);
                config.SetHighPassFilter(enabled: true);
                config.SetPipeline(
                    maxInternalRate: SampleRateHz,
                    multiChannelRender: false,
                    multiChannelCapture: false,
                    DownmixMethod.AverageChannels);
                EnsureNoError(apm.ApplyConfig(config), "apply-config");
                apm.SetStreamDelayMs(ReferenceStreamDelayMilliseconds);
                _apm = apm;
                apm = null;
            }
            catch
            {
                apm?.Dispose();
                _nativeErrors++;
                throw;
            }
            finally
            {
                _microphoneFramesProcessed = 0;
                _referenceFramesProcessed = 0;
            }
        }
    }

    public void EndMicrophone()
    {
        lock (_sync)
        {
            _apm?.Dispose();
            _apm = null;
            _microphoneFramesProcessed = 0;
            _referenceFramesProcessed = 0;
        }
    }

    public void ProcessMicrophone(ReadOnlyMemory<float> samples)
    {
        if (samples.Length != FrameSizeSamples)
        {
            return;
        }

        float[] processed;
        lock (_sync)
        {
            if (_apm is null)
            {
                return;
            }

            var input = new[] { samples.ToArray() };
            var output = new[] { new float[FrameSizeSamples] };
            var error = _apm.ProcessStream(
                input,
                _nearInputConfig,
                _nearOutputConfig,
                output);
            if (error != ApmError.NoError)
            {
                _nativeErrors++;
                return;
            }

            _microphoneFramesProcessed++;
            processed = output[0];
        }

        // 输出只在本次内存回调期间有效；当前没有自动落盘、上传或识别。
        FrameProcessed?.Invoke(this, new ProcessedAudioFrameEventArgs(processed));
        Array.Clear(processed);
    }

    public void ProcessReference(ReadOnlyMemory<float> samples)
    {
        if (samples.Length != FrameSizeSamples)
        {
            return;
        }

        lock (_sync)
        {
            if (_apm is null)
            {
                return;
            }

            var input = new[] { samples.ToArray() };
            var output = new[] { new float[FrameSizeSamples] };
            var error = _apm.ProcessReverseStream(
                input,
                _referenceInputConfig,
                _referenceOutputConfig,
                output);
            if (error != ApmError.NoError)
            {
                _nativeErrors++;
                return;
            }

            _referenceFramesProcessed++;
            Array.Clear(output[0]);
        }
    }

    private void EnsureNoError(ApmError error, string operation)
    {
        if (error != ApmError.NoError)
        {
            throw new InvalidOperationException(
                $"WebRTC APM failed during '{operation}' with native code {error}.");
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _apm?.Dispose();
            _apm = null;
            _nearInputConfig.Dispose();
            _nearOutputConfig.Dispose();
            _referenceInputConfig.Dispose();
            _referenceOutputConfig.Dispose();
            _disposed = true;
        }
    }
}
