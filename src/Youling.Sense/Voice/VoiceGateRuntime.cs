using System.Buffers;
using System.Threading.Channels;
using Youling.Infrastructure.Windows.Audio;

namespace Youling.Sense.Voice;

/// <summary>
/// 性能边界：默认 VoiceGateMode.Disabled 时回调直接返回，不复制音频帧。
/// 仅显式激活后使用 8 帧有界队列；队列满时丢弃，不落盘、不形成无限缓冲。
/// </summary>
public sealed class VoiceGateRuntime : IAsyncDisposable
{
    private const int BoundedFrameCount = 8;
    private readonly IAudioProcessingPipeline _pipeline;
    private readonly LocalVoiceGate _gate;
    private readonly IInterruptibleSpeechOutput? _speechOutput;
    private readonly Channel<PooledVoiceFrame> _frames =
        Channel.CreateBounded<PooledVoiceFrame>(
            new BoundedChannelOptions(BoundedFrameCount)
            {
                SingleReader = true,
                SingleWriter = true,
                FullMode = BoundedChannelFullMode.Wait
            });
    private int _disposed;

    public VoiceGateRuntime(
        IAudioProcessingPipeline pipeline,
        LocalVoiceGate gate,
        IInterruptibleSpeechOutput? speechOutput = null)
    {
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _gate = gate ?? throw new ArgumentNullException(nameof(gate));
        _speechOutput = speechOutput;
        _pipeline.FrameProcessed += OnFrameProcessed;
    }

    public event EventHandler<VoiceGateDecision>? DecisionAvailable;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await foreach (var pooled in _frames.Reader
                           .ReadAllAsync(cancellationToken)
                           .ConfigureAwait(false))
        {
            try
            {
                var decision = await _gate
                    .ProcessFrameAsync(
                        pooled.Samples.AsMemory(0, LocalVoiceGate.RequiredFrameSamples),
                        cancellationToken)
                    .ConfigureAwait(false);
                if (decision.UtteranceStarted && _speechOutput is not null)
                {
                    _ = await _speechOutput
                        .TryInterruptAsync("local-speech-detected", cancellationToken)
                        .ConfigureAwait(false);
                }

                DecisionAvailable?.Invoke(this, decision);
            }
            finally
            {
                Array.Clear(pooled.Samples);
                ArrayPool<float>.Shared.Return(pooled.Samples);
            }
        }
    }

    private void OnFrameProcessed(object? sender, ProcessedAudioFrameEventArgs eventArgs)
    {
        if (Volatile.Read(ref _disposed) != 0
            || _gate.Mode == VoiceGateMode.Disabled)
        {
            return;
        }

        var buffer = ArrayPool<float>.Shared.Rent(LocalVoiceGate.RequiredFrameSamples);
        if (eventArgs.Samples.Length != LocalVoiceGate.RequiredFrameSamples)
        {
            ArrayPool<float>.Shared.Return(buffer);
            return;
        }

        eventArgs.Samples.Span.CopyTo(buffer);
        if (!_frames.Writer.TryWrite(new PooledVoiceFrame(buffer)))
        {
            Array.Clear(buffer);
            ArrayPool<float>.Shared.Return(buffer);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _pipeline.FrameProcessed -= OnFrameProcessed;
        _frames.Writer.TryComplete();
        while (_frames.Reader.TryRead(out var pending))
        {
            Array.Clear(pending.Samples);
            ArrayPool<float>.Shared.Return(pending.Samples);
        }

        await Task.CompletedTask;
    }

    private sealed record PooledVoiceFrame(float[] Samples);
}
