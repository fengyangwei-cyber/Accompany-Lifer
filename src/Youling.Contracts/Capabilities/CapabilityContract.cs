namespace Youling.Contracts.Capabilities;

/// <summary>
/// 可由用户授权并在运行时撤销的本地能力。
/// </summary>
public enum CapabilityKind
{
    ScreenUnderstanding,
    Microphone,
    SystemAudio,
    UiAutomation,
    CloudModel
}

/// <summary>
/// 桌面宿主授予感知进程的短时租约。租约不是权限的最终来源。
/// </summary>
public sealed record SensorLease(
    Guid LeaseId,
    CapabilityKind Capability,
    DateTimeOffset GrantedAt,
    DateTimeOffset ExpiresAt,
    string Scope);

/// <summary>
/// 用户可观察的采集状态。关闭后不应保留对应工作。
/// </summary>
public sealed record CapabilitySnapshot(
    CapabilityKind Capability,
    bool IsEnabled,
    DateTimeOffset ChangedAt,
    string Reason);

