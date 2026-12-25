using NAudio.Wave;

namespace Youling.Infrastructure.Windows.Audio;

/// <summary>
/// 将任意声道数按算术平均混合为单声道，保持源的采样率。
/// </summary>
internal sealed class AverageChannelsSampleProvider(ISampleProvider source) : ISampleProvider
{
    private readonly ISampleProvider _source = source;
    private readonly int _channels = source.WaveFormat.Channels;
    private float[] _sourceBuffer = [];

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(
        source.WaveFormat.SampleRate,
        1);

    public int Read(Span<float> buffer)
    {
        if (_channels == 1)
        {
            return _source.Read(buffer);
        }

        var sampleFrames = buffer.Length;
        var requiredSamples = checked(sampleFrames * _channels);
        if (_sourceBuffer.Length < requiredSamples)
        {
            _sourceBuffer = new float[requiredSamples];
        }

        var samplesRead = _source.Read(_sourceBuffer.AsSpan(0, requiredSamples));
        var framesRead = samplesRead / _channels;
        for (var frame = 0; frame < framesRead; frame++)
        {
            var sum = 0f;
            var offset = frame * _channels;
            for (var channel = 0; channel < _channels; channel++)
            {
                sum += _sourceBuffer[offset + channel];
            }

            buffer[frame] = sum / _channels;
        }

        Array.Clear(_sourceBuffer, 0, Math.Min(_sourceBuffer.Length, samplesRead));
        return framesRead;
    }
}
