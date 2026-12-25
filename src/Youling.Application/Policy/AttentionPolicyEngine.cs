using Youling.Application.Abstractions;
using Youling.Contracts.Decisions;
using Youling.Contracts.Sensing;

namespace Youling.Application.Policy;

public sealed record IntentHistory(
    DateTimeOffset? LastExecutedAt,
    DateTimeOffset? LastDeclinedAt,
    int ConsecutiveDeclines);

public sealed record PolicyContext(
    PetControlState Control,
    SceneKind Scene,
    bool UserSpeaking,
    bool PrimaryContentPlaying,
    IReadOnlyDictionary<PetIntentKind, IntentHistory> History,
    IReadOnlyList<DateTimeOffset> RecentProactiveActions)
{
    public static PolicyContext Calm(
        SceneKind scene = SceneKind.Unknown,
        PetControlState? control = null) =>
        new(
            control ?? PetControlState.Default,
            scene,
            UserSpeaking: false,
            PrimaryContentPlaying: false,
            new Dictionary<PetIntentKind, IntentHistory>(),
            Array.Empty<DateTimeOffset>());
}

/// <summary>
/// 本地注意力预算与权限仲裁。它只能放行、静默、延迟或拒绝候选，不能自行产生意图。
/// </summary>
public sealed class AttentionPolicyEngine : IPolicyEngine
{
    private static readonly IReadOnlyDictionary<PetIntentKind, TimeSpan> BaseCooldowns =
        new Dictionary<PetIntentKind, TimeSpan>
        {
            [PetIntentKind.Observe] = TimeSpan.FromMinutes(2),
            [PetIntentKind.Approach] = TimeSpan.FromMinutes(6),
            [PetIntentKind.KeepDistance] = TimeSpan.FromMinutes(3),
            [PetIntentKind.Play] = TimeSpan.FromMinutes(12),
            [PetIntentKind.QuietCompanionship] = TimeSpan.FromMinutes(5),
            [PetIntentKind.Encourage] = TimeSpan.FromMinutes(8),
            [PetIntentKind.SuggestRest] = TimeSpan.FromMinutes(45),
            [PetIntentKind.Celebrate] = TimeSpan.FromMinutes(5),
            [PetIntentKind.Protect] = TimeSpan.FromSeconds(10)
        };

    public ValueTask<PolicyDecision> DecideAsync(
        IntentCandidate candidate,
        PolicyContext context,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = candidate.ProposedAt;
        var control = context.Control;

        if (control.IsPausedAt(now))
        {
            return Decide(PolicyOutcome.Deny, "user_paused");
        }

        if (candidate.Kind == PetIntentKind.Protect && context.Scene is SceneKind.SelfHarmRisk or SceneKind.HarmToOtherRisk)
        {
            return control.SafetyResponsesEnabled
                ? Decide(PolicyOutcome.Allow, "safety_response_enabled")
                : Decide(PolicyOutcome.Deny, "safety_responses_disabled");
        }

        if (context.UserSpeaking)
        {
            return Decide(PolicyOutcome.Deny, "user_is_speaking");
        }

        if (control.IsQuietAt(now) && candidate.Kind is not PetIntentKind.Observe and not PetIntentKind.QuietCompanionship)
        {
            return Decide(PolicyOutcome.Deny, "quiet_mode");
        }

        if (!control.ActiveMotionEnabled &&
            candidate.Kind is PetIntentKind.Approach or PetIntentKind.Play or PetIntentKind.Celebrate or PetIntentKind.KeepDistance)
        {
            return Decide(PolicyOutcome.Deny, "active_motion_disabled");
        }

        if ((!control.ActiveSpeechEnabled || control.VoiceProactivity == VoiceProactivityLevel.Off) &&
            IsSpokenIntent(candidate.Kind))
        {
            return Decide(PolicyOutcome.Deny, "proactive_speech_disabled");
        }

        if (IsDisallowedByScene(candidate.Kind, context))
        {
            return Decide(PolicyOutcome.Deny, "scene_attention_budget");
        }

        if (IsCoolingDown(candidate.Kind, context.History, now))
        {
            return Decide(PolicyOutcome.Delay, "cooldown_active");
        }

        if (IsActiveProactiveIntent(candidate.Kind) &&
            IsOverGlobalBudget(context.RecentProactiveActions, now))
        {
            return Decide(PolicyOutcome.Delay, "global_attention_budget");
        }

        return candidate.Kind == PetIntentKind.Observe
            ? Decide(PolicyOutcome.AllowSilently, "observation_is_silent")
            : Decide(PolicyOutcome.Allow, "allowed");

        ValueTask<PolicyDecision> Decide(PolicyOutcome outcome, string reason) =>
            ValueTask.FromResult(new PolicyDecision(candidate.IntentId, outcome, reason, now));
    }

