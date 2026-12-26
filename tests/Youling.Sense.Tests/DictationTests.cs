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
    [Fact]
    public async Task ChineseDesktopSpeechCanWakeThroughTheActualPipeWhenInstalled()
    {
        var zh = System.Globalization.CultureInfo.GetCultureInfo("zh-CN");
        if (!System.Speech.Recognition.SpeechRecognitionEngine.InstalledRecognizers().Any(r => r.Culture.Equals(zh)))
            return;
        using var synth = new System.Speech.Synthesis.SpeechSynthesizer();
        var voice = synth.GetInstalledVoices(zh).FirstOrDefault(v => v.Enabled);
        if (voice == null) return;
        synth.SelectVoice(voice.VoiceInfo.Name);
        using var audio = new Audio();
        var mic = new FakeCaptureAdapter(CapabilityKind.Microphone);
        await using var leases = new CapabilityLeaseCoordinator([mic], new SystemSenseClock());
        await leases.InitializeAsync();
        var name = CapabilityPipeNames.CreateCurrentUserCapabilityPipe(Guid.NewGuid().ToString("N"));
        var server = new DictationServer(leases, audio, new LocalVoiceGate(), name,
            recognizeAsync: (_, _) => throw new Exception("Standby called ASR."),
            recognizePartialAsync: (_, _) => throw new Exception("Standby sent captions."));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var running = server.RunAsync(stop.Token);
        try
        {
            foreach (var phrase in new[] { "今天吃什么", "再买基金", "在吗鲸鲸" })
            {
                using var pcm = new MemoryStream();
                synth.SetOutputToAudioStream(pcm, new System.Speech.AudioFormat.SpeechAudioFormatInfo(48000,
                    System.Speech.AudioFormat.AudioBitsPerSample.Sixteen, System.Speech.AudioFormat.AudioChannel.Mono));
                synth.Speak(phrase);
                synth.SetOutputToNull();
                var samples = new float[pcm.Length / 2 + 48000];
                for (var i = 0; i < pcm.Length / 2; i++)
                    samples[i] = BitConverter.ToInt16(pcm.GetBuffer(), i * 2) / 32768f;
                var result = await DictationClient.ListenAsync(name, Task.Delay(Timeout.Infinite, stop.Token), () =>
                {
                    var silence = new float[480];
                    for (var i = 0; i < 500; i++) audio.ProcessMicrophone(silence);
                    for (var i = 0; i + 480 <= samples.Length; i += 480)
                        audio.ProcessMicrophone(samples.AsMemory(i, 480));
                }, stop.Token, DictationClient.OfflinePhrase);
                Assert.Equal(phrase == DictationClient.OfflinePhrase ? phrase : "", result);
                Assert.False(mic.IsCapturing);
            }
        }
        finally { stop.Cancel(); await running; }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OfflineWakeNeverRunsCloudCaptionsOrTranscription(bool match)
    {
        var mic = new FakeCaptureAdapter(CapabilityKind.Microphone);
        var screen = new FakeCaptureAdapter(CapabilityKind.ScreenUnderstanding);
        await using var leases = new CapabilityLeaseCoordinator([mic, screen], new SystemSenseClock());
        await leases.InitializeAsync();
        using var audio = new Audio();
        var name = CapabilityPipeNames.CreateCurrentUserCapabilityPipe(Guid.NewGuid().ToString("N"));
        var gate = new LocalVoiceGate();
        var cloudCalls = 0;
        byte[]? retained = null;
        var server = new DictationServer(leases, audio, gate, name,
            recognizeAsync: (_, _) => { Interlocked.Increment(ref cloudCalls); return Task.FromResult("unexpected"); },
            recognizePartialAsync: (_, _) => { Interlocked.Increment(ref cloudCalls); return Task.FromResult("partial"); },
            partialInitialDelay: TimeSpan.FromMilliseconds(20),
            offlineMatch: (pcm, length) =>
            {
                Assert.False(mic.IsCapturing);
                Assert.Equal(VoiceGateMode.Disabled, gate.Mode);
                Assert.InRange(length, 9600, 200000);
                retained = pcm;
                return match;
            });
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = server.RunAsync(stop.Token);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transcript = DictationClient.ListenAsync(name, Task.Delay(Timeout.Infinite, stop.Token),
            () => ready.SetResult(), stop.Token, DictationClient.OfflinePhrase);
        await ready.Task.WaitAsync(stop.Token);
        var now = DateTimeOffset.UtcNow;
        var lease = new SensorLease(Guid.NewGuid(), CapabilityKind.ScreenUnderstanding, now,
            now.AddSeconds(5), "screen-during-wake");
        var grant = await leases.HandleAsync(new CapabilityLeaseGrant(1, Guid.NewGuid(), now, lease), stop.Token);
        Assert.Equal(CapabilityLeaseResult.Accepted, grant.Result);
        Assert.True(mic.IsCapturing && screen.IsCapturing);
        var silence = new float[480];
        for (var i = 0; i < 600; i++) audio.ProcessMicrophone(silence);
        audio.ProcessMicrophone(Enumerable.Repeat(0.25f, 14400).ToArray());
        await Task.Delay(150, stop.Token);
        for (var i = 0; i < 90; i++) audio.ProcessMicrophone(silence);
        Assert.Equal(match ? DictationClient.OfflinePhrase : "", await transcript);
        Assert.True(screen.IsCapturing);
        await leases.HandleAsync(new CapabilityLeaseRevoke(1, Guid.NewGuid(), DateTimeOffset.UtcNow,
            lease.LeaseId, lease.Capability, "screen-ended"), stop.Token);
        stop.Cancel();
        await running;
        Assert.Equal(0, cloudCalls);
        Assert.NotNull(retained);
        Assert.False(retained.AsSpan().ContainsAnyExcept((byte)0));
        Assert.Equal(0, leases.ActiveLeaseCount);
    }

    [Fact]
    public async Task CancellingOfflineWakeReleasesMicrophoneWithoutRecognizing()
    {
        var mic = new FakeCaptureAdapter(CapabilityKind.Microphone);
        await using var leases = new CapabilityLeaseCoordinator([mic], new SystemSenseClock());
        await leases.InitializeAsync();
        using var audio = new Audio();
        var name = CapabilityPipeNames.CreateCurrentUserCapabilityPipe(Guid.NewGuid().ToString("N"));
        var server = new DictationServer(leases, audio, new LocalVoiceGate(), name,
            offlineMatch: (_, _) => throw new Exception("Cancelled audio must be discarded."));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        using var abort = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var running = server.RunAsync(stop.Token);
        var result = DictationClient.ListenAsync(name, Task.Delay(Timeout.Infinite, abort.Token), () =>
        {
            Assert.True(mic.IsCapturing);
            audio.ProcessMicrophone(Enumerable.Repeat(0.25f, 14400).ToArray());
            abort.Cancel();
        }, abort.Token, DictationClient.OfflinePhrase);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result);
        for (var i = 0; i < 100 && mic.IsCapturing; i++) await Task.Delay(10);
        Assert.False(mic.IsCapturing);
        stop.Cancel();
        await running;
    }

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
    public void QuietVoicedFramesStartAndNaturalPauseFinishesDictation()
    {
        var policy = new DictationCapturePolicy();
        var quiet = SineAmplitude(0.0002f);
        var softVoice = SineAmplitude(0.005f);
        for (var i = 0; i < 20; i++) policy.Observe(quiet);
        Assert.False(policy.SpeechStarted);

        policy.Observe(softVoice);
        Assert.False(policy.SpeechStarted);
        for (var i = 0; i < 5; i++) policy.Observe(softVoice);
        Assert.True(policy.SpeechStarted);
        for (var i = 0; i < 80; i++) policy.Observe(quiet);
        Assert.False(policy.SpeechEnded);
        for (var i = 0; i < 5; i++) policy.Observe(quiet);

        Assert.True(policy.SpeechEnded);
        Assert.True(policy.HasUsableSpeech);
        Assert.False(policy.InitialSilenceExpired);
    }

    [Fact]
    public void ShortClickAndContinuousSilenceDoNotBecomeSpeech()
    {
        var policy = new DictationCapturePolicy();
        policy.Observe(SineAmplitude(0.2f));
        for (var i = 0; i < 348; i++) policy.Observe(new float[480]);

        Assert.False(policy.SpeechStarted);
        Assert.False(policy.HasUsableSpeech);
        Assert.False(policy.InitialSilenceExpired);
        policy.Observe(new float[480]);
        Assert.True(policy.InitialSilenceExpired);
    }

    [Fact]
    public async Task SilentDictationReturnsWithoutCallingCloud()
    {
        var mic = new FakeCaptureAdapter(CapabilityKind.Microphone);
        await using var leases = new CapabilityLeaseCoordinator([mic], new SystemSenseClock());
        await leases.InitializeAsync();
        using var audio = new Audio();
        var name = CapabilityPipeNames.CreateCurrentUserCapabilityPipe(Guid.NewGuid().ToString("N"));
        var gate = new LocalVoiceGate();
        var cloudCalls = 0;
        var server = new DictationServer(leases, audio, gate, name,
            recognizeAsync: (_, _) =>
            {
                cloudCalls++;
                return Task.FromResult("不应调用");
            });
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var running = server.RunAsync(stop.Token);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transcript = DictationClient.ListenAsync(name, finish.Task, () =>
        {
            for (var i = 0; i < 360; i++) audio.ProcessMicrophone(new float[480]);
        }, stop.Token);

        Assert.Equal("", await transcript);
        Assert.Equal(0, cloudCalls);
        Assert.False(mic.IsCapturing);
        stop.Cancel();
        await running;
        Assert.Equal(0, leases.ActiveLeaseCount);
    }

    [Fact]
    public async Task SoftSpeechIsUploadedWithoutWaitingForTheWakeGate()
    {
        var mic = new FakeCaptureAdapter(CapabilityKind.Microphone);
        await using var leases = new CapabilityLeaseCoordinator([mic], new SystemSenseClock());
        await leases.InitializeAsync();
        using var audio = new Audio();
        var name = CapabilityPipeNames.CreateCurrentUserCapabilityPipe(Guid.NewGuid().ToString("N"));
        var gate = new LocalVoiceGate();
        var cloudCalls = 0;
        var server = new DictationServer(leases, audio, gate, name,
            recognizeAsync: (_, _) =>
            {
                cloudCalls++;
                return Task.FromResult("轻声也听清了");
            });
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var running = server.RunAsync(stop.Token);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transcript = DictationClient.ListenAsync(name, finish.Task, () =>
        {
            var voice = SineAmplitude(0.005f);
            for (var i = 0; i < 20; i++) audio.ProcessMicrophone(voice);
            for (var i = 0; i < 90; i++) audio.ProcessMicrophone(new float[480]);
        }, stop.Token);

        Assert.Equal("轻声也听清了", await transcript);
        Assert.Equal(1, cloudCalls);
        Assert.False(mic.IsCapturing);
        stop.Cancel();
        await running;
        Assert.Equal(0, leases.ActiveLeaseCount);
    }

    [Fact]
    public async Task SpeechShowsPartialCaptionsBeforeTheFinalTranscript()
    {
        var mic = new FakeCaptureAdapter(CapabilityKind.Microphone);
        await using var leases = new CapabilityLeaseCoordinator([mic], new SystemSenseClock());
        await leases.InitializeAsync();
        using var audio = new Audio();
        var name = CapabilityPipeNames.CreateCurrentUserCapabilityPipe(Guid.NewGuid().ToString("N"));
        var gate = new LocalVoiceGate();
        var partialCalls = 0;
        var fullCalls = 0;
        var server = new DictationServer(leases, audio, gate, name,
            recognizeAsync: (_, _) =>
            {
                fullCalls++;
                return Task.FromResult("你好鲸鲸，今天过得怎么样？");
            },
            recognizePartialAsync: (_, cancellation) =>
            {
                cancellation.ThrowIfCancellationRequested();
                return Task.FromResult(Interlocked.Increment(ref partialCalls) == 1
                    ? "你好" : "你好鲸鲸");
            },
            partialInitialDelay: TimeSpan.FromMilliseconds(15),
            partialInterval: TimeSpan.FromMilliseconds(20));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = server.RunAsync(stop.Token);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var partials = new List<string>();
        var transcript = DictationClient.ListenAsync(name, finish.Task, () =>
        {
            _ = Task.Run(async () =>
            {
                var voice = SineAmplitude(.2f);
                for (var i = 0; i < 70; i++)
                {
                    audio.ProcessMicrophone(voice);
                    await Task.Delay(5);
                }
                finish.SetResult();
            });
        }, stop.Token, progress: text =>
        {
            lock (partials) partials.Add(text);
        });

        Assert.Equal("你好鲸鲸，今天过得怎么样？", await transcript);
        lock (partials)
        {
            Assert.True(partials.Count >= 2, "说话过程中没有持续刷新临时转写结果");
            Assert.Contains("你好", partials);
            Assert.Contains("你好鲸鲸", partials);
            Assert.Equal(partials.Count, partials.Distinct().Count());
        }
        Assert.Equal(1, fullCalls);
        Assert.True(partialCalls >= 2);
        Assert.False(mic.IsCapturing);
        stop.Cancel();
        await running;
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
        var server = new DictationServer(leases, audio, gate, name, _ => "完成");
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
        var server = new DictationServer(leases, audio, gate, name,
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

    private static float[] SineAmplitude(float amplitude) =>
        Enumerable.Range(0, 480)
            .Select(sample => (float)(Math.Sin(2d * Math.PI * 220d * sample / 48_000d) * amplitude))
            .ToArray();
}
