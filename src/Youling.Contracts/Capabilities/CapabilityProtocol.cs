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
[JsonDerivedType(typeof(CapabilityLeaseRevoke), "capabilityLeaseRevoke")]
[JsonDerivedType(typeof(HostHeartbeat), "hostHeartbeat")]
[JsonDerivedType(typeof(CapabilityLeaseAcknowledgement), "capabilityLeaseAcknowledgement")]
[JsonDerivedType(typeof(CapabilityStateChanged), "capabilityStateChanged")]
public abstract record CapabilityProtocolMessage(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt);

public sealed record CapabilityLeaseGrant(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt,
    SensorLease Lease)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);

public sealed record CapabilityLeaseRenewal(
    int ProtocolVersion,
    Guid MessageId,
    DateTimeOffset SentAt,
    Guid LeaseId,
    CapabilityKind Capability,
    DateTimeOffset ExpiresAt)
    : CapabilityProtocolMessage(ProtocolVersion, MessageId, SentAt);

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
    RejectedCaptureStopFailed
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
