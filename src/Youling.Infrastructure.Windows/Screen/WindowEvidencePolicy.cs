namespace Youling.Infrastructure.Windows.Screen;

public sealed class WindowEvidencePolicyOptions
{
    public HashSet<string> BlockedProcessNames { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> BlockedWindowClasses { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> SensitiveTitleMarkers { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
    public HashSet<int> ExcludedProcessIds { get; set; } = [];
    public HashSet<string> ExcludedProcessNames { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
    public bool BlockEntireRemoteSession { get; set; } = true;
}

public sealed record NativeWindowSnapshot(
    nint WindowHandle,
    int ProcessId,
    string ProcessName,
    string WindowClass,
    string WindowTitle,
    TimeSpan IdleDuration,
    bool IsRemoteSession,
    uint LastInputTick = 0);

public enum WindowPolicyDisposition
{
    AllowFutureCapture,
    ExcludePetSelf,
    Block
}

public sealed record WindowPolicyDecision(
    WindowPolicyDisposition Disposition,
    Youling.Contracts.Sensing.WindowSensitivityReason Reason);

/// <summary>
/// 只做本地元数据分类。窗口标题正文仅用于匹配规则，绝不进入输出对象。
/// </summary>
public sealed class WindowEvidencePolicy
{
    private static readonly string[] DefaultPasswordManagers =
        ["keepass", "1password", "bitwarden", "dashlane", "lastpass"];
    private static readonly string[] DefaultPaymentApplications =
        ["banking", "bankclient", "alipay", "wallet"];
    private static readonly string[] DefaultMeetingApplications =
        ["zoom", "teams", "ms-teams", "wemeet", "tencentmeeting", "webex", "ciscowebex"];
    private static readonly string[] DefaultRemoteApplications =
        ["mstsc", "msrdc", "citrix", "vmware-view", "vncviewer"];
    private static readonly string[] DefaultSensitiveTitleMarkers =
        [
            "password",
            "密码",
            "payment",
            "付款",
            "支付",
            "bank",
            "网银",
            "screen sharing",
            "screensharing",
            "正在共享",
            "屏幕共享",
            "正在演示"
        ];

    private readonly WindowEvidencePolicyOptions _options =
        new();
    private readonly HashSet<string> _passwordManagers =
        new(DefaultPasswordManagers, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _paymentApplications =
        new(DefaultPaymentApplications, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _meetingApplications =
        new(DefaultMeetingApplications, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _remoteApplications =
        new(DefaultRemoteApplications, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _sensitiveTitleMarkers =
        new(DefaultSensitiveTitleMarkers, StringComparer.OrdinalIgnoreCase);

    public WindowEvidencePolicy(WindowEvidencePolicyOptions? options = null)
    {
        if (options is not null)
        {
            _options = options;
            _sensitiveTitleMarkers.UnionWith(options.SensitiveTitleMarkers);
        }
    }

    public WindowPolicyDecision Evaluate(NativeWindowSnapshot snapshot)
    {
        var process = NormalizeProcessName(snapshot.ProcessName);
        if (_options.ExcludedProcessIds.Contains(snapshot.ProcessId)
            || _options.ExcludedProcessNames.Any(name =>
                string.Equals(
                    NormalizeProcessName(name),
                    process,
                    StringComparison.OrdinalIgnoreCase)))
        {
            return new(
                WindowPolicyDisposition.ExcludePetSelf,
                Youling.Contracts.Sensing.WindowSensitivityReason.PetSelf);
        }

        if (snapshot.IsRemoteSession && _options.BlockEntireRemoteSession)
        {
            return Block(
                Youling.Contracts.Sensing.WindowSensitivityReason.RemoteSession);
        }

        if (_options.BlockedProcessNames.Any(name =>
                string.Equals(
                    NormalizeProcessName(name),
                    process,
                    StringComparison.OrdinalIgnoreCase)))
        {
            return Block(
                Youling.Contracts.Sensing.WindowSensitivityReason.UserBlacklist);
        }

        if (_remoteApplications.Contains(process))
        {
            return Block(
                Youling.Contracts.Sensing.WindowSensitivityReason.RemoteSession);
        }

        if (_passwordManagers.Contains(process))
        {
            return Block(
                Youling.Contracts.Sensing.WindowSensitivityReason.PasswordManager);
        }

        if (_paymentApplications.Contains(process))
        {
            return Block(
                Youling.Contracts.Sensing.WindowSensitivityReason.PaymentOrBanking);
        }

        if (_meetingApplications.Contains(process))
        {
            return Block(
                Youling.Contracts.Sensing.WindowSensitivityReason.MeetingOrScreenSharing);
        }

        if (!string.IsNullOrWhiteSpace(snapshot.WindowClass)
            && _options.BlockedWindowClasses.Any(windowClass =>
                string.Equals(
                    windowClass,
                    snapshot.WindowClass,
                    StringComparison.OrdinalIgnoreCase)))
        {
            return Block(
                Youling.Contracts.Sensing.WindowSensitivityReason.BlockedWindowClass);
        }

        if (_sensitiveTitleMarkers.Any(marker =>
                snapshot.WindowTitle.Contains(marker, StringComparison.OrdinalIgnoreCase)))
        {
            return Block(
                Youling.Contracts.Sensing.WindowSensitivityReason.SensitiveTitleMarker);
        }

        return new(
            WindowPolicyDisposition.AllowFutureCapture,
            Youling.Contracts.Sensing.WindowSensitivityReason.None);
    }

    private static string NormalizeProcessName(string processName) =>
        Path.GetFileNameWithoutExtension(processName);

    private static WindowPolicyDecision Block(
        Youling.Contracts.Sensing.WindowSensitivityReason reason) =>
        new(WindowPolicyDisposition.Block, reason);
}
