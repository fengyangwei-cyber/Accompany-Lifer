using System.Text.Json;
using Youling.Contracts.Capabilities;
using Youling.Contracts.Sensing;
using Youling.Infrastructure.Windows.Screen;
using Youling.Infrastructure.Windows.UiAutomation;
using Youling.Sense.Capabilities;
using Youling.Sense.Screen;
using Youling.Sense.Tests.Fakes;

namespace Youling.Sense.Tests;

public sealed class B2WindowEvidenceTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 12, 26, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("keepass", "", "", false, WindowSensitivityReason.PasswordManager)]
    [InlineData("mstsc", "", "", false, WindowSensitivityReason.RemoteSession)]
    [InlineData("zoom", "", "", false, WindowSensitivityReason.MeetingOrScreenSharing)]
    [InlineData("alipay", "", "", false, WindowSensitivityReason.PaymentOrBanking)]
    [InlineData("notes", "", "Payment details", false, WindowSensitivityReason.SensitiveTitleMarker)]
    [InlineData("notes", "", "", true, WindowSensitivityReason.RemoteSession)]
    public void Policy_BlocksSensitiveApplicationsTitlesAndRemoteSessions(
        string process,
        string windowClass,
        string title,
        bool remote,
        WindowSensitivityReason expected)
    {
        var policy = new WindowEvidencePolicy();
        var decision = policy.Evaluate(
            Snapshot(process, windowClass, title, remote));

        Assert.Equal(WindowPolicyDisposition.Block, decision.Disposition);
        Assert.Equal(expected, decision.Reason);
    }

    [Fact]
    public void Policy_ExcludesPetSelf_AndHonorsUserBlacklist()
    {
        var options = new WindowEvidencePolicyOptions
        {
            ExcludedProcessIds = [42],
            ExcludedProcessNames = new HashSet<string>(["youling-pet"]),
            BlockedProcessNames = new HashSet<string>(["secret-app"]),
            BlockedWindowClasses = new HashSet<string>(["SecretClass"])
        };
        var policy = new WindowEvidencePolicy(options);

        var selfById = policy.Evaluate(Snapshot("notes", "", "hello", pid: 42));
        var selfByName = policy.Evaluate(Snapshot("Youling-Pet.exe", "", "hello", pid: 7));
        var blacklistedApp = policy.Evaluate(Snapshot("secret-app", "", "hello", pid: 8));
        var blacklistedClass = policy.Evaluate(
            Snapshot("notes", "SecretClass", "hello", pid: 8));

        Assert.Equal(WindowPolicyDisposition.ExcludePetSelf, selfById.Disposition);
        Assert.Equal(WindowSensitivityReason.PetSelf, selfByName.Reason);
        Assert.Equal(WindowSensitivityReason.UserBlacklist, blacklistedApp.Reason);
        Assert.Equal(WindowSensitivityReason.BlockedWindowClass, blacklistedClass.Reason);
    }

    [Fact]
    public async Task Session_EmitsOnlyStructuredMetadata_NeverWindowTitleBody()
    {
        var provider = new FakeWindowSnapshotProvider
        {
            Snapshot = Snapshot(
                "notepad",
                "Notepad",
                "SECRET TITLE BODY MUST NOT LEAVE",
                pid: 10)
        };
        var clock = new FakeWindowEvidenceClock(Start);
        var factory = new WindowsWindowEvidenceSessionFactory(provider, clock);
        var options = new WindowEvidenceCaptureOptions
        {
            CaptureInterval = TimeSpan.FromMilliseconds(50),
            HeartbeatInterval = TimeSpan.FromMilliseconds(200)
        };
        var session = factory.Create(options);
        var observed = new TaskCompletionSource<WindowActivityObservation>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        session.ObservationAvailable += (_, eventArgs) =>
            observed.TrySetResult(eventArgs.Observation);
        await session.StartAsync(CancellationToken.None);

        var observation = Assert.IsType<WindowActivityObservation>(
            await observed.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        var serialized = JsonSerializer.Serialize(observation);
        await session.StopAsync(CancellationToken.None);

        Assert.Equal("notepad", observation.ProcessName);
        Assert.True(observation.IsForeground);
        Assert.Equal(
            WindowCaptureDisposition.AllowedForFutureCapture,
            observation.CaptureDisposition);
        Assert.DoesNotContain("SECRET TITLE BODY", serialized);
        Assert.Null(typeof(WindowActivityObservation)
            .GetProperty("WindowTitle"));
    }

    [Fact]
    public async Task ScreenLease_StartsMetadataSession_AndRevokeStopsAllFurtherObservations()
    {
        var session = new FakeWindowEvidenceSession();
        var factory = new FakeWindowEvidenceSessionFactory(session);
        var store = new WindowActivityObservationStore();
        var adapter = new WindowsWindowEvidenceCaptureAdapter(factory, store);
        var clock = new ManualClock(Start);
        await using var coordinator = new CapabilityLeaseCoordinator([adapter], clock);
        await coordinator.InitializeAsync();

        Assert.Equal(0, factory.CreateCalls);
        var lease = CreateLease();
        var grant = await coordinator.HandleAsync(CreateGrant(lease));
        Assert.Equal(CapabilityLeaseResult.Accepted, grant.Result);
        Assert.Equal(1, session.StartCalls);
        Assert.True(session.Emit(CreateObservation()));
        Assert.Equal(1, store.PublishedCount);

        var revoke = await coordinator.HandleAsync(CreateRevoke(lease));

        Assert.Equal(CapabilityLeaseResult.Revoked, revoke.Result);
        Assert.Equal(1, session.StopCalls);
        Assert.False(session.IsObserving);
        Assert.False(session.Emit(CreateObservation()));
        Assert.Equal(1, store.PublishedCount);
    }

    [Fact]
    public async Task UiAutomationPasswordField_OverridesAllowedWindowToBlocked()
    {
        var provider = new FakeWindowSnapshotProvider
        {
            Snapshot = Snapshot("browser", "Chrome_WidgetWin_1", "Login", pid: 55)
        };
        var probe = new FakeUiAutomationProbeClient(_ => new UiAutomationProbeResponse(
            UiAutomationProbeProtocol.CurrentVersion,
            Guid.NewGuid(),
            UiAutomationProbeStatus.Ok,
            [],
            ContainsPasswordField: true,
            Truncated: false,
            ErrorCode: null));
        var factory = new WindowsWindowEvidenceSessionFactory(
            provider,
            new FakeWindowEvidenceClock(Start),
            probe);
        var session = factory.Create(new WindowEvidenceCaptureOptions
        {
            CaptureInterval = TimeSpan.FromMilliseconds(50),
            HeartbeatInterval = TimeSpan.FromMilliseconds(200)
        });
        var observed = new TaskCompletionSource<WindowActivityObservation>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        session.ObservationAvailable += (_, eventArgs) =>
            observed.TrySetResult(eventArgs.Observation);
        await session.StartAsync(CancellationToken.None);

        var observation = await observed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await session.StopAsync(CancellationToken.None);

        Assert.Equal(1, probe.Calls);
        Assert.Equal(WindowCaptureDisposition.Blocked, observation.CaptureDisposition);
        Assert.Equal(WindowSensitivityReason.PasswordField, observation.SensitivityReason);
        Assert.Equal(UiAutomationObservationAvailability.Available, observation.UiAutomationAvailability);
        Assert.True(observation.ContainsPasswordField);
    }

    [Fact]
    public async Task UiAutomationTimeout_FailsClosedToBlockedNeutralObservation()
    {
        var provider = new FakeWindowSnapshotProvider
        {
            Snapshot = Snapshot("third-party-control-app", "Custom", "Main", pid: 56)
        };
        var probe = new FakeUiAutomationProbeClient(_ => new UiAutomationProbeResponse(
            UiAutomationProbeProtocol.CurrentVersion,
            Guid.NewGuid(),
            UiAutomationProbeStatus.TimedOut,
            [],
            ContainsPasswordField: true,
            Truncated: false,
            "worker_timeout"));
        var factory = new WindowsWindowEvidenceSessionFactory(
            provider,
            new FakeWindowEvidenceClock(Start),
            probe);
        var session = factory.Create(new WindowEvidenceCaptureOptions
        {
            CaptureInterval = TimeSpan.FromMilliseconds(50),
            HeartbeatInterval = TimeSpan.FromMilliseconds(200)
        });
        var observed = new TaskCompletionSource<WindowActivityObservation>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        session.ObservationAvailable += (_, eventArgs) =>
            observed.TrySetResult(eventArgs.Observation);
        await session.StartAsync(CancellationToken.None);

        var observation = await observed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await session.StopAsync(CancellationToken.None);

        Assert.Equal(WindowCaptureDisposition.Blocked, observation.CaptureDisposition);
        Assert.Equal(
            WindowSensitivityReason.UiAutomationUnavailable,
            observation.SensitivityReason);
        Assert.Equal(
            UiAutomationObservationAvailability.TimedOut,
            observation.UiAutomationAvailability);
        Assert.Null(observation.ContainsPasswordField);
    }

    [Fact]
    public void ObservationStore_ExpiresMetadataWithTtl()
    {
        var store = new WindowActivityObservationStore();
        var observation = CreateObservation();
        store.Publish(observation);

        Assert.True(store.TryGetLatest(Start.AddSeconds(1), out var active));
        Assert.Equal(observation.Sequence, active?.Sequence);
        Assert.False(store.TryGetLatest(Start.AddSeconds(6), out _));
    }

    [Fact]
    public void InputCadence_UsesOnlyLastInputTickChanges_WithoutInputDetails()
    {
        var cadence = new InputCadenceAggregator(TimeSpan.FromSeconds(2));

        cadence.Observe(100);
        cadence.Observe(101);
        cadence.Observe(102);
        cadence.Observe(102);

        Assert.Equal(1d, cadence.ConsumeBurstsPerSecond());
        Assert.Equal(0d, cadence.ConsumeBurstsPerSecond());
        var properties = typeof(WindowActivityObservation)
            .GetProperties()
            .Select(property => property.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("InputBurstsPerSecond", properties);
        Assert.DoesNotContain("Keystrokes", properties);
        Assert.DoesNotContain("MousePath", properties);
        Assert.DoesNotContain("KeyCode", properties);
        Assert.DoesNotContain("Coordinates", properties);
    }

    private static NativeWindowSnapshot Snapshot(
        string processName,
        string windowClass,
        string title,
        bool remote = false,
        int pid = 7) =>
        new(
            WindowHandle: pid,
            pid,
            processName,
            windowClass,
            title,
            IdleDuration: TimeSpan.FromSeconds(3),
            remote);

    private static SensorLease CreateLease() =>
        new(
            Guid.NewGuid(),
            CapabilityKind.ScreenUnderstanding,
            Start,
            Start.AddSeconds(2),
            "b2-window-metadata-test");

    private static CapabilityLeaseGrant CreateGrant(SensorLease lease) =>
        new(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            Start,
            lease);

    private static CapabilityLeaseRevoke CreateRevoke(SensorLease lease) =>
        new(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            Start,
            lease.LeaseId,
            lease.Capability,
            "user-disabled");

    private static WindowActivityObservation CreateObservation() =>
        new(
            Sequence: 1,
            Start,
            "notepad",
            "Notepad",
            IsForeground: true,
            TimeSpan.FromSeconds(1),
            WindowSensitivityReason.None,
            WindowCaptureDisposition.AllowedForFutureCapture,
            Start.AddSeconds(5));
}
