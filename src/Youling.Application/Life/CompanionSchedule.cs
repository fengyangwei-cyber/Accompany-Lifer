using Youling.Application.Abstractions;
using Youling.Application.Expressions;
using Youling.Application.Policy;
using Youling.Contracts.Decisions;
using Youling.Contracts.Sensing;

namespace Youling.Application.Life;

public sealed record CompanionMoment(PetExpression Face, PetMotionCue Motion, string? Message);

public sealed class CompanionSchedule
{
    private readonly IClock _clock;
    private readonly LifeRuntime _life = new();
    private readonly CompanionRuntime _runtime;
    private DateTimeOffset _last;
    private DateTimeOffset _eligible;
    private DateTimeOffset? _focusEnd;
    private int _tip;

    public CompanionSchedule(IClock clock)
    {
        _clock = clock;
        _last = clock.UtcNow;
        _eligible = _last.AddMinutes(2);
        _runtime = new(_life, new AttentionPolicyEngine(), new ExpressionPlanner(), clock);
    }

    public TimeSpan? FocusRemaining => _focusEnd is { } end ? end - _clock.UtcNow : null;

    public void Focus(TimeSpan? duration)
    {
        _focusEnd = duration.HasValue ? _clock.UtcNow + duration.Value : null;
        _eligible = _clock.UtcNow.AddMinutes(2);
    }

    public void Interacted(bool care = false)
    {
        if (care) _runtime.ReceiveCare(.02, .01);
        var next = _clock.UtcNow.AddMinutes(2);
        if (next > _eligible) _eligible = next;
    }

    public void Decline()
    {
        _runtime.ApplyFeedback(IntentFeedback.Declined, _clock.UtcNow);
        _eligible = _clock.UtcNow.AddHours(1);
    }

    public async ValueTask<CompanionMoment?> TickAsync(PetControlState state, bool busy, int intervalMinutes,
        SceneKind scene = SceneKind.Unknown)
    {
        var now = _clock.UtcNow;
        _life.Advance(now - _last);
        _last = now;
        if (state.IsPausedAt(now) || state.IsQuietAt(now))
        {
            if (_focusEnd <= now) _focusEnd = null;
            return null;
        }
        if (busy) return null;
        if (_focusEnd is { } end)
        {
            if (now < end) return null;
            Focus(null);
            return new(PetExpression.Caring, PetMotionCue.Settle, "这一轮专注结束了，起来伸个懒腰吧。");
        }
        if (intervalMinutes <= 0 || now < _eligible || !state.ActiveMotionEnabled) return null;

        var tick = await _runtime.TickAsync(new ActivityContext(scene, scene == SceneKind.WatchingVideo, false, false), state);
        _eligible = now.AddMinutes(2);
        if (tick.Expression is not { } expression || tick.Selected is null) return null;
        var kind = tick.Selected.Candidate.Kind;
        string? message = kind switch
        {
            PetIntentKind.Encourage when scene == SceneKind.SolvingAlgorithm => "先想一个最小的例子？需要提示时再叫我。",
            PetIntentKind.SuggestRest => "陪我一起歇一小会儿吗？",
            PetIntentKind.Play => _tip++ % 2 == 0 ? "我的耳朵动了一下，要不要碰个掌？" : "我给你留了个小小的伸懒腰时间。",
            PetIntentKind.Approach => "我在旁边坐一会儿，你慢慢来。",
            _ => null
        };
        if (message is not null) _eligible = now.AddMinutes(Math.Max(30, intervalMinutes));
        return new(expression.Expression, expression.Motion, message);
    }
}
