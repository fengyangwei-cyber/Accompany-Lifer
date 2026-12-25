using Youling.Contracts.Sensing;
using Youling.Infrastructure.Windows.Screen;
using Youling.Infrastructure.Windows.UiAutomation;
using Youling.Sense.Tests.Fakes;

namespace Youling.Sense.Tests;

public sealed class B2GraphicsCaptureTests
{
    [Fact]
    public async Task Gate_RequiresAllowedPolicyAndSuccessfulUiaWithoutPassword()
    {
        var provider = new FakeWindowSnapshotProvider
        {
            Snapshot = Snapshot("notepad", "Notepad", "Document", pid: 10)
        };
        var probe = new FakeUiAutomationProbeClient(_ => ProbeResponse(
            UiAutomationProbeStatus.Ok,
            containsPassword: false));
        var gate = new WindowsGraphicsCaptureGate(
            provider,
            new WindowEvidencePolicy(),
            probe);

        var authorization = await gate.AuthorizeForegroundAsync();

        Assert.True(authorization.IsAllowed);
        Assert.Equal(new nint(10), authorization.WindowHandle);
        Assert.Equal(WindowCaptureDisposition.AllowedForFutureCapture, authorization.Disposition);
        Assert.Equal(1, probe.Calls);
    }

    [Fact]
    public async Task Gate_FailsClosedForPasswordTimeoutAndPolicyBlock()
    {
        var allowedByPolicy = Snapshot("browser", "Chrome", "Login", pid: 11);
        var passwordGate = new WindowsGraphicsCaptureGate(
            new FakeWindowSnapshotProvider { Snapshot = allowedByPolicy },
            new WindowEvidencePolicy(),
            new FakeUiAutomationProbeClient(_ => ProbeResponse(
                UiAutomationProbeStatus.Ok,
                containsPassword: true)));
        var timeoutGate = new WindowsGraphicsCaptureGate(
            new FakeWindowSnapshotProvider { Snapshot = allowedByPolicy },
            new WindowEvidencePolicy(),
            new FakeUiAutomationProbeClient(_ => ProbeResponse(
                UiAutomationProbeStatus.TimedOut,
                containsPassword: true)));
        var blockedProbe = new FakeUiAutomationProbeClient(
            _ => throw new InvalidOperationException("Blocked window must not invoke UIA."));
        var policyBlockedGate = new WindowsGraphicsCaptureGate(
            new FakeWindowSnapshotProvider
            {
                Snapshot = Snapshot("zoom", "Zoom", "Meeting", pid: 12)
            },
            new WindowEvidencePolicy(),
            blockedProbe);

        var password = await passwordGate.AuthorizeForegroundAsync();
        var timeout = await timeoutGate.AuthorizeForegroundAsync();
        var policyBlocked = await policyBlockedGate.AuthorizeForegroundAsync();

        Assert.False(password.IsAllowed);
        Assert.Equal(WindowSensitivityReason.PasswordField, password.SensitivityReason);
        Assert.False(timeout.IsAllowed);
        Assert.Equal(
            WindowSensitivityReason.UiAutomationUnavailable,
            timeout.SensitivityReason);
        Assert.False(policyBlocked.IsAllowed);
        Assert.Equal(
            WindowSensitivityReason.MeetingOrScreenSharing,
            policyBlocked.SensitivityReason);
        Assert.Equal(0, blockedProbe.Calls);
    }

    [Fact]
    public async Task Gate_DoesNotExposeHandleForPetSelf()
    {
        var probe = new FakeUiAutomationProbeClient(
            _ => throw new InvalidOperationException("Pet self must not invoke UIA."));
        var gate = new WindowsGraphicsCaptureGate(
            new FakeWindowSnapshotProvider
            {
                Snapshot = Snapshot("Youling", "PetWindow", "", pid: 42)
            },
            new WindowEvidencePolicy(new WindowEvidencePolicyOptions
            {
                ExcludedProcessIds = [42]
            }),
            probe);

        var authorization = await gate.AuthorizeForegroundAsync();

        Assert.False(authorization.IsAllowed);
        Assert.Equal(0, authorization.WindowHandle);
        Assert.Equal(WindowSensitivityReason.PetSelf, authorization.SensitivityReason);
        Assert.Equal(0, probe.Calls);
    }

    [Fact]
    public void CapturedFrame_IsSingleUseAndFailsAfterDispose()
    {
        var frame = new CapturedScreenFrame(
            new byte[64],
            width: 4,
            height: 4,
            rowPitch: 16,
            DateTimeOffset.UtcNow);

        Assert.Equal(64, frame.Pixels.Length);
        frame.Dispose();
        frame.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _ = frame.Pixels);

        Assert.False(new WindowsGraphicsCaptureLimits(
            MaximumDimension: 1,
            MaximumFrameBytes: 100,
            FramePoolBufferCount: 10).IsValid);
    }

    private static NativeWindowSnapshot Snapshot(
        string process,
        string windowClass,
        string title,
        int pid) =>
        new(
            new nint(pid),
            pid,
            process,
            windowClass,
            title,
            TimeSpan.Zero,
            IsRemoteSession: false);

    private static UiAutomationProbeResponse ProbeResponse(
        UiAutomationProbeStatus status,
        bool containsPassword) =>
        new(
            UiAutomationProbeProtocol.CurrentVersion,
            Guid.NewGuid(),
            status,
            [],
            containsPassword,
            Truncated: false,
            ErrorCode: status == UiAutomationProbeStatus.TimedOut ? "worker_timeout" : null);
}
