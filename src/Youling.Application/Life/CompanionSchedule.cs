using Youling.Application.Abstractions;
using Youling.Application.Expressions;
using Youling.Application.Policy;
using Youling.Contracts.Decisions;
using Youling.Contracts.Sensing;

namespace Youling.Application.Life;

public sealed record CompanionMoment(
    PetExpression Face,
    PetMotionCue Motion,
    string? Message,
    CompanionActionId Action = CompanionActionId.None,
    CompanionGreetingKind? GreetingKind = null);

public sealed class CompanionSchedule
{
    private readonly IClock _clock;
    private readonly LifeRuntime _life = new();
    private readonly CompanionRuntime _runtime;
    private readonly CompanionGreetingRotator _greetings = new();
    private DateTimeOffset _last;
    private DateTimeOffset _eligible;
    private DateTimeOffset _lastDailyGreeting = DateTimeOffset.MinValue;
    private DateTimeOffset? _focusEnd;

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
            var finished = _greetings.Next(CompanionGreetingKind.FocusComplete, now);
            var action = CompanionActionRules.ForGreetingPreset(CompanionGreetingKind.FocusComplete);
            return new(action.Expression, action.Motion, finished.Text, action.Id,
                CompanionGreetingKind.FocusComplete);
        }
        if (intervalMinutes <= 0 || now < _eligible || !state.ActiveMotionEnabled) return null;

        var tick = await _runtime.TickAsync(new ActivityContext(scene, scene == SceneKind.WatchingVideo, false, false), state);
        _eligible = now.AddMinutes(2);
        if (tick.Expression is not { } expression || tick.Selected is null) return null;
        var kind = tick.Selected.Candidate.Kind;
        CompanionGreetingKind? greetingKind = kind switch
        {
            PetIntentKind.Encourage when scene == SceneKind.SolvingAlgorithm => CompanionGreetingKind.EncourageAlgorithm,
            PetIntentKind.Encourage => CompanionGreetingKind.Encourage,
            PetIntentKind.SuggestRest => CompanionGreetingKind.SuggestRest,
            PetIntentKind.Play => CompanionGreetingKind.Play,
            PetIntentKind.Approach => CompanionGreetingKind.Approach,
            PetIntentKind.Celebrate => CompanionGreetingKind.Celebrate,
            _ => null
        };
        if (greetingKind == null) return null;

        // 大约两个小时没有主动说过话时，优先送上一句符合当下作息的问候；
        // 算法卡点和休息邀请仍使用更具体的话术。
        var dailyDue = now - _lastDailyGreeting >= TimeSpan.FromHours(2);
        var useDaily = dailyDue && kind is not PetIntentKind.SuggestRest &&
            greetingKind != CompanionGreetingKind.EncourageAlgorithm;
        var selectedKind = useDaily
            ? CompanionGreetingPresets.DayMoment(_clock.UtcNow.ToLocalTime().Hour)
            : greetingKind.Value;
        var greeting = _greetings.Next(selectedKind, now);
        if (useDaily) _lastDailyGreeting = now;
        var momentAction = CompanionActionRules.ForGreetingPreset(selectedKind);

        _eligible = now.AddMinutes(Math.Max(30, intervalMinutes));
        return new(momentAction.Expression, momentAction.Motion, greeting.Text, momentAction.Id, selectedKind);
    }
}
