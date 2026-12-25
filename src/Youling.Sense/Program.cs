using Youling.Contracts.Capabilities;
using Youling.Infrastructure.Windows.Audio;
using Youling.Infrastructure.Windows.Cloud;
using Youling.Infrastructure.Windows.Screen;
using Youling.Infrastructure.Windows.UiAutomation;
using Youling.Sense.Capabilities;
using Youling.Sense.Audio;
using Youling.Sense.Capture;
using Youling.Sense.Ipc;
using Youling.Sense.Screen;
using Youling.Sense.Scene;
using Youling.Sense.Safety;
using Youling.Sense.UiAutomation;
using Youling.Sense.Voice;
using Youling.Infrastructure.Windows.Platform;

if (args is ["--uia-probe-worker"])
{
    var failureCode = 7;
    try
    {
        using var engine = new WindowsUiAutomationProbeEngine();
        failureCode = 8;
        await UiAutomationProbeWorkerHost.RunOnceAsync(
            Console.OpenStandardInput(),
            Console.OpenStandardOutput(),
            engine);
        return 0;
    }
    catch
    {
        // 探针子进程不打印控件结构或底层异常；父进程按超时/不可用中性降级。
        return failureCode;
    }
}

Console.WriteLine("Youling.Sense architecture host");
Console.WriteLine(WindowsPlatformProbe.Describe());
Console.WriteLine("Capture adapters start disabled and require capability leases.");

using var audioPipeline = new WebRtcAudioProcessingPipeline();
var audioSessionFactory = new WindowsAudioCaptureSessionFactory();
var uiAutomationProbeClient = new IsolatedUiAutomationProbeClient(
    UiAutomationWorkerLaunchOptionsFactory.CreateForCurrentEntryProcess());
var windowObservationStore = new WindowActivityObservationStore();
var sceneCorrections = new ManualSceneCorrectionStore();
var sceneEvidenceEngine = new SceneEvidenceEngine(
    [new RuleSceneEvidenceAdapter(), new DisabledLocalOcrSceneAdapter()],
    sceneCorrections);
var sceneEvidenceRuntime = new SceneEvidenceRuntime(
    windowObservationStore,
    sceneEvidenceEngine);
var localVoiceGate = new LocalVoiceGate();
using var cloudSpeech = new DeepSeekSpeechClient();
var speechOutputInterruption = new SpeechOutputInterruptionController();
var offlineSafetyEngine = new OfflineSafetyEngine();
await using var voiceGateRuntime = new VoiceGateRuntime(
    audioPipeline,
    localVoiceGate,
    speechOutputInterruption);
ICaptureAdapter[] captureAdapters =
[
    new WindowsMicrophoneCaptureAdapter(audioSessionFactory, audioPipeline),
    new WindowsSystemAudioCaptureAdapter(audioSessionFactory, audioPipeline),
    new WindowsWindowEvidenceCaptureAdapter(
        new WindowsWindowEvidenceSessionFactory(probeClient: uiAutomationProbeClient),
        windowObservationStore)
];
await using var coordinator = new CapabilityLeaseCoordinator(
    captureAdapters,
    new SystemSenseClock());
await coordinator.InitializeAsync();

if (args is ["--dictation-self-test"])
{
    // 全程使用内存音频，不连接麦克风或扬声器。
    using var synth = new System.Speech.Synthesis.SpeechSynthesizer();
    using var buffer = new MemoryStream();
    synth.SelectVoiceByHints(System.Speech.Synthesis.VoiceGender.NotSet,
        System.Speech.Synthesis.VoiceAge.NotSet, 0, new System.Globalization.CultureInfo("zh-CN"));
    synth.SetOutputToAudioStream(buffer, new System.Speech.AudioFormat.SpeechAudioFormatInfo(
        48000, System.Speech.AudioFormat.AudioBitsPerSample.Sixteen, System.Speech.AudioFormat.AudioChannel.Mono));
    const string phrase = "今天的天气很好";
    synth.Speak(phrase);
    var result = await cloudSpeech.RecognizeAsync(buffer.ToArray(), default);
    var matched = result.TrimEnd('。', '.', '！') == phrase;
    Console.WriteLine($"DeepSeek cloud speech recognition round trip: {matched}.");
    const string wake = "你好小绒";
    using var sample = new MemoryStream();
    synth.SetOutputToAudioStream(sample, new System.Speech.AudioFormat.SpeechAudioFormatInfo(
        48000, System.Speech.AudioFormat.AudioBitsPerSample.Sixteen, System.Speech.AudioFormat.AudioChannel.Mono));
    synth.Speak(wake);
    var wakeText = await cloudSpeech.RecognizeAsync(sample.ToArray(), default);
    var hit = DictationServer.MatchKeyword(wakeText, wake) == wake;
    var rejected = DictationServer.MatchKeyword(result, wake) == "";
    Console.WriteLine($"Keyword matched: {hit} ({wakeText}), unrelated sentence ignored: {rejected}.");
    return matched && hit && rejected ? 0 : 7;
}

