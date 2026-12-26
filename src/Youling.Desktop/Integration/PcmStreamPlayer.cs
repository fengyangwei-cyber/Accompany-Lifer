using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Youling.Desktop.Integration;

/// <summary>
/// 接收 DeepSeek WebSocket 返回的 24 kHz 16 位单声道 PCM，并在少量预缓冲后直接播放。
/// </summary>
internal sealed class PcmStreamPlayer : IDisposable
{
    private const int SampleRate = 24_000;
    private const int PrebufferBytes = SampleRate * 2 * 280 / 1_000;
    private const int LowWaterBytes = SampleRate * 2 * 45 / 1_000;
    private const int RestartBytes = SampleRate * 2 * 180 / 1_000;
    private readonly BufferedWaveProvider _input;
    private readonly WasapiPlayer _output;
    private readonly Action? _started;
    private readonly object _sync = new();
    private readonly CancellationTokenSource _guardStop = new();
    private bool _startRequested;
    private byte? _oddByte;
    private bool _playing;
    private bool _rebuffering;
    private bool _ending;
    private bool _disposed;

    public bool HasStarted => _playing;
    public int RebufferCount { get; private set; }

    public PcmStreamPlayer(int volumePercent, Action? started = null,
        bool deferStart = false)
    {
        _started = started;
        _startRequested = !deferStart;
        _input = new BufferedWaveProvider(new WaveFormat(SampleRate, 16, 1), TimeSpan.FromSeconds(30))
        {
            DiscardOnBufferOverflow = false,
            ReadFully = true
        };
        _output = new WasapiPlayerBuilder()
            .WithSharedMode()
            .WithLatency(70)
            .Build();
        _output.Volume = (float)(Math.Clamp(volumePercent, 0, 100) / 100d);
        _output.Init(_input);
        _ = Task.Run(() => GuardBufferAsync(_guardStop.Token));
    }

    public async Task WaitForSpaceAsync(int count, CancellationToken token)
    {
        while (_input.BufferedBytes + count + 2 > SampleRate * 2 * 28)
            await Task.Delay(35, token);
    }

    public void AddPcm(byte[] data)
    {
        lock (_sync)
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
        }
        TryStart();
    }

    public void Start()
    {
        _startRequested = true;
        TryStart();
    }

    public async Task CompleteAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (_sync)
        {
            if (!_playing && _input.BufferedBytes == 0) throw new System.IO.IOException("未返回音频。");
            _startRequested = true;
            _ending = true;
        }
        TryStart(final: true);
        while (_input.BufferedBytes > 0) await Task.Delay(25, token);
        if (_playing)
            await Task.Delay(190, token);
    }

    private void TryStart(bool final = false)
    {
        var startedNow = false;
        lock (_sync)
        {
            if (_disposed || !_startRequested) return;
            if (!_playing)
            {
                if (!final && _input.BufferedBytes < PrebufferBytes) return;
                _output.Play();
                _playing = true;
                startedNow = true;
            }
            else if (_rebuffering && (_ending || _input.BufferedBytes >= RestartBytes))
            {
                _output.Play();
                _rebuffering = false;
            }
        }
        if (startedNow) _started?.Invoke();
    }

    private async Task GuardBufferAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(15, token);
                lock (_sync)
                {
                    if (_disposed || !_playing || _ending) continue;
                    var buffered = _input.BufferedBytes;
                    if (!_rebuffering && buffered <= LowWaterBytes)
                    {
                        // 在缓存读空、WASAPI 开始填零之前暂停播放器。
                        _output.Pause();
                        _rebuffering = true;
                        RebufferCount++;
                    }
                    else if (_rebuffering && buffered >= RestartBytes)
                    {
                        _output.Play();
                        _rebuffering = false;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException
            or InvalidOperationException or ObjectDisposedException
            or System.Runtime.InteropServices.COMException)
        {
            // 停止朗读时跟播放器一同退出。
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            try { _guardStop.Cancel(); } catch (ObjectDisposedException) { }
            try { _output.Stop(); } catch (Exception ex) when (ex is InvalidOperationException
                or System.Runtime.InteropServices.COMException) { }
            try { _output.Dispose(); } catch (Exception ex) when (ex is InvalidOperationException
                or System.Runtime.InteropServices.COMException) { }
            _input.ClearBuffer();
        }
        _guardStop.Dispose();
    }
}
