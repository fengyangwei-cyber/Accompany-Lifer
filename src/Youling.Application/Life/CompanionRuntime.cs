using Youling.Application.Abstractions;
using Youling.Application.Expressions;
using Youling.Application.Policy;
using Youling.Contracts.Decisions;
using Youling.Contracts.Sensing;
using Youling.Domain.Life;

namespace Youling.Application.Life;

public sealed record ActivityContext(
    SceneKind Scene,
    bool PrimaryContentPlaying,
    bool UserSpeaking,
    bool UserPausedAfterFailure);

public enum IntentFeedback
{
    Accepted,
    Ignored,
    Declined
}

public sealed record EvaluatedIntent(
    IntentCandidate Candidate,
    PolicyDecision Decision);

public sealed record RuntimeTick(
    DateTimeOffset At,
    ActivityContext Context,
    IReadOnlyList<EvaluatedIntent> Evaluated,
    EvaluatedIntent? Selected,
    ExpressionPlan? Expression);

/// <summary>
/// 将场景、生命候选、注意力预算、动作计划和用户反馈连接成本地闭环。
/// 它不采集屏幕或音频，也不直接播放语音。
/// </summary>
public sealed class CompanionRuntime
{
    private readonly LifeRuntime _life;
    private readonly IPolicyEngine _policy;
    private readonly ExpressionPlanner _expressions;
    private readonly IClock _clock;
    private readonly Dictionary<PetIntentKind, IntentHistory> _history = new();
    private readonly List<DateTimeOffset> _recentProactiveActions = [];
    private RuntimeTick? _lastTick;

    public CompanionRuntime(
        LifeRuntime life,
        IPolicyEngine policy,
        ExpressionPlanner expressions,
        IClock clock)
    {
        _life = life ?? throw new ArgumentNullException(nameof(life));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _expressions = expressions ?? throw new ArgumentNullException(nameof(expressions));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public LifeState State => _life.State;

    public RuntimeTick? LastTick => _lastTick;

    public async ValueTask<RuntimeTick> TickAsync(
        ActivityContext context,
        PetControlState control,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(control);

        var now = _clock.UtcNow;
        var candidates = _life.GenerateCandidates(
            context.Scene,
            context.PrimaryContentPlaying,
            context.UserPausedAfterFailure,
            now);

        var policyContext = new PolicyContext(
            control,
            context.Scene,
            context.UserSpeaking,
            context.PrimaryContentPlaying,
            new Dictionary<PetIntentKind, IntentHistory>(_history),
            _recentProactiveActions.ToArray());

        var evaluated = new List<EvaluatedIntent>(candidates.Count);
        EvaluatedIntent? selected = null;

        foreach (var candidate in candidates)
        {
            var decision = await _policy
                .DecideAsync(candidate, policyContext, cancellationToken)
                .ConfigureAwait(false);
            var item = new EvaluatedIntent(candidate, decision);
            evaluated.Add(item);

            if (selected is null &&
                decision.Outcome is PolicyOutcome.Allow or PolicyOutcome.AllowSilently)
            {
                selected = item;
            }
        }

        ExpressionPlan? expression = null;
        if (selected is not null)
        {
            RecordExecution(selected.Candidate, now);
            if (selected.Decision.Outcome == PolicyOutcome.Allow)
            {
                _recentProactiveActions.Add(now);
                _recentProactiveActions.RemoveAll(action => now - action > TimeSpan.FromDays(1));
            }

            expression = _expressions.Create(
                selected.Candidate,
                context,
                control);
        }

        var tick = new RuntimeTick(now, context, evaluated, selected, expression);
        _lastTick = tick;
        return tick;
    }

    public void ApplyFeedback(IntentFeedback feedback, DateTimeOffset at)
    {
        if (_lastTick?.Selected is not { } selected)
        {
            return;
        }

        var kind = selected.Candidate.Kind;
        var current = _history.GetValueOrDefault(kind) ??
                      new IntentHistory(null, null, 0);

        _history[kind] = feedback switch
        {
            IntentFeedback.Accepted => current with { ConsecutiveDeclines = 0 },
            IntentFeedback.Declined => current with
            {
                LastDeclinedAt = at,
                ConsecutiveDeclines = Math.Min(3, current.ConsecutiveDeclines + 1)
            },
            IntentFeedback.Ignored => current,
            _ => throw new ArgumentOutOfRangeException(nameof(feedback))
        };
    }

    public LifeState ReceiveCare(double closenessDelta, double safetyDelta) =>
        _life.ReceiveCare(closenessDelta, safetyDelta);

    private void RecordExecution(IntentCandidate candidate, DateTimeOffset now)
    {
        var current = _history.GetValueOrDefault(candidate.Kind) ??
                      new IntentHistory(null, null, 0);
        _history[candidate.Kind] = current with { LastExecutedAt = now };
    }
}
