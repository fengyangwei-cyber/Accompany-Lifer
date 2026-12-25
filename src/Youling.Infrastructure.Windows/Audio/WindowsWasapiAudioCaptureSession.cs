using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Youling.Infrastructure.Windows.Audio;

internal sealed class WindowsWasapiAudioCaptureSession : IWindowsAudioCaptureSession
{
    private const int OutputSampleRate = 48_000;
    private const int FrameSizeSamples = 480;

    private readonly WasapiRecorder _recorder;
    private readonly BufferedWaveProvider _buffer;
    private readonly SemaphoreSlim _dataSignal = new(0);
    private readonly CancellationTokenSource _pumpCancellation = new();
    private readonly object _lifecycleSync = new();
    private Task? _pumpTask;
    private int _isCapturing;
    private int _isStopping;
    private int _isStarted;
    private long _sequence;
    private bool _disposed;

    public WindowsWasapiAudioCaptureSession(WasapiRecorder recorder)
    {
        _recorder = recorder;
        _buffer = new BufferedWaveProvider(recorder.WaveFormat, TimeSpan.FromMilliseconds(500))
        {
            DiscardOnBufferOverflow = true,
            ReadFully = false
        };
        _recorder.DataAvailable += OnDataAvailable;
        _recorder.RecordingStopped += OnRecordingStopped;
    }

    public bool IsCapturing =>
        Volatile.Read(ref _isCapturing) != 0
        && _recorder.CaptureState is CaptureState.Starting or CaptureState.Capturing;

    public event EventHandler<AudioFrameAvailableEventArgs>? FrameAvailable;

    public ValueTask StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _isStarted, 1) != 0)
        {
            throw new InvalidOperationException("The WASAPI capture session was already started.");
        }

        Interlocked.Exchange(ref _isCapturing, 1);
        try
        {
            _pumpTask = Task.Run(
                () => PumpNormalizedFramesAsync(_pumpCancellation.Token),
                CancellationToken.None);
            _recorder.StartRecording();
            return ValueTask.CompletedTask;
        }
        catch
        {
            Interlocked.Exchange(ref _isCapturing, 0);
            _pumpCancellation.Cancel();
            _dataSignal.Release();
            throw;
        }
    }

    public async ValueTask StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _isStopping, 1) != 0)
        {
            return;
        }

        // 先切断对外帧路径，再停止并释放 recorder；只有底层捕获线程与泵都结束后才返回。
        Interlocked.Exchange(ref _isCapturing, 0);
        _recorder.RecordingStopped -= OnRecordingStopped;
        _recorder.DataAvailable -= OnDataAvailable;
        try
        {
            _recorder.StopRecording();
        }
        catch
        {
            // 设备可能已经被拔出；DisposeAsync 会完成剩余清理。
        }

        await _recorder.DisposeAsync().ConfigureAwait(false);
        _pumpCancellation.Cancel();
        _dataSignal.Release();
        if (_pumpTask is not null)
        {
            try
            {
                await _pumpTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 正常停止路径。
            }
        }

        _buffer.ClearBuffer();
        Interlocked.Exchange(ref _isCapturing, 0);
    }

    private void OnDataAvailable(
        ReadOnlySpan<byte> buffer,
        AudioClientBufferFlags flags,
        long devicePosition,
        long qpcPosition)
    {
        _ = flags;
        _ = devicePosition;
        _ = qpcPosition;
        if (!IsCapturing)
        {
            return;
        }

        _buffer.AddSamples(buffer);
        _dataSignal.Release();
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs eventArgs)
    {
        _ = sender;
        _ = eventArgs;
        Interlocked.Exchange(ref _isCapturing, 0);
        _pumpCancellation.Cancel();
        try
        {
            _dataSignal.Release();
        }
        catch (ObjectDisposedException)
        {
            // 会话正在释放。
        }
    }

    private async Task PumpNormalizedFramesAsync(CancellationToken cancellationToken)
    {
        ISampleProvider samples = _buffer.ToSampleProvider();
        samples = new AverageChannelsSampleProvider(samples);
        var resampler = new WdlResamplingSampleProvider(samples, OutputSampleRate)
        {
            HoldBackOnShortReads = true
        };
        var scratch = new float[FrameSizeSamples];
        var frame = new float[FrameSizeSamples];
        var filled = 0;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var samplesRead = resampler.Read(scratch.AsSpan(0, FrameSizeSamples - filled));
                if (samplesRead == 0)
                {
                    await _dataSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
                    continue;
                }

                scratch.AsSpan(0, samplesRead).CopyTo(frame.AsSpan(filled));
                filled += samplesRead;
                if (filled < FrameSizeSamples)
                {
                    continue;
                }

                var audioFrame = new AudioFrame(
                    frame,
                    Interlocked.Increment(ref _sequence),
                    DateTimeOffset.UtcNow);
                FrameAvailable?.Invoke(this, new AudioFrameAvailableEventArgs(audioFrame));
                filled = 0;
                Array.Clear(frame);
            }
        }
        finally
        {
            Array.Clear(scratch);
            Array.Clear(frame);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _disposed = true;
        _pumpCancellation.Dispose();
        _dataSignal.Dispose();
    }
}
