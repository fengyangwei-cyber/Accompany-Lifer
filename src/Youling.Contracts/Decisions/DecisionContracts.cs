namespace Youling.Contracts.Decisions;

public enum PetIntentKind
{
    Observe,
    Approach,
    KeepDistance,
    Play,
    QuietCompanionship,
    Encourage,
    SuggestRest,
    Celebrate,
    Protect
}

public sealed record IntentCandidate(
    Guid IntentId,
    PetIntentKind Kind,
    double Urgency,
    DateTimeOffset ProposedAt,
    string Reason);

public enum PolicyOutcome
{
    Allow,
    AllowSilently,
    Delay,
    Deny
}

public sealed record PolicyDecision(
    Guid IntentId,
    PolicyOutcome Outcome,
    string ReasonCode,
    DateTimeOffset DecidedAt);

/// <summary>
/// 交给表达系统执行的动作计划。模型不能绕过本类型直接控制系统。
/// </summary>
public sealed record ActionPlan(
    Guid ActionId,
    string ActionType,
    IReadOnlyDictionary<string, string> Parameters,
    DateTimeOffset NotBefore,
    DateTimeOffset ExpiresAt);

