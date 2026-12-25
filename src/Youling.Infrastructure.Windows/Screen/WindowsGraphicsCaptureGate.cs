using Youling.Contracts.Sensing;
using Youling.Infrastructure.Windows.UiAutomation;

namespace Youling.Infrastructure.Windows.Screen;

public sealed record WindowsGraphicsCaptureAuthorization(
    bool IsAllowed,
    nint WindowHandle,
    WindowSensitivityReason SensitivityReason,
    WindowCaptureDisposition Disposition,
    UiAutomationObservationAvailability UiAutomationAvailability);

/// <summary>
/// WGC 前的统一失败关闭入口。原始窗口标题只在本调用内匹配，不进入返回对象。
/// 无 UIA 客户端、UIA 故障、密码字段、黑名单、会议、支付、远程会话和宠物自身都拒绝。
/// </summary>
public sealed class WindowsGraphicsCaptureGate(
    IWindowSnapshotProvider snapshotProvider,
    WindowEvidencePolicy policy,
    IUiAutomationProbeClient? probeClient)
{
    private readonly IWindowSnapshotProvider _snapshotProvider =
        snapshotProvider ?? throw new ArgumentNullException(nameof(snapshotProvider));
    private readonly WindowEvidencePolicy _policy =
        policy ?? throw new ArgumentNullException(nameof(policy));
    private readonly IUiAutomationProbeClient? _probeClient = probeClient;

    public static WindowsGraphicsCaptureGate CreateForCurrentSystem(
        WindowEvidencePolicyOptions policyOptions,
        IUiAutomationProbeClient? probeClient) =>
        new(
            new WindowsWindowSnapshotProvider(),
            new WindowEvidencePolicy(policyOptions),
            probeClient);

    public async ValueTask<WindowsGraphicsCaptureAuthorization> AuthorizeForegroundAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_snapshotProvider.TryCapture(out var snapshot)
            || snapshot is null)
        {
            return new(
                IsAllowed: false,
                WindowHandle: 0,
                WindowSensitivityReason.None,
                WindowCaptureDisposition.Blocked,
                UiAutomationObservationAvailability.NoElement);
        }

        var decision = _policy.Evaluate(snapshot);
        if (decision.Disposition == WindowPolicyDisposition.ExcludePetSelf)
        {
            return new(
                IsAllowed: false,
                WindowHandle: 0,
                decision.Reason,
                WindowCaptureDisposition.Blocked,
                UiAutomationObservationAvailability.NotRequested);
        }

        if (decision.Disposition == WindowPolicyDisposition.Block)
        {
            return new(
                IsAllowed: false,
                snapshot.WindowHandle,
                decision.Reason,
                WindowCaptureDisposition.Blocked,
                UiAutomationObservationAvailability.NotRequested);
        }

        if (_probeClient is null)
        {
            return new(
                IsAllowed: false,
                snapshot.WindowHandle,
                WindowSensitivityReason.UiAutomationUnavailable,
                WindowCaptureDisposition.Blocked,
                UiAutomationObservationAvailability.NotRequested);
        }

        var probe = await _probeClient
            .ProbeAsync(snapshot.WindowHandle, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var availability = probe.Status switch
        {
            UiAutomationProbeStatus.Ok => UiAutomationObservationAvailability.Available,
            UiAutomationProbeStatus.NoElement => UiAutomationObservationAvailability.NoElement,
            UiAutomationProbeStatus.AccessDenied => UiAutomationObservationAvailability.AccessDenied,
            UiAutomationProbeStatus.TimedOut => UiAutomationObservationAvailability.TimedOut,
            _ => UiAutomationObservationAvailability.Unavailable
        };
        if (probe.Status != UiAutomationProbeStatus.Ok)
        {
            return new(
                IsAllowed: false,
                snapshot.WindowHandle,
                WindowSensitivityReason.UiAutomationUnavailable,
                WindowCaptureDisposition.Blocked,
                availability);
        }

        if (probe.ContainsPasswordField)
        {
            return new(
                IsAllowed: false,
                snapshot.WindowHandle,
                WindowSensitivityReason.PasswordField,
                WindowCaptureDisposition.Blocked,
                availability);
        }

        return new(
            IsAllowed: true,
            snapshot.WindowHandle,
            WindowSensitivityReason.None,
            WindowCaptureDisposition.AllowedForFutureCapture,
            availability);
    }
}