if (args is ["--aec-self-test"])
{
    var result = AecReplayDiagnostics.RunSelfTest(audioPipeline);
    Console.WriteLine(
        $"AEC self-test: frames={result.FramesProcessed}; "
        + $"attenuation={result.AttenuationDb:F1} dB; native errors={result.NativeErrors}.");
    return result.NativeErrors == 0 && result.AttenuationDb >= 6d ? 0 : 6;
}

if (args is ["--audio-capture-smoke"])
{
    var result = await AudioLeaseSmokeRunner.RunAsync(coordinator, audioPipeline);
    Console.WriteLine(
        $"Audio capture smoke: near frames={result.Processing.MicrophoneFramesProcessed}; "
        + $"reference frames={result.Processing.ReferenceFramesProcessed}; "
        + $"native errors={result.Processing.NativeErrors}; "
        + $"leases revoked={result.LeasesRevoked}; remaining={result.RemainingActiveLeases}.");
    return result.Processing.NativeErrors == 0
        && result.RemainingActiveLeases == 0
        && result.LeasesRevoked == 2
        && result.Processing.MicrophoneFramesProcessed > 0
        && result.Processing.ReferenceFramesProcessed > 0
            ? 0
            : 6;
}

if (args is ["--audio-process-loopback-smoke"])
{
    var result = await AudioLeaseSmokeRunner.RunAsync(
        coordinator,
        audioPipeline,
        systemAudioScope: new SystemAudioCaptureScope(
            SystemAudioCaptureMode.TargetProcessTree,
            TargetProcessId: (uint)Environment.ProcessId,
            AllowDeviceLoopbackFallback: false));
    Console.WriteLine(
        $"Target-process loopback smoke: near frames={result.Processing.MicrophoneFramesProcessed}; "
        + $"reference frames={result.Processing.ReferenceFramesProcessed}; "
        + $"native errors={result.Processing.NativeErrors}; "
        + $"leases revoked={result.LeasesRevoked}; remaining={result.RemainingActiveLeases}.");
    return result.Processing.NativeErrors == 0
        && result.RemainingActiveLeases == 0
        && result.LeasesRevoked == 2
        && result.Processing.ReferenceFramesProcessed > 0
            ? 0
            : 6;
}

if (args is ["--window-evidence-smoke"])
{
    var result = await WindowEvidenceSmokeRunner.RunAsync(
        coordinator,
        windowObservationStore);
    Console.WriteLine(
        $"Window evidence smoke: observations={result.Observations}; "
        + $"lease revoked={result.LeasesRevoked}; remaining={result.RemainingActiveLeases}.");
    return result.Observations > 0
        && result.LeasesRevoked
        && result.RemainingActiveLeases == 0
            ? 0
            : 6;
}

if (args is ["--scene-evidence-smoke"])
{
    var result = await SceneEvidenceSmokeRunner.RunAsync(
        coordinator,
        windowObservationStore,
        sceneEvidenceEngine);
    Console.WriteLine(
        $"Scene evidence smoke: scene={result.Kind}; confidence={result.Confidence:F2}; "
        + $"manual override={result.IsManualOverride}; ttl valid={result.HasValidTtl}; "
        + $"window observations={result.WindowObservations}.");
    return result.HasValidTtl && result.WindowObservations > 0
        ? 0
        : 6;
}

if (args is ["--voice-gate-smoke"])
{
    var frame = new float[LocalVoiceGate.RequiredFrameSamples];
    for (var sample = 0; sample < frame.Length; sample++)
    {
        frame[sample] = (float)(
            Math.Sin(2d * Math.PI * 440d * sample / 48_000d) * 0.1d);
    }

    var activation = localVoiceGate.OpenPushToTalk();
    _ = await localVoiceGate.ProcessFrameAsync(frame);
    var active = await localVoiceGate.ProcessFrameAsync(frame);
    activation.Dispose();
    var disabled = await localVoiceGate.ProcessFrameAsync(frame);
    Console.WriteLine(
        $"Voice gate smoke: started={active.UtteranceStarted}; "
        + $"local transcription={active.AllowTranscription}; "
        + $"cloud allowed={active.AllowCloudTransmission}; "
        + $"after stop={disabled.Mode}; "
        + $"after stop cloud={disabled.AllowCloudTransmission}.");
    return active.UtteranceStarted
        && active.AllowTranscription
        && active.AllowCloudTransmission
        && disabled.Mode == VoiceGateMode.Disabled
        && !disabled.AllowCloudTransmission
            ? 0
            : 6;
}

