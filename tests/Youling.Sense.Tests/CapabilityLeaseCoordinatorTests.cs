using Youling.Contracts.Capabilities;
using Youling.Sense.Capabilities;
using Youling.Sense.Tests.Fakes;

namespace Youling.Sense.Tests;

public sealed class CapabilityLeaseCoordinatorTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task DefaultStart_NeverStartsCapture_AndPublishesActualDisabledState()
    {
        var screen = CreateAdapter(CapabilityKind.ScreenUnderstanding);
        var microphone = CreateAdapter(CapabilityKind.Microphone);
        var clock = new ManualClock(Start);
        await using var coordinator = CreateCoordinator(clock, screen, microphone);

        await coordinator.InitializeAsync();

        Assert.False(screen.IsCapturing);
        Assert.False(microphone.IsCapturing);
        Assert.Equal(0, screen.StartAttempts);
        Assert.Equal(0, microphone.StartAttempts);
        Assert.False(screen.EmitProbe());
        Assert.Equal(0, coordinator.ForwardedProbeCount);

        var first = await coordinator.StateChanges.ReadAsync();
        var second = await coordinator.StateChanges.ReadAsync();
        Assert.All(new[] { first, second }, state =>
        {
            Assert.False(state.Snapshot.IsEnabled);
            Assert.Equal("default-disabled", state.Snapshot.Reason);
        });
    }

    [Fact]
    public async Task Grant_StartsOnlyRequestedCapability_AndDuplicateIsIdempotent()
    {
        var screen = CreateAdapter(CapabilityKind.ScreenUnderstanding);
        var microphone = CreateAdapter(CapabilityKind.Microphone);
        var clock = new ManualClock(Start);
        await using var coordinator = CreateCoordinator(clock, screen, microphone);
        await coordinator.InitializeAsync();
        var lease = CreateLease(CapabilityKind.ScreenUnderstanding, clock.UtcNow);
        var grant = CreateGrant(lease);

        var accepted = await coordinator.HandleAsync(grant);

        Assert.Equal(CapabilityLeaseResult.Accepted, accepted.Result);
        Assert.True(screen.IsCapturing);
        Assert.Equal(1, screen.StartAttempts);
        Assert.False(microphone.IsCapturing);
        Assert.Equal(0, microphone.StartAttempts);
        Assert.True(screen.EmitProbe());
        Assert.Equal(1, coordinator.ForwardedProbeCount);

        var duplicate = await coordinator.HandleAsync(grant);
        Assert.Equal(CapabilityLeaseResult.AlreadyAccepted, duplicate.Result);
        Assert.Equal(1, screen.StartAttempts);
    }

    [Fact]
    public async Task Revoke_StopsBeforeAcknowledgement_BlocksEvents_AndRetiresLeaseId()
    {
        var screen = CreateAdapter(CapabilityKind.ScreenUnderstanding);
        var clock = new ManualClock(Start);
        await using var coordinator = CreateCoordinator(clock, screen);
        await coordinator.InitializeAsync();
        var lease = CreateLease(CapabilityKind.ScreenUnderstanding, clock.UtcNow);
        await coordinator.HandleAsync(CreateGrant(lease));
        Assert.True(screen.EmitProbe());
        var forwardedBeforeRevoke = coordinator.ForwardedProbeCount;

        var ack = await coordinator.HandleAsync(CreateRevoke(lease));

        Assert.Equal(CapabilityLeaseResult.Revoked, ack.Result);
        Assert.False(screen.IsCapturing);
        Assert.Equal(0, coordinator.ActiveLeaseCount);
        Assert.False(screen.EmitProbe());
        Assert.Equal(forwardedBeforeRevoke, coordinator.ForwardedProbeCount);
        Assert.False(coordinator.GetSnapshot(lease.Capability).IsEnabled);
        Assert.Equal("lease-revoked", coordinator.GetSnapshot(lease.Capability).Reason);

        var reused = await coordinator.HandleAsync(CreateGrant(lease));
        Assert.Equal(CapabilityLeaseResult.RejectedLeaseRetired, reused.Result);
        Assert.False(screen.IsCapturing);
        Assert.Equal(1, screen.StartAttempts);

        var replacement = CreateLease(CapabilityKind.ScreenUnderstanding, clock.UtcNow);
        var replacementAck = await coordinator.HandleAsync(CreateGrant(replacement));
        Assert.Equal(CapabilityLeaseResult.Accepted, replacementAck.Result);
        Assert.Equal(2, screen.StartAttempts);
    }

    [Fact]
    public async Task Expiry_StopsCapture_AndLateRenewalCannotRestartIt()
    {
        var microphone = CreateAdapter(CapabilityKind.Microphone);
        var clock = new ManualClock(Start);
        await using var coordinator = CreateCoordinator(clock, microphone);
        await coordinator.InitializeAsync();
        var lease = CreateLease(
            CapabilityKind.Microphone,
            clock.UtcNow,
            TimeSpan.FromSeconds(2));
        await coordinator.HandleAsync(CreateGrant(lease));
        clock.Advance(TimeSpan.FromSeconds(3));

        var stopped = await coordinator.ExpireLeasesAsync();

        Assert.Equal(1, stopped);
        Assert.False(microphone.IsCapturing);
        Assert.False(microphone.EmitProbe());
        Assert.Equal(0, coordinator.ActiveLeaseCount);

        var lateRenewal = await coordinator.HandleAsync(
            CreateRenewal(lease, clock.UtcNow.AddSeconds(2)));
        Assert.Equal(CapabilityLeaseResult.RejectedLeaseRetired, lateRenewal.Result);
        Assert.False(microphone.IsCapturing);
        Assert.Equal(1, microphone.StartAttempts);
    }

    [Fact]
    public async Task HostHeartbeat_DoesNotExtendLease()
    {
        var systemAudio = CreateAdapter(CapabilityKind.SystemAudio);
        var clock = new ManualClock(Start);
        await using var coordinator = CreateCoordinator(clock, systemAudio);
        await coordinator.InitializeAsync();
        var lease = CreateLease(
            CapabilityKind.SystemAudio,
            clock.UtcNow,
            TimeSpan.FromSeconds(2));
        await coordinator.HandleAsync(CreateGrant(lease));
        clock.Advance(TimeSpan.FromSeconds(1));

        var heartbeat = await coordinator.HandleAsync(
            new HostHeartbeat(
                CapabilityProtocol.CurrentVersion,
                Guid.NewGuid(),
                clock.UtcNow));

        Assert.Equal(CapabilityLeaseResult.Accepted, heartbeat.Result);
        Assert.Equal(clock.UtcNow, coordinator.LastHostHeartbeatAt);
        clock.Advance(TimeSpan.FromSeconds(1.1));
        Assert.Equal(1, await coordinator.ExpireLeasesAsync());
        Assert.False(systemAudio.IsCapturing);
    }

    [Fact]
    public async Task Renewal_ExtendsExactLease_WithoutRestartingCapture()
    {
        var ui = CreateAdapter(CapabilityKind.UiAutomation);
        var clock = new ManualClock(Start);
        await using var coordinator = CreateCoordinator(clock, ui);
        await coordinator.InitializeAsync();
        var lease = CreateLease(
            CapabilityKind.UiAutomation,
            clock.UtcNow,
            TimeSpan.FromSeconds(2));
        await coordinator.HandleAsync(CreateGrant(lease));
        clock.Advance(TimeSpan.FromSeconds(1));

        var renewed = await coordinator.HandleAsync(
            CreateRenewal(lease, clock.UtcNow.AddSeconds(3)));

        Assert.Equal(CapabilityLeaseResult.Accepted, renewed.Result);
        Assert.Equal(clock.UtcNow.AddSeconds(3), renewed.EffectiveExpiresAt);
        Assert.True(ui.IsCapturing);
        Assert.Equal(1, ui.StartAttempts);

        clock.Advance(TimeSpan.FromSeconds(2.5));
        Assert.Equal(0, await coordinator.ExpireLeasesAsync());
        Assert.True(ui.IsCapturing);
        clock.Advance(TimeSpan.FromSeconds(0.6));
        Assert.Equal(1, await coordinator.ExpireLeasesAsync());
        Assert.False(ui.IsCapturing);
    }

    [Fact]
    public async Task Renewal_RejectsMismatchAndOverlongExpiration()
    {
        var screen = CreateAdapter(CapabilityKind.ScreenUnderstanding);
        var clock = new ManualClock(Start);
        await using var coordinator = CreateCoordinator(clock, screen);
        await coordinator.InitializeAsync();
        var lease = CreateLease(
            CapabilityKind.ScreenUnderstanding,
            clock.UtcNow,
            TimeSpan.FromSeconds(2));
        await coordinator.HandleAsync(CreateGrant(lease));

        var mismatch = await coordinator.HandleAsync(
            new CapabilityLeaseRenewal(
                CapabilityProtocol.CurrentVersion,
                Guid.NewGuid(),
                clock.UtcNow,
                Guid.NewGuid(),
                lease.Capability,
                clock.UtcNow.AddSeconds(2)));
        var overlong = await coordinator.HandleAsync(
            CreateRenewal(lease, clock.UtcNow.AddSeconds(6)));

        Assert.Equal(CapabilityLeaseResult.RejectedLeaseMismatch, mismatch.Result);
        Assert.Equal(CapabilityLeaseResult.RejectedLeaseTooLong, overlong.Result);
        Assert.True(screen.IsCapturing);
        Assert.Equal(1, screen.StartAttempts);
    }

    [Fact]
    public async Task Replacement_StopsOldHandleBeforeStartingNewLease()
    {
        var screen = CreateAdapter(CapabilityKind.ScreenUnderstanding);
        var clock = new ManualClock(Start);
        await using var coordinator = CreateCoordinator(clock, screen);
        await coordinator.InitializeAsync();
        var first = CreateLease(CapabilityKind.ScreenUnderstanding, clock.UtcNow);
        var second = CreateLease(CapabilityKind.ScreenUnderstanding, clock.UtcNow);

        await coordinator.HandleAsync(CreateGrant(first));
        var replacement = await coordinator.HandleAsync(CreateGrant(second));

        Assert.Equal(CapabilityLeaseResult.Accepted, replacement.Result);
        Assert.True(screen.IsCapturing);
        Assert.Equal(2, screen.StartAttempts);
        Assert.Equal(2, screen.StopAttempts);
        Assert.Equal(1, coordinator.ActiveLeaseCount);
        var oldRenewal = await coordinator.HandleAsync(
            CreateRenewal(first, clock.UtcNow.AddSeconds(2)));
        Assert.Equal(CapabilityLeaseResult.RejectedLeaseMismatch, oldRenewal.Result);
    }

    [Fact]
    public async Task FailedStop_IsReportedAsActiveState_AndCanBeRetried()
    {
        var microphone = CreateAdapter(CapabilityKind.Microphone);
        var clock = new ManualClock(Start);
        await using var coordinator = CreateCoordinator(clock, microphone);
        await coordinator.InitializeAsync();
        var lease = CreateLease(CapabilityKind.Microphone, clock.UtcNow);
        await coordinator.HandleAsync(CreateGrant(lease));
        microphone.FailStop = true;

        var failed = await coordinator.HandleAsync(CreateRevoke(lease));

        Assert.Equal(CapabilityLeaseResult.RejectedCaptureStopFailed, failed.Result);
        Assert.True(microphone.IsCapturing);
        Assert.Equal(1, coordinator.ActiveLeaseCount);
        Assert.True(coordinator.GetSnapshot(lease.Capability).IsEnabled);
        Assert.Equal("capture-stop-failed", coordinator.GetSnapshot(lease.Capability).Reason);

        microphone.FailStop = false;
        var retried = await coordinator.HandleAsync(CreateRevoke(lease));
        Assert.Equal(CapabilityLeaseResult.Revoked, retried.Result);
        Assert.False(microphone.IsCapturing);
    }

    [Fact]
    public async Task InvalidVersionAndOverlongLease_AreRejectedBeforeCaptureStarts()
    {
        var systemAudio = CreateAdapter(CapabilityKind.SystemAudio);
        var clock = new ManualClock(Start);
        await using var coordinator = CreateCoordinator(clock, systemAudio);
        await coordinator.InitializeAsync();
        var lease = CreateLease(
            CapabilityKind.SystemAudio,
            clock.UtcNow,
            TimeSpan.FromSeconds(10));

        var invalidVersion = await coordinator.HandleAsync(
            new CapabilityLeaseGrant(999, Guid.NewGuid(), clock.UtcNow, lease));
        var overlong = await coordinator.HandleAsync(CreateGrant(lease));

        Assert.Equal(CapabilityLeaseResult.RejectedUnsupportedVersion, invalidVersion.Result);
        Assert.Equal(CapabilityLeaseResult.RejectedLeaseTooLong, overlong.Result);
        Assert.False(systemAudio.IsCapturing);
        Assert.Equal(0, systemAudio.StartAttempts);
    }

    [Fact]
    public async Task FailedStart_DoesNotLeaveAnUnaccountedActiveLease()
    {
        var screen = CreateAdapter(CapabilityKind.ScreenUnderstanding);
        screen.FailStart = true;
        var clock = new ManualClock(Start);
        await using var coordinator = CreateCoordinator(clock, screen);
        await coordinator.InitializeAsync();
        var lease = CreateLease(CapabilityKind.ScreenUnderstanding, clock.UtcNow);

        var ack = await coordinator.HandleAsync(CreateGrant(lease));

        Assert.Equal(CapabilityLeaseResult.RejectedCaptureStartFailed, ack.Result);
        Assert.False(screen.IsCapturing);
        Assert.Equal(0, coordinator.ActiveLeaseCount);
        Assert.Equal("capture-start-failed", coordinator.GetSnapshot(lease.Capability).Reason);
    }

    private static CapabilityLeaseCoordinator CreateCoordinator(
        ManualClock clock,
        params FakeCaptureAdapter[] adapters) =>
        new(adapters, clock);

    private static FakeCaptureAdapter CreateAdapter(CapabilityKind capability) =>
        new(capability);

    private static SensorLease CreateLease(
        CapabilityKind capability,
        DateTimeOffset now,
        TimeSpan? duration = null)
    {
        var expiry = now + (duration ?? TimeSpan.FromSeconds(2));
        return new SensorLease(
            Guid.NewGuid(),
            capability,
            now,
            expiry,
            "b0-deterministic-test");
    }

    private static CapabilityLeaseGrant CreateGrant(SensorLease lease)
    {
        var grant = new CapabilityLeaseGrant(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            lease.GrantedAt,
            lease);
        return lease.Capability == CapabilityKind.SystemAudio
            ? grant with
            {
                SystemAudioScope = new SystemAudioCaptureScope(
                    SystemAudioCaptureMode.DeviceLoopback,
                    TargetProcessId: null,
                    AllowDeviceLoopbackFallback: false)
            }
            : grant;
    }

    private static CapabilityLeaseRenewal CreateRenewal(
        SensorLease lease,
        DateTimeOffset expiresAt) =>
        new(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            lease.GrantedAt,
            lease.LeaseId,
            lease.Capability,
            expiresAt);

    private static CapabilityLeaseRevoke CreateRevoke(SensorLease lease) =>
        new(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            lease.GrantedAt,
            lease.LeaseId,
            lease.Capability,
            "user-disabled");
}
