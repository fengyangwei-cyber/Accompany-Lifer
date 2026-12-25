using Youling.Contracts.Capabilities;
using Youling.Guard.Ipc;
using Youling.Infrastructure.Windows.Ipc;
using Youling.Sense.Capabilities;
using Youling.Sense.Ipc;
using Youling.Sense.Tests.Fakes;

namespace Youling.Sense.Tests;

public sealed class CapabilityLocalIpcTests
{
    [Fact]
    public async Task DesktopStatusQueryReadsSenseWithoutStartingCapture()
    {
        var mic = new FakeCaptureAdapter(CapabilityKind.Microphone);
        var clock = new ManualClock(Start);
        await using var coordinator = new CapabilityLeaseCoordinator([mic], clock);
        await coordinator.InitializeAsync();
        var pipe = CapabilityPipeNames.CreateCurrentUserCapabilityPipe($"desktop-{Guid.NewGuid():N}");
        var server = new CapabilityLocalIpcServer(coordinator, clock, pipe, TimeSpan.FromSeconds(2));
        using var stop = new CancellationTokenSource();
        var running = server.RunAsync(stop.Token);
        try
        {
            var snapshots = await SenseStatusClient.QueryAsync(pipe);
            Assert.NotNull(snapshots);
            var snapshot = Assert.Single(snapshots);
            Assert.Equal(CapabilityKind.Microphone, snapshot.Capability);
            Assert.False(snapshot.IsEnabled);
            Assert.False(mic.IsCapturing);
            var lease = new SensorLease(Guid.NewGuid(), CapabilityKind.Microphone,
                clock.UtcNow, clock.UtcNow.AddSeconds(4), "test-only");
            await coordinator.HandleAsync(new CapabilityLeaseGrant(1, Guid.NewGuid(), clock.UtcNow, lease));
            Assert.True(mic.IsCapturing);
            Assert.True(await SenseStatusClient.StopAsync(CapabilityKind.Microphone, pipe));
            Assert.False(mic.IsCapturing);
            Assert.True(await SenseStatusClient.StopAsync(CapabilityKind.Microphone, pipe));
        }
        finally
        {
            stop.Cancel();
            await running;
        }
    }

    private static readonly DateTimeOffset Start =
        new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CurrentUserPipe_GrantsHeartbeatsAndRevokesThroughRealNamedPipe()
    {
        var screen = new FakeCaptureAdapter(CapabilityKind.ScreenUnderstanding);
        var clock = new ManualClock(Start);
        await using var coordinator = new CapabilityLeaseCoordinator([screen], clock);
        await coordinator.InitializeAsync();
        var pipeName = CapabilityPipeNames.CreateCurrentUserCapabilityPipe($"b1-{Guid.NewGuid():N}");
        var server = new CapabilityLocalIpcServer(
            coordinator,
            clock,
            pipeName,
            TimeSpan.FromSeconds(2));
        using var stop = new CancellationTokenSource();
        var serverTask = server.RunAsync(stop.Token);

        await using (var client = await CapabilityPipeClient.ConnectAsync(
                         pipeName,
                         TimeSpan.FromSeconds(3)))
        {
            var lease = CreateLease(clock.UtcNow);
            var grant = CreateGrant(lease);
            await client.SendAsync(grant);
            var accepted = await ReadUntilAsync<CapabilityLeaseAcknowledgement>(
                client,
                acknowledgement => acknowledgement.CommandMessageId == grant.MessageId);
            Assert.Equal(CapabilityLeaseResult.Accepted, accepted.Result);
            Assert.True(screen.IsCapturing);

            var health = new SenseHealthProbe(
                CapabilityProtocol.CurrentVersion,
                Guid.NewGuid(),
                clock.UtcNow);
            await client.SendAsync(health);
            var healthAck = await ReadUntilAsync<SenseHealthAcknowledgement>(
                client,
                acknowledgement => acknowledgement.CommandMessageId == health.MessageId);
            Assert.Equal(SenseHealthState.Ready, healthAck.State);

            var revoke = CreateRevoke(lease);
            await client.SendAsync(revoke);
            var revoked = await ReadUntilAsync<CapabilityLeaseAcknowledgement>(
                client,
                acknowledgement => acknowledgement.CommandMessageId == revoke.MessageId);
            Assert.Equal(CapabilityLeaseResult.Revoked, revoked.Result);
            Assert.False(screen.IsCapturing);

            var stateQuery = new CapabilityStateQuery(
                CapabilityProtocol.CurrentVersion,
                Guid.NewGuid(),
                clock.UtcNow);
            await client.SendAsync(stateQuery);
            var stateResult = await ReadUntilAsync<CapabilityStateQueryResult>(
                client,
                candidate => candidate.CommandMessageId == stateQuery.MessageId);
            var screenState = Assert.Single(stateResult.Snapshots);
            Assert.False(screenState.IsEnabled);
            Assert.Equal("lease-revoked", screenState.Reason);
        }

        stop.Cancel();
        await serverTask;
    }

