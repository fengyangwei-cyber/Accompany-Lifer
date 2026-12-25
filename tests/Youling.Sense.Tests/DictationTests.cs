using Youling.Contracts.Capabilities;
using Youling.Infrastructure.Windows.Audio;
using Youling.Infrastructure.Windows.Cloud;
using Youling.Infrastructure.Windows.Ipc;
using Youling.Sense.Capabilities;
using Youling.Sense.Capture;
using Youling.Sense.Tests.Fakes;
using Youling.Sense.Voice;

namespace Youling.Sense.Tests;

public class DictationTests
{
    private sealed class Audio : IAudioProcessingPipeline
    {
        public AudioProcessingStatus Status => throw new NotSupportedException();
        public event EventHandler<ProcessedAudioFrameEventArgs>? FrameProcessed;
        public void BeginMicrophone() { }
        public void EndMicrophone() { }
        public void ProcessReference(ReadOnlyMemory<float> samples) { }
        public void ProcessMicrophone(ReadOnlyMemory<float> samples) =>
            FrameProcessed?.Invoke(this, new(samples));
        public void Dispose() { }
    }

    [Fact]
    public async Task VoiceActivityWaitsForNaturalPauseBeforeFinishing()
    {
        var mic = new FakeCaptureAdapter(CapabilityKind.Microphone);
        await using var leases = new CapabilityLeaseCoordinator([mic], new SystemSenseClock());
        await leases.InitializeAsync();
        using var audio = new Audio();
        var name = CapabilityPipeNames.CreateCurrentUserCapabilityPipe(Guid.NewGuid().ToString("N"));
        var gate = new LocalVoiceGate();
        await using var runtime = new VoiceGateRuntime(audio, gate);
        var server = new DictationServer(leases, audio, gate, name, _ => "完成", runtime);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var running = server.RunAsync(stop.Token);
        var voice = runtime.RunAsync(stop.Token);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var result = DictationClient.ListenAsync(name, Task.Delay(8000), () => ready.SetResult(), stop.Token);
        await ready.Task.WaitAsync(stop.Token);
        var silence = new float[480];
        var speech = Enumerable.Repeat(.25f, 480).ToArray();
        for (var i = 0; i < 200 && !result.IsCompleted; i++)
        {
            audio.ProcessMicrophone(i < 15 || i is > 40 and < 55 ? speech : silence);
            await Task.Delay(3, stop.Token);
            if (i == 38) Assert.True(mic.IsCapturing);
        }
        Assert.Equal("完成", await result);
        Assert.False(mic.IsCapturing);
        stop.Cancel();
        await running;
        try { await voice; } catch (OperationCanceledException) { }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SinglePhraseStopsBeforeRecognitionAndClearsBuffer(bool cancel)
    {
        var mic = new FakeCaptureAdapter(CapabilityKind.Microphone);
        await using var leases = new CapabilityLeaseCoordinator([mic], new SystemSenseClock());
        await leases.InitializeAsync();
        using var audio = new Audio();
        var name = CapabilityPipeNames.CreateCurrentUserCapabilityPipe(Guid.NewGuid().ToString("N"));
        var gate = new LocalVoiceGate();
        ReadOnlyMemory<byte> observed = default;
        var server = new DictationServer(leases, audio, gate, name, pcm =>
        {
            Assert.False(mic.IsCapturing);
            Assert.Equal(0, leases.ActiveLeaseCount);
            Assert.Equal(VoiceGateMode.Disabled, gate.Mode);
            observed = pcm;
            Assert.Contains((byte)63, pcm.ToArray());
            return "今天很开心";
        });
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var running = server.RunAsync(stop.Token);
        using var abort = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transcript = DictationClient.ListenAsync(name, finish.Task, () =>
        {
            Assert.True(mic.IsCapturing);
            Assert.Equal(VoiceGateMode.PushToTalk, gate.Mode);
            audio.ProcessMicrophone(Enumerable.Repeat(0.5f, 9600).ToArray());
            if (cancel) abort.Cancel();
            else finish.SetResult();
        }, abort.Token);
        if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transcript);
        else Assert.Equal("今天很开心", await transcript);
        stop.Cancel();
        await running;
        Assert.Equal(0, leases.ActiveLeaseCount);
        Assert.False(mic.IsCapturing);
        Assert.Equal(cancel, observed.IsEmpty);
        Assert.All(observed.ToArray(), b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task CloudFailureReturnsActionableCode_AfterMicrophoneIsReleased()
    {
        var mic = new FakeCaptureAdapter(CapabilityKind.Microphone);
        await using var leases = new CapabilityLeaseCoordinator([mic], new SystemSenseClock());
        await leases.InitializeAsync();
        using var audio = new Audio();
        var name = CapabilityPipeNames.CreateCurrentUserCapabilityPipe(Guid.NewGuid().ToString("N"));
        var gate = new LocalVoiceGate();
        var server = new DictationServer(leases, audio, gate, name, runtime: null,
            recognizeAsync: (_, _) =>
            {
                Assert.False(mic.IsCapturing);
                Assert.Equal(0, leases.ActiveLeaseCount);
                throw new DeepSeekSpeechException("auth", "bad key");
            });
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var running = server.RunAsync(stop.Token);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transcript = DictationClient.ListenAsync(name, finish.Task, () =>
        {
            audio.ProcessMicrophone(Enumerable.Repeat(0.5f, 9600).ToArray());
            finish.SetResult();
        }, stop.Token);
        var error = await Assert.ThrowsAsync<DictationCloudException>(() => transcript);
        Assert.Equal("auth", error.Code);
        stop.Cancel();
        await running;
        Assert.Equal(0, leases.ActiveLeaseCount);
        Assert.False(mic.IsCapturing);
    }
}