    private static bool IsSpokenIntent(PetIntentKind kind) =>
        kind is PetIntentKind.Encourage
            or PetIntentKind.SuggestRest
            or PetIntentKind.Celebrate
            or PetIntentKind.Protect;

    private static bool IsActiveProactiveIntent(PetIntentKind kind) =>
        kind is PetIntentKind.Approach
            or PetIntentKind.Play
            or PetIntentKind.Encourage
            or PetIntentKind.SuggestRest
            or PetIntentKind.Celebrate;

    private static bool IsOverGlobalBudget(
        IReadOnlyList<DateTimeOffset> recentActions,
        DateTimeOffset now)
    {
        var minimumSpacing = TimeSpan.FromMinutes(30);
        if (recentActions.Any(action => now - action < minimumSpacing))
        {
            return true;
        }

        var rollingDay = now - TimeSpan.FromDays(1);
        return recentActions.Count(action => action > rollingDay) >= 12;
    }

    private static bool IsDisallowedByScene(PetIntentKind kind, PolicyContext context)
    {
        if (context.Scene is SceneKind.SelfHarmRisk or SceneKind.HarmToOtherRisk)
        {
            return kind != PetIntentKind.Protect;
        }

        if (context.Scene == SceneKind.RelationshipConflict)
        {
            return kind is PetIntentKind.Play or PetIntentKind.Celebrate or PetIntentKind.Encourage;
        }

        if (context.Scene is SceneKind.WritingDocument or SceneKind.FocusedWork or SceneKind.Programming)
        {
            return kind is PetIntentKind.Play or PetIntentKind.Approach or PetIntentKind.Celebrate;
        }

        if (context.Scene == SceneKind.WatchingVideo && context.PrimaryContentPlaying)
        {
            return kind is PetIntentKind.Play
                or PetIntentKind.Approach
                or PetIntentKind.Encourage
                or PetIntentKind.SuggestRest
                or PetIntentKind.Celebrate;
        }

        return false;
    }

    private static bool IsCoolingDown(
        PetIntentKind kind,
        IReadOnlyDictionary<PetIntentKind, IntentHistory> history,
        DateTimeOffset now)
    {
        if (!history.TryGetValue(kind, out var entry))
        {
            return false;
        }

        var lastExposure = entry.LastExecutedAt;
        if (entry.LastDeclinedAt is { } declinedAt && (lastExposure is null || declinedAt > lastExposure))
        {
            lastExposure = declinedAt;
        }

        if (lastExposure is null)
        {
            return false;
        }

        var baseCooldown = BaseCooldowns[kind];
        var backoff = Math.Pow(2, Math.Clamp(entry.ConsecutiveDeclines, 0, 3));
        var effectiveCooldown = TimeSpan.FromTicks((long)Math.Min(
            baseCooldown.Ticks * backoff,
            TimeSpan.FromHours(8).Ticks));

        return now - lastExposure.Value < effectiveCooldown;
    }
}
