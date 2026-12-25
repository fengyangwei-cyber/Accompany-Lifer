using System.Text.Json.Serialization;

namespace Youling.Contracts.Capabilities;

/// <summary>
/// B0 能力租约协议常量。协议只传递授权和可观察状态，不携带屏幕或音频。
/// </summary>
public static class CapabilityProtocol
{
    public const int CurrentVersion = 1;
    public const int MaximumMessageBytes = 16 * 1024;
    public const int MaximumScopeLength = 256;
    public static readonly TimeSpan MaximumLeaseDuration = TimeSpan.FromSeconds(5);
}

/// <summary>
/// Desktop 与 Sense 之间版本化消息的公共信封字段。
/// 新增消息时保留旧消息和反序列化兼容性，不静默改变字段含义。
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "messageType")]
[JsonDerivedType(typeof(CapabilityLeaseGrant), "capabilityLeaseGrant")]
[JsonDerivedType(typeof(CapabilityLeaseRenewal), "capabilityLeaseRenewal")]
[JsonDerivedType(typeof(CapabilityStopRequest), "capabilityStopRequest")]
[JsonDerivedType(typeof(CapabilityLeaseRevoke), "capabilityLeaseRevoke")]
[JsonDerivedType(typeof(HostHeartbeat), "hostHeartbeat")]
[JsonDerivedType(typeof(CapabilityLeaseAcknowledgement), "capabilityLeaseAcknowledgement")]
[JsonDerivedType(typeof(CapabilityStateChanged), "capabilityStateChanged")]
[JsonDerivedType(typeof(CapabilityStateQuery), "capabilityStateQuery")]
[JsonDerivedType(typeof(CapabilityStateQueryResult), "capabilityStateQueryResult")]
[JsonDerivedType(typeof(CapabilityEmergencyStopRequest), "capabilityEmergencyStopRequest")]
[JsonDerivedType(typeof(CapabilityEmergencyStopAcknowledgement), "capabilityEmergencyStopAcknowledgement")]
[JsonDerivedType(typeof(SenseHealthProbe), "senseHealthProbe")]
[JsonDerivedType(typeof(SenseHealthAcknowledgement), "senseHealthAcknowledgement")]
public abstract record CapabilityProtocolMessage(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt);

public sealed record CapabilityLeaseGrant(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt,
    SensorLease Lease)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt)
{
    /// <summary>
    /// 仅 SystemAudio 租约使用。目标进程回退到整机回环必须是结构化且显式授权的选择。
    /// </summary>
    public SystemAudioCaptureScope? SystemAudioScope { get; init; }
}

public enum SystemAudioCaptureMode
{
    TargetProcessTree,
    DeviceLoopback
}

public sealed record SystemAudioCaptureScope(
    SystemAudioCaptureMode Mode,
    uint? TargetProcessId,
    bool AllowDeviceLoopbackFallback);

public sealed record CapabilityLeaseRenewal(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt,
    Guid LeaseId,
    CapabilityKind Capability,
    DateTimeOffset ExpiresAt)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);

/// <summary>用户主动停止指定能力，不要求桌面持有现有租约标识。</summary>
public sealed record CapabilityStopRequest(int ProtocolVersion, Guid MessageId, DateTimeOffset SentAt,
    CapabilityKind Capability) : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);

public sealed record CapabilityLeaseRevoke(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt,
    Guid LeaseId,
    CapabilityKind Capability,
    string Reason)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);

/// <summary>
/// 只表示桌面宿主仍存活；心跳不会延长任何租约。续约必须使用显式续约消息。
/// </summary>
public sealed record HostHeartbeat(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);

public enum CapabilityLeaseResult
{
    Accepted,
    AlreadyAccepted,
    Revoked,
    AlreadyStopped,
    RejectedInvalidMessage,
    RejectedUnsupportedVersion,
    RejectedUnknownCapability,
    RejectedLeaseRetired,
    RejectedExpired,
    RejectedLeaseTooLong,
    RejectedLeaseNotActive,
    RejectedLeaseMismatch,
    RejectedCaptureUnavailable,
    RejectedCaptureStartFailed,
    RejectedCaptureStopFailed,
    RejectedEmergencyStop
}

public sealed record CapabilityLeaseAcknowledgement(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt,
    Guid CommandMessageId,
    CapabilityLeaseResult Result,
    Guid? LeaseId,
    CapabilityKind? Capability,
    DateTimeOffset? EffectiveExpiresAt,
    string Detail)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);

/// <summary>
/// Sense 报告的是实际捕获状态，不是用户期望状态的界面回显。
/// </summary>
public sealed record CapabilityStateChanged(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt,
    long Sequence,
    Guid? LeaseId,
    CapabilitySnapshot Snapshot)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);

public sealed record CapabilityStateQuery(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);

/// <summary>
/// 返回 Sense 的实际捕获快照。控制客户端在展示或重连时主动查询，不依赖丢失的推送。
/// </summary>
public sealed record CapabilityStateQueryResult(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt,
    Guid CommandMessageId,
    IReadOnlyList<CapabilitySnapshot> Snapshots)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);

public enum CapabilityEmergencyStopResult
{
    Stopped,
    AlreadyStopped,
    CaptureStopFailed,
    RejectedInvalidMessage,
    RejectedUnsupportedVersion
}

/// <summary>
/// Guard 的紧急停止会锁存安全状态；停止完成后只有重启 Sense 才能重新接受采集租约。
/// </summary>
public sealed record CapabilityEmergencyStopRequest(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt,
    string Reason)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);

public sealed record CapabilityEmergencyStopAcknowledgement(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt,
    Guid CommandMessageId,
    CapabilityEmergencyStopResult Result,
    int LeasesStopped,
    bool IsCaptureStillActive,
    string Detail)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);

public enum SenseHealthState
{
    Ready,
    EmergencyStopped,
    RejectedUnsupportedVersion,
    RejectedInvalidMessage
}

/// <summary>
/// Guard 或受监督客户端用于确认 Sense 进程仍能处理消息；不携带采集数据，也不续约。
/// </summary>
public sealed record SenseHealthProbe(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);

public sealed record SenseHealthAcknowledgement(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt,
    Guid CommandMessageId,
    SenseHealthState State)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);
