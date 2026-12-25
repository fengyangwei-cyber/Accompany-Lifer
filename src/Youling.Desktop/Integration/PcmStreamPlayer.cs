using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Youling.Desktop.Integration;

/// <summary>
/// 接收 DeepSeek WebSocket 返回的 24 kHz 16 位单声道 PCM，并在少量预缓冲后直接播放。
/// </summary>
internal sealed class PcmStreamPlayer : IDisposable
{
    private const int SampleRate = 24_000;
    private const int PrebufferBytes = SampleRate * 2 * 180 / 1_000;
    private readonly BufferedWaveProvider _input;
    private readonly WasapiPlayer _output;
    private readonly bool _pitchAdjusted;
    private readonly Action? _started;
    private bool _startRequested;
    private byte? _oddByte;
    private bool _playing;
    private bool _disposed;

    public bool HasStarted => _playing;

    public PcmStreamPlayer(NeuralVoiceProfile profile, int volumePercent, Action? started = null,
        bool deferStart = false)
    {
        _pitchAdjusted = Math.Abs(profile.PitchFactor - 1f) >= .001f;
        _started = started;
        _startRequested = !deferStart;
        _input = new BufferedWaveProvider(new WaveFormat(SampleRate, 16, 1), TimeSpan.FromSeconds(30))
        {
            DiscardOnBufferOverflow = true,
            ReadFully = true
        };
        ISampleProvider samples = _input.ToSampleProvider();
        if (_pitchAdjusted)
            samples = new SmbPitchShiftingSampleProvider(samples) { PitchFactor = profile.PitchFactor };
        IWaveProvider provider = _pitchAdjusted ? new SampleToWaveProvider16(samples) : _input;
        _output = new WasapiPlayerBuilder()
            .WithSharedMode()
            .WithLatency(70)
            .Build();
        _output.Volume = (float)(Math.Clamp(volumePercent, 0, 100) / 100d);
        _output.Init(provider);
    }

    public void AddPcm(byte[] data)
    {
        if (_disposed || data.Length == 0) return;
        var offset = 0;
        if (_oddByte is { } first)
        {
            var pair = new[] { first, data[0] };
            _input.AddSamples(pair, 0, 2);
            _oddByte = null;
            offset = 1;
        }
        var evenLength = (data.Length - offset) / 2 * 2;
        if (evenLength > 0) _input.AddSamples(data, offset, evenLength);
        if (offset + evenLength < data.Length) _oddByte = data[^1];
        TryStart();
    }

    public void Start()
    {
        _startRequested = true;
        TryStart();
    }

    public async Task CompleteAsync(CancellationToken token)
    {
        TryStart();
        while (!token.IsCancellationRequested && _input.BufferedBytes > 0) await Task.Delay(25, token);
        if (_playing)
            await Task.Delay(_pitchAdjusted ? 300 : 190, token);
    }

    private void TryStart()
    {
        if (!_startRequested || _playing || _input.BufferedBytes < PrebufferBytes) return;
        _playing = true;
        _output.Play();
        _started?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _output.Stop(); } catch (Exception ex) when (ex is InvalidOperationException
            or System.Runtime.InteropServices.COMException) { }
        try { _output.Dispose(); } catch (Exception ex) when (ex is InvalidOperationException
            or System.Runtime.InteropServices.COMException) { }
        _input.ClearBuffer();
    }
}
