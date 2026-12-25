using Youling.Contracts.Capabilities;
using Youling.Infrastructure.Windows.Audio;
using Youling.Sense.Audio;
using Youling.Sense.Capabilities;
using Youling.Sense.Tests.Fakes;

namespace Youling.Sense.Tests;

public sealed class B3AudioCaptureTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SystemAudioFactory_UsesTargetProcess_OrExplicitlyAuthorizedFallback()
    {
        var targetBackend = new FakeWindowsAudioBackend();
        var targetFactory = new WindowsAudioCaptureSessionFactory(targetBackend);
        var targetScope = new SystemAudioCaptureScope(
            SystemAudioCaptureMode.TargetProcessTree,
            TargetProcessId: 4321,
            AllowDeviceLoopbackFallback: false);

        var targetSession = await targetFactory.CreateSystemAudioAsync(
            targetScope,
            CancellationToken.None);

        Assert.Same(targetBackend.ProcessSession, targetSession);
        Assert.Equal([4321u], targetBackend.RequestedProcessIds);
        Assert.Equal(0, targetBackend.DeviceCalls);

        var fallbackBackend = new FakeWindowsAudioBackend { FailProcessLoopback = true };
        var fallbackFactory = new WindowsAudioCaptureSessionFactory(fallbackBackend);
        var fallbackScope = targetScope with { AllowDeviceLoopbackFallback = true };
        var fallbackSession = await fallbackFactory.CreateSystemAudioAsync(
            fallbackScope,
            CancellationToken.None);

        Assert.Same(fallbackBackend.DeviceSession, fallbackSession);
        Assert.Equal(1, fallbackBackend.ProcessCalls);
        Assert.Equal(1, fallbackBackend.DeviceCalls);
    }

    [Fact]
    public async Task SystemAudioFactory_DoesNotFallBackWithoutExplicitPermission()
    {
        var backend = new FakeWindowsAudioBackend { FailProcessLoopback = true };
        var factory = new WindowsAudioCaptureSessionFactory(backend);
        var scope = new SystemAudioCaptureScope(
            SystemAudioCaptureMode.TargetProcessTree,
            TargetProcessId: 4321,
            AllowDeviceLoopbackFallback: false);

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await factory.CreateSystemAudioAsync(scope, CancellationToken.None));

        Assert.Equal(1, backend.ProcessCalls);
        Assert.Equal(0, backend.DeviceCalls);
    }

    [Fact]
    public async Task DeviceLoopbackScope_DoesNotTryTargetProcessCapture()
    {
        var backend = new FakeWindowsAudioBackend();
        var factory = new WindowsAudioCaptureSessionFactory(backend);
        var scope = new SystemAudioCaptureScope(
            SystemAudioCaptureMode.DeviceLoopback,
            TargetProcessId: null,
            AllowDeviceLoopbackFallback: false);

        var session = await factory.CreateSystemAudioAsync(scope, CancellationToken.None);

        Assert.Same(backend.DeviceSession, session);
        Assert.Equal(0, backend.ProcessCalls);
        Assert.Equal(1, backend.DeviceCalls);
    }

    [Fact]
    public async Task MicrophoneLease_OpensAndClosesHandle_AndDropsFramesAfterRevoke()
    {
        var backend = new FakeWindowsAudioBackend();
        var factory = new WindowsAudioCaptureSessionFactory(backend);
        var pipeline = new FakeAudioProcessingPipeline();
        var microphone = new WindowsMicrophoneCaptureAdapter(factory, pipeline);
        var clock = new ManualClock(Start);
        await using var coordinator = new CapabilityLeaseCoordinator([microphone], clock);
        await coordinator.InitializeAsync();

        Assert.Equal(0, backend.MicrophoneCalls);
        Assert.Equal(0, backend.MicrophoneSession.StartCalls);

        var lease = CreateLease(CapabilityKind.Microphone);
        var grant = CreateGrant(lease);
        var accepted = await coordinator.HandleAsync(grant);
        Assert.Equal(CapabilityLeaseResult.Accepted, accepted.Result);
        Assert.Equal(1, backend.MicrophoneCalls);
        Assert.Equal(1, backend.MicrophoneSession.StartCalls);
        Assert.True(pipeline.IsMicrophoneActive);
        Assert.True(backend.MicrophoneSession.EmitFrame(new float[480]));
        Assert.Equal(1, pipeline.MicrophoneFrames);

        var revoked = await coordinator.HandleAsync(CreateRevoke(lease));

        Assert.Equal(CapabilityLeaseResult.Revoked, revoked.Result);
        Assert.Equal(1, backend.MicrophoneSession.StopCalls);
        Assert.Equal(1, backend.MicrophoneSession.DisposeCalls);
        Assert.False(backend.MicrophoneSession.IsCapturing);
        Assert.False(pipeline.IsMicrophoneActive);
        Assert.False(backend.MicrophoneSession.EmitFrame(new float[480]));
        Assert.Equal(1, pipeline.MicrophoneFrames);
    }

    [Fact]
    public async Task SystemAudioLease_PassesStructuredScope_AndFeedsReferenceOnly()
    {
        var backend = new FakeWindowsAudioBackend();
        var factory = new WindowsAudioCaptureSessionFactory(backend);
        var pipeline = new FakeAudioProcessingPipeline();
        var systemAudio = new WindowsSystemAudioCaptureAdapter(factory, pipeline);
        var clock = new ManualClock(Start);
        await using var coordinator = new CapabilityLeaseCoordinator([systemAudio], clock);
        await coordinator.InitializeAsync();
        var scope = new SystemAudioCaptureScope(
            SystemAudioCaptureMode.TargetProcessTree,
            TargetProcessId: 2468,
            AllowDeviceLoopbackFallback: true);
        var lease = CreateLease(CapabilityKind.SystemAudio);
        var grant = CreateGrant(lease) with { SystemAudioScope = scope };

        var accepted = await coordinator.HandleAsync(grant);

        Assert.Equal(CapabilityLeaseResult.Accepted, accepted.Result);
        Assert.Equal([2468u], backend.RequestedProcessIds);
        Assert.True(backend.ProcessSession.EmitFrame(new float[480]));
        Assert.Equal(1, pipeline.ReferenceFrames);
        Assert.Equal(0, pipeline.MicrophoneFrames);

        await coordinator.HandleAsync(CreateRevoke(lease));
        Assert.Equal(1, backend.ProcessSession.StopCalls);
    }

    [Fact]
    public async Task SystemAudioLease_RejectsMissingOrAmbiguousScopeBeforeOpeningDevices()
    {
        var backend = new FakeWindowsAudioBackend();
        var factory = new WindowsAudioCaptureSessionFactory(backend);
        var pipeline = new FakeAudioProcessingPipeline();
        var systemAudio = new WindowsSystemAudioCaptureAdapter(factory, pipeline);
        var clock = new ManualClock(Start);
        await using var coordinator = new CapabilityLeaseCoordinator([systemAudio], clock);
        await coordinator.InitializeAsync();
        var lease = CreateLease(CapabilityKind.SystemAudio);

        var missing = await coordinator.HandleAsync(CreateGrant(lease));
        var ambiguous = await coordinator.HandleAsync(
            CreateGrant(CreateLease(CapabilityKind.SystemAudio)) with
            {
                SystemAudioScope = new SystemAudioCaptureScope(
                    SystemAudioCaptureMode.DeviceLoopback,
                    TargetProcessId: 99,
                    AllowDeviceLoopbackFallback: false)
            });

        Assert.Equal(CapabilityLeaseResult.RejectedInvalidMessage, missing.Result);
        Assert.Equal(CapabilityLeaseResult.RejectedInvalidMessage, ambiguous.Result);
        Assert.Equal(0, backend.ProcessCalls);
        Assert.Equal(0, backend.DeviceCalls);
    }

    [Fact]
    public void WebRtcPipeline_ProcessesNativeNearAndExplicitReverseStreams()
    {
        using var pipeline = new WebRtcAudioProcessingPipeline();
        var processedFrames = 0;
        pipeline.FrameProcessed += (_, eventArgs) =>
        {
            Assert.Equal(WebRtcAudioProcessingPipeline.FrameSizeSamples, eventArgs.Samples.Length);
            processedFrames++;
        };
        pipeline.BeginMicrophone();
        var reference = CreateToneFrame(440);
        var near = CreateToneFrame(220);

        for (var frame = 0; frame < 100; frame++)
        {
            pipeline.ProcessReference(reference);
            pipeline.ProcessMicrophone(near);
        }

        var status = pipeline.Status;
        Assert.True(status.IsMicrophoneProcessingActive);
        Assert.True(status.EchoCancellationEnabled);
        Assert.True(status.NoiseSuppressionEnabled);
        Assert.True(status.AutomaticGainControlEnabled);
        Assert.Equal(100, status.MicrophoneFramesProcessed);
        Assert.Equal(100, status.ReferenceFramesProcessed);
        Assert.Equal(0, status.NativeErrors);
        Assert.Equal(100, processedFrames);

        pipeline.EndMicrophone();
        Assert.False(pipeline.Status.IsMicrophoneProcessingActive);
    }

    [Fact]
    public void WebRtcPipeline_SuppressesDeterministicSyntheticEcho()
    {
        using var pipeline = new WebRtcAudioProcessingPipeline();
        var result = AecReplayDiagnostics.RunSelfTest(pipeline);

        Assert.Equal(500, result.FramesProcessed);
        Assert.Equal(0, result.NativeErrors);
        Assert.True(result.AttenuationDb >= 6d, result.ToString());
    }

    private static SensorLease CreateLease(CapabilityKind capability)
    {
        var now = Start;
        return new SensorLease(
            Guid.NewGuid(),
            capability,
            now,
            now.AddSeconds(2),
            "b3-audio-test");
    }

    private static CapabilityLeaseGrant CreateGrant(SensorLease lease) =>
        new(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            lease.GrantedAt,
            lease);

    private static CapabilityLeaseRevoke CreateRevoke(SensorLease lease) =>
        new(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            lease.GrantedAt,
            lease.LeaseId,
            lease.Capability,
            "b3-test-revoke");

    private static float[] CreateToneFrame(double frequency)
    {
        var frame = new float[WebRtcAudioProcessingPipeline.FrameSizeSamples];
        for (var sample = 0; sample < frame.Length; sample++)
        {
            frame[sample] = (float)(
                Math.Sin(2 * Math.PI * frequency * sample / 48_000d) * 0.1d);
        }

        return frame;
    }

}