    [Fact]
    public async Task VersionMismatch_IsRejectedWithProtocolAcknowledgement()
    {
        var clock = new ManualClock(Start);
        await using var coordinator = new CapabilityLeaseCoordinator([], clock);
        await coordinator.InitializeAsync();
        var pipeName = CapabilityPipeNames.CreateCurrentUserCapabilityPipe($"b1-{Guid.NewGuid():N}");
        var server = new CapabilityLocalIpcServer(coordinator, clock, pipeName);
        using var stop = new CancellationTokenSource();
        var serverTask = server.RunAsync(stop.Token);

        await using (var client = await CapabilityPipeClient.ConnectAsync(
                         pipeName,
                         TimeSpan.FromSeconds(3)))
        {
            var messageId = Guid.NewGuid();
            await client.SendAsync(
                new HostHeartbeat(999, messageId, DateTimeOffset.UtcNow));
            var acknowledgement = await ReadUntilAsync<CapabilityLeaseAcknowledgement>(
                client,
                candidate => candidate.CommandMessageId == messageId);
            Assert.Equal(CapabilityLeaseResult.RejectedUnsupportedVersion, acknowledgement.Result);
        }

        stop.Cancel();
        await serverTask;
    }

    [Fact]
    public async Task StalledCaptureStart_TimesOutOnlyThatConnection_AndServerAcceptsNextClient()
    {
        var screen = new FakeCaptureAdapter(CapabilityKind.ScreenUnderstanding)
        {
            BlockStartUntilCancelled = true
        };
        var clock = new ManualClock(Start);
        await using var coordinator = new CapabilityLeaseCoordinator([screen], clock);
        await coordinator.InitializeAsync();
        var pipeName = CapabilityPipeNames.CreateCurrentUserCapabilityPipe($"b1-{Guid.NewGuid():N}");
        var server = new CapabilityLocalIpcServer(
            coordinator,
            clock,
            pipeName,
            TimeSpan.FromMilliseconds(100));
        using var stop = new CancellationTokenSource();
        var serverTask = server.RunAsync(stop.Token);

        await using (var stalledClient = await CapabilityPipeClient.ConnectAsync(
                         pipeName,
                         TimeSpan.FromSeconds(3)))
        {
            await stalledClient.SendAsync(CreateGrant(CreateLease(clock.UtcNow)));
            using var responseTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            Assert.Null(await stalledClient.ReadAsync(responseTimeout.Token));
        }

        await using (var healthyClient = await CapabilityPipeClient.ConnectAsync(
                         pipeName,
                         TimeSpan.FromSeconds(3)))
        {
            var health = new SenseHealthProbe(
                CapabilityProtocol.CurrentVersion,
                Guid.NewGuid(),
                clock.UtcNow);
            await healthyClient.SendAsync(health);
            var acknowledgement = await ReadUntilAsync<SenseHealthAcknowledgement>(
                healthyClient,
                candidate => candidate.CommandMessageId == health.MessageId);
            Assert.Equal(SenseHealthState.Ready, acknowledgement.State);
        }

        Assert.False(screen.IsCapturing);
        Assert.Equal(0, coordinator.ActiveLeaseCount);
        stop.Cancel();
        await serverTask;
    }