if (args is ["--offline-safety-smoke"])
{
    var quoted = offlineSafetyEngine.Evaluate(new(
        RiskTextSource.SystemMedia,
        "我现在想死",
        IsCurrent: true));
    var direct = offlineSafetyEngine.Evaluate(new(
        RiskTextSource.UserDirectSpeech,
        "我现在想死",
        IsCurrent: true));
    Console.WriteLine(
        $"Offline safety smoke: media level={quoted.Level}; direct level={direct.Level}; "
        + $"stop entertainment={direct.StopEntertainment}; "
        + $"help card={direct.ShowHelpCard}; template={direct.TemplateId}.");
    return quoted.Level == SafetyLevel.None
        && direct.Level == SafetyLevel.ImmediateDanger
        && direct.StopEntertainment
        && direct.ShowHelpCard
            ? 0
            : 6;
}

if (args is ["--uia-probe-smoke"])
{
    var result = await UiAutomationProbeSmokeRunner.RunAsync(
        coordinator,
        uiAutomationProbeClient);
    Console.WriteLine(
        $"UI Automation probe smoke: status={result.Response.Status}; "
        + $"controls={result.Response.Controls.Count}; "
        + $"password field={result.Response.ContainsPasswordField}; "
        + $"truncated={result.Response.Truncated}; "
        + $"error={result.Response.ErrorCode ?? "none"}; "
        + $"lease revoked={result.LeaseRevoked}; "
        + $"remaining={result.RemainingActiveLeases}.");
    return result.LeaseRevoked
        && result.RemainingActiveLeases == 0
        && result.Response.Status is UiAutomationProbeStatus.Ok
            or UiAutomationProbeStatus.NoElement
            ? 0
            : 6;
}

if (args is ["--wgc-frame-smoke"])
{
    var gate = WindowsGraphicsCaptureGate.CreateForCurrentSystem(
        new WindowEvidencePolicyOptions
        {
            ExcludedProcessIds = [Environment.ProcessId]
        },
        uiAutomationProbeClient);
    var result = await GraphicsCaptureSmokeRunner.RunAsync(coordinator, gate);
    Console.WriteLine(
        $"WGC frame smoke: status={result.Status}; size={result.Width}x{result.Height}; "
        + $"lease revoked={result.LeaseRevoked}; remaining={result.RemainingActiveLeases}; "
        + $"block={result.BlockReason ?? "none"}.");
    return result.Status == WindowsGraphicsCaptureStatus.Captured
        && result.Width > 0
        && result.Height > 0
        && result.LeaseRevoked
        && result.RemainingActiveLeases == 0
            ? 0
            : 6;
}

if (args is ["--audio-device-check"])
{
    var endpoints = new WindowsAudioDeviceCatalog().GetActiveEndpoints();
    foreach (var endpoint in endpoints.OrderBy(endpoint => endpoint.Direction))
    {
        var defaultMarker = endpoint.IsDefaultCapture || endpoint.IsDefaultRender
            ? " [default]"
            : string.Empty;
        Console.WriteLine(
            $"{endpoint.Direction}: {endpoint.FriendlyName}{defaultMarker}");
    }

    Console.WriteLine($"Active audio endpoints: {endpoints.Count}; no capture handle was opened.");
    return 0;
}

if (args is ["--architecture-check"])
{
    _ = new CapabilityLocalIpcServer(coordinator, new SystemSenseClock());
    Console.WriteLine("Current-user local IPC, lease handling, and expiry supervision are configured.");
    return 0;
}

var pipeServer = new CapabilityLocalIpcServer(coordinator, new SystemSenseClock());
var leaseMonitor = new CapabilityLeaseMonitor(coordinator);
using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    shutdown.Cancel();
};
Console.WriteLine("Sense is resident with capture disabled until a valid short lease is received.");

try
{
    await Task.WhenAll(
        Youling.Infrastructure.Windows.Ipc.DictationClient.Pipe is { } voicePipe
            ? new DictationServer(coordinator, audioPipeline, localVoiceGate, voicePipe,
                runtime: voiceGateRuntime, recognizeAsync: cloudSpeech.RecognizeAsync).RunAsync(shutdown.Token)
            : Task.CompletedTask,
        Youling.Infrastructure.Windows.Ipc.SceneClient.Pipe is { } scenePipe
            ? new SceneServer(coordinator, windowObservationStore, sceneEvidenceEngine,
                WindowsGraphicsCaptureGate.CreateForCurrentSystem(new WindowEvidencePolicyOptions
                {
                    ExcludedProcessIds = [Environment.ProcessId],
                    ExcludedProcessNames = ["Youling.Desktop", "Youling.Guard", "Youling.Gateway"]
                }, uiAutomationProbeClient), scenePipe).RunAsync(shutdown.Token)
            : Task.CompletedTask,
        pipeServer.RunAsync(shutdown.Token),
        leaseMonitor.RunAsync(shutdown.Token),
        sceneEvidenceRuntime.RunAsync(shutdown.Token),
        voiceGateRuntime.RunAsync(shutdown.Token));
}
catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
{
    // 正常退出；不得在日志里输出管道名、用户 SID 或采集内容。
}

return 0;

