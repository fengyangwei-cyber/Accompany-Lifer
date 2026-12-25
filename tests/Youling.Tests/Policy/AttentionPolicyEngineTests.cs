using Youling.Application.Policy;
using Youling.Contracts.Decisions;
using Youling.Contracts.Sensing;

namespace Youling.Tests.Policy;

public sealed class AttentionPolicyEngineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
    private readonly AttentionPolicyEngine _engine = new();

    [Fact]
    public async Task Pause_DeniesEveryNonSafetyIntent()
    {
        var control = PetControlStateMachineWithPause();
        var candidate = Candidate(PetIntentKind.Play);

        var decision = await _engine.DecideAsync(
            candidate,
            PolicyContext.Calm(control: control),
            CancellationToken.None);

        Assert.Equal(PolicyOutcome.Deny, decision.Outcome);
        Assert.Equal("user_paused", decision.ReasonCode);
    }

    [Fact]
    public async Task ImmediateRisk_AllowsProtectionWhenSafetyResponseIsEnabled()
    {
        var candidate = Candidate(PetIntentKind.Protect);

        var decision = await _engine.DecideAsync(
            candidate,
            PolicyContext.Calm(SceneKind.SelfHarmRisk),
            CancellationToken.None);

        Assert.Equal(PolicyOutcome.Allow, decision.Outcome);
        Assert.Equal("safety_response_enabled", decision.ReasonCode);
    }

    [Fact]
    public async Task ImmediateRisk_RespectsIndependentSafetyResponseSwitch()
    {
        var control = PetControlState.Default with { SafetyResponsesEnabled = false };
        var candidate = Candidate(PetIntentKind.Protect);

        var decision = await _engine.DecideAsync(
            candidate,
            PolicyContext.Calm(SceneKind.SelfHarmRisk, control),
            CancellationToken.None);

        Assert.Equal(PolicyOutcome.Deny, decision.Outcome);
        Assert.Equal("safety_responses_disabled", decision.ReasonCode);
    }

    [Fact]
    public async Task QuietMode_DeniesPlayButAllowsSilentObservation()
    {
        var control = PetControlState.Default with { QuietMode = true };
        var context = PolicyContext.Calm(control: control);

        var play = await _engine.DecideAsync(Candidate(PetIntentKind.Play), context, CancellationToken.None);
        var observation = await _engine.DecideAsync(Candidate(PetIntentKind.Observe), context, CancellationToken.None);

        Assert.Equal(PolicyOutcome.Deny, play.Outcome);
        Assert.Equal(PolicyOutcome.AllowSilently, observation.Outcome);
    }

    [Fact]
    public async Task FocusedScene_DeniesPlayWithoutDependingOnTheModel()
    {
        var context = PolicyContext.Calm(SceneKind.FocusedWork);

        var decision = await _engine.DecideAsync(
            Candidate(PetIntentKind.Play),
            context,
            CancellationToken.None);

        Assert.Equal(PolicyOutcome.Deny, decision.Outcome);
        Assert.Equal("scene_attention_budget", decision.ReasonCode);
    }

    [Fact]
    public async Task DisabledProactiveSpeech_DeniesEncouragement()
    {
        var control = PetControlState.Default with
        {
            VoiceProactivity = VoiceProactivityLevel.Off
        };

        var decision = await _engine.DecideAsync(
            Candidate(PetIntentKind.Encourage),
            PolicyContext.Calm(control: control),
            CancellationToken.None);

        Assert.Equal(PolicyOutcome.Deny, decision.Outcome);
        Assert.Equal("proactive_speech_disabled", decision.ReasonCode);
    }

    [Fact]
    public async Task RecentExecution_DelaysRepeatedIntent()
    {
        var history = new Dictionary<PetIntentKind, IntentHistory>
        {
            [PetIntentKind.Play] = new(Now - TimeSpan.FromMinutes(2), null, 0)
        };
        var context = PolicyContext.Calm() with { History = history };

        var decision = await _engine.DecideAsync(
            Candidate(PetIntentKind.Play),
            context,
            CancellationToken.None);

        Assert.Equal(PolicyOutcome.Delay, decision.Outcome);
        Assert.Equal("cooldown_active", decision.ReasonCode);
    }

    [Fact]
    public async Task ConsecutiveDeclines_ExtendTheCooldown()
    {
        var history = new Dictionary<PetIntentKind, IntentHistory>
        {
            [PetIntentKind.Play] = new(
                null,
                Now - TimeSpan.FromMinutes(30),
                ConsecutiveDeclines: 2)
        };
        var context = PolicyContext.Calm() with { History = history };

        var decision = await _engine.DecideAsync(
            Candidate(PetIntentKind.Play),
            context,
            CancellationToken.None);

        Assert.Equal(PolicyOutcome.Delay, decision.Outcome);
    }

    [Fact]
    public async Task CancelledDecision_IsNotSwallowed()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(
            async () => await _engine.DecideAsync(
                Candidate(PetIntentKind.Observe),
                PolicyContext.Calm(),
                cancellation.Token));
    }

    private static PetControlState PetControlStateMachineWithPause()
    {
        var machine = new PetControlStateMachine();
        return machine.Pause(TimeSpan.FromHours(1), Now);
    }

    private static IntentCandidate Candidate(PetIntentKind kind) =>
        new(Guid.Parse("11111111-1111-1111-1111-111111111111"), kind, 0.5, Now, "test");
}