    [Fact]
    public async Task GuardEmergencyStop_StopsLease_AndLatchesUntilSenseRestart()
    {
        var microphone = new FakeCaptureAdapter(CapabilityKind.Microphone);
        var clock = new ManualClock(Start);
        await using var coordinator = new CapabilityLeaseCoordinator([microphone], clock);
        await coordinator.InitializeAsync();
        var pipeName = CapabilityPipeNames.CreateCurrentUserCapabilityPipe($"b1-{Guid.NewGuid():N}");
        var server = new CapabilityLocalIpcServer(
            coordinator,
            clock,
            pipeName,
            TimeSpan.FromSeconds(2));
        using var stop = new CancellationTokenSource();
        var serverTask = server.RunAsync(stop.Token);
        var firstLease = CreateLease(clock.UtcNow, CapabilityKind.Microphone);

        await using (var control = await CapabilityPipeClient.ConnectAsync(
                         pipeName,
                         TimeSpan.FromSeconds(3)))
        {
            var firstGrant = CreateGrant(firstLease);
            await control.SendAsync(firstGrant);
            var accepted = await ReadUntilAsync<CapabilityLeaseAcknowledgement>(
                control,
                acknowledgement => acknowledgement.CommandMessageId == firstGrant.MessageId);
            Assert.Equal(CapabilityLeaseResult.Accepted, accepted.Result);
        }

        var emergency = await new GuardSenseClient(
            pipeName,
            TimeSpan.FromSeconds(3)).RequestEmergencyStopAsync();

        Assert.NotNull(emergency);
        Assert.Equal(CapabilityEmergencyStopResult.Stopped, emergency.Result);
        Assert.Equal(1, emergency.LeasesStopped);
        Assert.False(emergency.IsCaptureStillActive);
        Assert.False(microphone.IsCapturing);
        Assert.True(coordinator.IsEmergencyStopped);

        await using (var control = await CapabilityPipeClient.ConnectAsync(
                         pipeName,
                         TimeSpan.FromSeconds(3)))
        {
            var secondLease = CreateLease(clock.UtcNow, CapabilityKind.Microphone);
            var secondGrant = CreateGrant(secondLease);
            await control.SendAsync(secondGrant);
            var rejected = await ReadUntilAsync<CapabilityLeaseAcknowledgement>(
                control,
                acknowledgement => acknowledgement.CommandMessageId == secondGrant.MessageId);
            Assert.Equal(CapabilityLeaseResult.RejectedEmergencyStop, rejected.Result);
            Assert.False(microphone.IsCapturing);
        }

        Assert.True(await new GuardSenseClient(
            pipeName,
            TimeSpan.FromSeconds(3)).IsHealthyAsync());
        stop.Cancel();
        await serverTask;
    }

    [Fact]
    public async Task EmergencyStop_ReportsStillActiveHandle_WhenAdapterCannotStop()
    {
        var screen = new FakeCaptureAdapter(CapabilityKind.ScreenUnderstanding);
        var clock = new ManualClock(Start);
        await using var coordinator = new CapabilityLeaseCoordinator([screen], clock);
        await coordinator.InitializeAsync();
        var lease = CreateLease(clock.UtcNow);
        await coordinator.HandleAsync(CreateGrant(lease));
        screen.FailStop = true;

        var acknowledgement = await coordinator.EmergencyStopAsync(
            new CapabilityEmergencyStopRequest(
                CapabilityProtocol.CurrentVersion,
                Guid.NewGuid(),
                clock.UtcNow,
                "test"));

        Assert.Equal(CapabilityEmergencyStopResult.CaptureStopFailed, acknowledgement.Result);
        Assert.True(acknowledgement.IsCaptureStillActive);
        Assert.True(screen.IsCapturing);
        Assert.True(coordinator.IsEmergencyStopped);

        screen.FailStop = false;
        Assert.Equal(1, await coordinator.ExpireLeasesAsync());
        Assert.False(screen.IsCapturing);
    }

    private static async ValueTask<TMessage> ReadUntilAsync<TMessage>(
        CapabilityPipeClient client,
        Func<TMessage, bool> predicate,
        CancellationToken cancellationToken = default)
        where TMessage : CapabilityProtocolMessage
    {
        using var timeout =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        while (!timeout.IsCancellationRequested)
        {
            var message = await client.ReadAsync(timeout.Token);
            if (message is TMessage typed && predicate(typed))
            {
                return typed;
            }
        }

        throw new TimeoutException("Expected capability protocol response was not received.");
    }

    private static SensorLease CreateLease(
        DateTimeOffset now,
        CapabilityKind capability = CapabilityKind.ScreenUnderstanding) =>
        new(
            Guid.NewGuid(),
            capability,
            now,
            now.AddSeconds(2),
            "b1-local-ipc-test");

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
            "b1-test-revoke");
}
