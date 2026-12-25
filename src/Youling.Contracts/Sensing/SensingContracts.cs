using Youling.Contracts.Capabilities;

namespace Youling.Contracts.Sensing;

public enum SceneKind
{
    Unknown,
    WritingDocument,
    SolvingAlgorithm,
    Programming,
    WatchingVideo,
    FocusedWork,
    RelationshipConflict,
    CasualConversation,
    SelfHarmRisk,
    HarmToOtherRisk
}

/// <summary>
/// 带证据和生命周期的场景假设。一次关键词命中不能成为永久事实。
/// </summary>
public sealed record SceneClaim(
    SceneKind Kind,
    double Confidence,
    IReadOnlyList<string> Evidence,
    DateTimeOffset ValidFrom,
    DateTimeOffset ExpiresAt,
    bool IsManualOverride);

/// <summary>
/// 感知进程提交的结构化事件，不携带未声明的原始屏幕或音频。
/// </summary>
public sealed record SenseEnvelope(
    Guid EventId,
    CapabilityKind Source,
    DateTimeOffset ObservedAt,
    string Sensitivity,
    DateTimeOffset? ExpiresAt,
    object Payload);

public sealed record RiskObservation(
    string RiskKind,
    double Confidence,
    string EvidenceSummary,
    bool IsImmediateDanger);

