namespace Youling.Contracts.Sensing;

public enum WindowSensitivityReason
{
    None,
    PetSelf,
    RemoteSession,
    PasswordManager,
    PaymentOrBanking,
    MeetingOrScreenSharing,
    BlockedApplication,
    BlockedWindowClass,
    SensitiveTitleMarker,
    UserBlacklist,
    PasswordField,
    UiAutomationUnavailable
}

public enum WindowCaptureDisposition
{
    AllowedForFutureCapture,
    MetadataOnly,
    Blocked
}

public enum UiAutomationObservationAvailability
{
    NotRequested,
    Available,
    NoElement,
    AccessDenied,
    Unavailable,
    TimedOut
}

/// <summary>
/// 本地窗口标题/进程规则只输出枚举提示；原始标题不跨模块保存或传输。
/// </summary>
public enum WindowContentHint
{
    Unknown,
    Document,
    AlgorithmProblem,
    Programming,
    Video,
    Chat,
    FocusWork
}

/// <summary>
/// 前台窗口与空闲节律的结构化观察。不得包含窗口标题正文、输入字符、
/// 剪贴板内容、完整鼠标轨迹、命令行或本机绝对路径。
/// </summary>
public sealed record WindowActivityObservation(
    long Sequence,
    DateTimeOffset ObservedAt,
    string ProcessName,
    string? WindowClass,
    bool IsForeground,
    TimeSpan IdleDuration,
    WindowSensitivityReason SensitivityReason,
    WindowCaptureDisposition CaptureDisposition,
    DateTimeOffset ExpiresAt,
    UiAutomationObservationAvailability UiAutomationAvailability =
        UiAutomationObservationAvailability.NotRequested,
    bool? ContainsPasswordField = null,
    WindowContentHint ContentHint = WindowContentHint.Unknown,
    double InputBurstsPerSecond = 0d);
