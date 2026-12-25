using Youling.Infrastructure.Windows.Audio;
using Youling.Sense.Tests.Fakes;
using Youling.Sense.Voice;

namespace Youling.Sense.Tests;

public sealed class B5VoiceGateTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task DefaultDisabled_DropsSpeech_WithoutTranscriptionOrUploadPermission()
    {
        var gate = new LocalVoiceGate();

        var decision = await gate.ProcessFrameAsync(SpeechFrame());

        Assert.Equal(VoiceGateMode.Disabled, decision.Mode);
        Assert.False(decision.AllowTranscription);
        Assert.False(decision.AllowCloudTransmission);
        Assert.False(decision.ActivationPresent);
    }

    [Fact]
    public async Task PushToTalk_StartsOnlyAfterLocalVad_AndStopRevokesImmediately()
    {
        var gate = new LocalVoiceGate();
        var activation = gate.OpenPushToTalk();

        var first = await gate.ProcessFrameAsync(SpeechFrame());
        var second = await gate.ProcessFrameAsync(SpeechFrame());
        var active = await gate.ProcessFrameAsync(SpeechFrame());

        Assert.False(first.AllowCloudTransmission);
        Assert.True(second.UtteranceStarted);
        Assert.True(second.AllowTranscription);
        Assert.True(second.AllowCloudTransmission);
        Assert.True(active.AllowTranscription);
        Assert.True(active.AllowCloudTransmission);

        activation.Dispose();
        var afterDispose = await gate.ProcessFrameAsync(SpeechFrame());
        Assert.Equal(VoiceGateMode.Disabled, afterDispose.Mode);
        Assert.False(afterDispose.AllowTranscription);
        Assert.False(afterDispose.AllowCloudTransmission);
    }

    [Fact]
    public async Task LocalVad_EndsUtteranceAfterSilenceHangover()
    {
        var gate = new LocalVoiceGate();
        _ = gate.OpenPushToTalk();
        await gate.ProcessFrameAsync(SpeechFrame());
        var started = await gate.ProcessFrameAsync(SpeechFrame());
        Assert.True(started.UtteranceStarted);

        VoiceGateDecision? ended = null;
        for (var frame = 0; frame < 12; frame++)
        {
            ended = await gate.ProcessFrameAsync(SilenceFrame());
        }

        Assert.NotNull(ended);
        Assert.True(ended.UtteranceEnded);
        Assert.False(ended.AllowTranscription);
        Assert.False(ended.AllowCloudTransmission);
    }

    [Fact]
    public async Task WakeWord_IsPluggable_AndDoesNotGateOnEnergyAlone()
    {
        var wake = new FakeWakeWordDetector();
        var gate = new LocalVoiceGate(wake);
        gate.EnableWakeWord();

        var withoutWake = await gate.ProcessFrameAsync(SpeechFrame());
        Assert.False(withoutWake.ActivationPresent);
        Assert.False(withoutWake.AllowCloudTransmission);

        wake.MatchNext = true;
        await gate.ProcessFrameAsync(SpeechFrame());
        var active = await gate.ProcessFrameAsync(SpeechFrame());
        Assert.True(active.ActivationPresent);
        Assert.True(active.UtteranceStarted);
        Assert.True(active.AllowCloudTransmission);
    }

    [Fact]
    public async Task ContinuousSafety_AllowsLocalVadOnly_NeverDirectCloudUpload_AndExpires()
    {
        var now = Start;
        var gate = new LocalVoiceGate(clock: () => now);
        var activation = gate.EnableContinuousSafety(TimeSpan.FromMinutes(1));

        await gate.ProcessFrameAsync(SpeechFrame());
        var active = await gate.ProcessFrameAsync(SpeechFrame());
        Assert.True(active.AllowTranscription);
        Assert.False(active.AllowCloudTransmission);

        now = now.AddSeconds(61);
        var expired = await gate.ProcessFrameAsync(SpeechFrame());
        Assert.Equal(VoiceGateMode.Disabled, expired.Mode);
        Assert.False(expired.AllowTranscription);
        activation.Dispose();
    }

    [Fact]
    public async Task Runtime_DoesNotCopyFramesWhileDisabled_AndProcessesOnlyWhenExplicit()
    {
        var pipeline = new FakeAudioProcessingPipeline();
        var gate = new LocalVoiceGate();
        await using var runtime = new VoiceGateRuntime(pipeline, gate);
        using var shutdown = new CancellationTokenSource();
        var run = runtime.RunAsync(shutdown.Token);
        var decisions = 0;
        runtime.DecisionAvailable += (_, _) => Interlocked.Increment(ref decisions);

        pipeline.ProcessMicrophone(SpeechFrame());
        await Task.Delay(30);
        Assert.Equal(0, decisions);

        var activation = gate.OpenPushToTalk();
        pipeline.ProcessMicrophone(SpeechFrame());
        pipeline.ProcessMicrophone(SpeechFrame());
        await WaitForAsync(() => Volatile.Read(ref decisions) >= 2);
        activation.Dispose();
        shutdown.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await run);
        Assert.True(Volatile.Read(ref decisions) >= 2);
    }

    [Fact]
    public async Task InterruptionController_CancelsCurrentSpeechOutput_AndOldOutputCannotCancelNew()
    {
        using var controller = new SpeechOutputInterruptionController();
        var first = controller.BeginOutput();
        var firstToken = first.CancellationToken;

        Assert.True(await controller.TryInterruptAsync("user-spoke"));
        Assert.True(firstToken.IsCancellationRequested);
        Assert.False(await controller.TryInterruptAsync("already-stopped"));

        var second = controller.BeginOutput();
        var secondToken = second.CancellationToken;
        first.Dispose();
        Assert.False(secondToken.IsCancellationRequested);
        second.Complete();
        Assert.True(second.IsCompleted);
    }

    private static float[] SpeechFrame() => ToneFrame(0.1f);

    private static float[] SilenceFrame()
    {
        var frame = new float[LocalVoiceGate.RequiredFrameSamples];
        Array.Fill(frame, 0.0001f);
        return frame;
    }

    private static float[] ToneFrame(float amplitude)
    {
        var frame = new float[LocalVoiceGate.RequiredFrameSamples];
        for (var sample = 0; sample < frame.Length; sample++)
        {
            frame[sample] = (float)(
                Math.Sin(2d * Math.PI * 440d * sample / 48_000d) * amplitude);
        }

        return frame;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private sealed class FakeWakeWordDetector : ILocalWakeWordDetector
    {
        public bool MatchNext { get; set; }
        public int Calls { get; private set; }

        public ValueTask<WakeWordMatch> DetectAsync(
            ReadOnlyMemory<float> frame,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            if (!MatchNext)
            {
                return ValueTask.FromResult(new WakeWordMatch(false));
            }

            MatchNext = false;
            return ValueTask.FromResult(
                new WakeWordMatch(
                    Matched: true,
                    WakeWordId: "test-local-wake",
                    Confidence: 0.95d));
        }
    }
}
