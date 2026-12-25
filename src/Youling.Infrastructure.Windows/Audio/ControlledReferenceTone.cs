using NAudio.Wave;

namespace Youling.Infrastructure.Windows.Audio;

/// <summary>
/// 受控 AEC 冒烟信号：由本进程生成并播放低音量短音，不读取用户媒体。
/// 只用于显式启动的硬件验证；不保存输出，也不经过网络。
/// </summary>
public sealed class ControlledReferenceTone : IDisposable
{
    private readonly WasapiPlayer _player;
    private bool _disposed;

    public ControlledReferenceTone(double frequencyHz = 440d, float amplitude = 0.05f)
    {
        _player = new WasapiPlayerBuilder()
            .WithSharedMode()
            .WithLatency(100)
            .Build();
        _player.Init(
            new FiniteToneSampleProvider(
                WebRtcAudioProcessingPipeline.SampleRateHz,
                frequencyHz,
                amplitude,
                TimeSpan.FromSeconds(2))
            .ToWaveProvider());
    }

    public void Play()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _player.Play();
    }

    public void Stop()
    {
        if (!_disposed)
        {
            _player.Stop();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _player.Dispose();
    }

    private sealed class FiniteToneSampleProvider(
        int sampleRateHz,
        double frequencyHz,
        float amplitude,
        TimeSpan duration) : ISampleProvider
    {
        private readonly long _maximumSamples =
            checked((long)Math.Ceiling(sampleRateHz * duration.TotalSeconds));
        private long _generatedSamples;

        public WaveFormat WaveFormat { get; } =
            WaveFormat.CreateIeeeFloatWaveFormat(sampleRateHz, 1);

        public int Read(Span<float> buffer)
        {
            var remaining = _maximumSamples - _generatedSamples;
            var samplesToGenerate = (int)Math.Min(buffer.Length, remaining);
            for (var index = 0; index < samplesToGenerate; index++)
            {
                var sampleIndex = _generatedSamples + index;
                buffer[index] = (float)(
                    Math.Sin(2d * Math.PI * frequencyHz * sampleIndex / sampleRateHz)
                    * amplitude);
            }

            _generatedSamples += samplesToGenerate;
            return samplesToGenerate;
        }
    }
}
