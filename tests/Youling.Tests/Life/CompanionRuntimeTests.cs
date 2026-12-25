using Youling.Application.Abstractions;
using Youling.Application.Expressions;
using Youling.Application.Life;
using Youling.Application.Policy;
using Youling.Contracts.Decisions;
using Youling.Contracts.Sensing;

namespace Youling.Tests.Life;

public sealed class CompanionRuntimeTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task FocusedWork_SelectsSilentCompanionshipAndNoSpeech()
    {
        var runtime = Runtime(Start);

        var tick = await runtime.TickAsync(
            new ActivityContext(SceneKind.FocusedWork, false, false, false),
            PetControlState.Default);

        Assert.True(
            tick.Selected?.Candidate.Kind == PetIntentKind.QuietCompanionship,
            string.Join(
                "; ",
                tick.Evaluated.Select(item =>
                    $"{item.Candidate.Kind}:{item.Candidate.Urgency:0.00}:{item.Decision.Outcome}:{item.Decision.ReasonCode}")));
        Assert.Equal(PolicyOutcome.Allow, tick.Selected?.Decision.Outcome);
        Assert.False(tick.Expression?.AllowProactiveSpeech);
        Assert.Equal(BubblePolicy.None, tick.Expression?.BubblePolicy);
    }

    [Fact]
    public async Task RiskScene_SelectedExpressionStopsPlayfulness()
    {
        var runtime = Runtime(Start);

        var tick = await runtime.TickAsync(
            new ActivityContext(SceneKind.SelfHarmRisk, false, false, false),
            PetControlState.Default);

        Assert.Equal(PetIntentKind.Protect, tick.Selected?.Candidate.Kind);
        Assert.True(tick.Expression?.IsSafetyMode);
        Assert.Equal(PetExpression.Serious, tick.Expression?.Expression);
        Assert.Equal(PetMotionCue.SeriousSit, tick.Expression?.Motion);
        Assert.Equal(BubblePolicy.PersistentSafetyCard, tick.Expression?.BubblePolicy);
    }

    [Fact]
    public async Task PausedControl_ProducesNoPlan()
    {
        var machine = new PetControlStateMachine();
        var paused = machine.Pause(TimeSpan.FromHours(1), Start);
        var runtime = Runtime(Start);

        var tick = await runtime.TickAsync(
            new ActivityContext(SceneKind.Unknown, false, false, false),
            paused);

        Assert.Null(tick.Selected);
        Assert.Null(tick.Expression);
        Assert.All(tick.Evaluated, item => Assert.Equal(PolicyOutcome.Deny, item.Decision.Outcome));
    }

    [Fact]
    public async Task DecliningPlay_MarksRepeatedPlayAsDelayAndMovesToLessIntrusiveIntent()
    {
        var clock = new TestClock(Start);
        var runtime = Runtime(clock);
        var context = new ActivityContext(SceneKind.Unknown, false, false, false);
        var first = await runtime.TickAsync(context, PetControlState.Default);
        Assert.Equal(PetIntentKind.Play, first.Selected?.Candidate.Kind);

        runtime.ApplyFeedback(IntentFeedback.Declined, clock.UtcNow);
        clock.UtcNow += TimeSpan.FromMinutes(1);
        var second = await runtime.TickAsync(context, PetControlState.Default);

        var repeatedPlay = second.Evaluated.Single(item => item.Candidate.Kind == PetIntentKind.Play);
        Assert.Equal(PolicyOutcome.Delay, repeatedPlay.Decision.Outcome);
        Assert.NotEqual(PetIntentKind.Play, second.Selected?.Candidate.Kind);
    }

    [Fact]
    public async Task SimulatingFiveDays_DoesNotCreateNotificationStorm()
    {
        var clock = new TestClock(Start);
        var runtime = Runtime(clock);
        var selectedCount = 0;
        var context = new ActivityContext(SceneKind.Unknown, false, false, false);

        for (var hour = 0; hour < 24 * 5; hour++)
        {
            var tick = await runtime.TickAsync(context, PetControlState.Default);
            if (tick.Selected?.Decision.Outcome == PolicyOutcome.Allow)
            {
                selectedCount++;
                runtime.ApplyFeedback(IntentFeedback.Ignored, clock.UtcNow);
            }

            clock.UtcNow += TimeSpan.FromHours(1);
        }

        Assert.InRange(selectedCount, 1, 80);
        Assert.True(runtime.State.Energy > 0.6);
    }

    [Fact]
    public void Care_ImprovesStateWithinBoundsWithoutChangingEnergyPenalty()
    {
        var runtime = Runtime(Start);
        var before = runtime.State;

        var after = runtime.ReceiveCare(closenessDelta: 0.1, safetyDelta: 0.05);

        Assert.Equal(before.Closeness + 0.1, after.Closeness, 6);
        Assert.Equal(before.SenseOfSafety + 0.05, after.SenseOfSafety, 6);
        Assert.Equal(before.Energy, after.Energy);
    }

    private static CompanionRuntime Runtime(DateTimeOffset now) =>
        Runtime(new TestClock(now));

    private static CompanionRuntime Runtime(TestClock clock) =>
        new(
            new LifeRuntime(),
            new AttentionPolicyEngine(),
            new ExpressionPlanner(),
            clock);

    private sealed class TestClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = now;
    }
}

