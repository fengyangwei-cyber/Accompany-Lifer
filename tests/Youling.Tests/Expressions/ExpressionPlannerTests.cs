using Youling.Application.Expressions;
using Youling.Application.Life;
using Youling.Application.Policy;
using Youling.Contracts.Decisions;
using Youling.Contracts.Sensing;

namespace Youling.Tests.Expressions;

public sealed class ExpressionPlannerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
    private readonly ExpressionPlanner _planner = new();

    [Fact]
    public void WritingProfile_ForbidsProactiveSpeechAndBubbles()
    {
        var profile = new SceneExperienceDirector().ProfileFor(
            new ActivityContext(SceneKind.WritingDocument, false, false, false));

        Assert.False(profile.AllowProactiveSpeech);
        Assert.True(profile.KeepOffTextEditingArea);
        Assert.Equal(BubblePolicy.None, profile.DefaultBubblePolicy);
    }

    [Fact]
    public void WatchingWhilePlaying_DoesNotAllowDiscussion()
    {
        var profile = new SceneExperienceDirector().ProfileFor(
            new ActivityContext(SceneKind.WatchingVideo, true, false, false));

        Assert.False(profile.AllowDiscussionDuringPlayback);
        Assert.False(profile.AllowProactiveSpeech);
        Assert.Equal(BubblePolicy.None, profile.DefaultBubblePolicy);
    }

    [Fact]
    public void SeriousSafety_OverridesHappyIntentAndDisablesMotionWhenRequested()
    {
        var control = PetControlState.Default with { ActiveMotionEnabled = false };
        var plan = _planner.Create(
            Candidate(PetIntentKind.Play),
            new ActivityContext(SceneKind.HarmToOtherRisk, false, false, false),
            control);

        Assert.True(plan.IsSafetyMode);
        Assert.Equal(PetExpression.Serious, plan.Expression);
        Assert.Equal(PetMotionCue.None, plan.Motion);
    }

    [Fact]
    public void ReducedMotion_RemovesMotionButKeepsCaringExpression()
    {
        var control = PetControlState.Default with { ActiveMotionEnabled = false };

        var plan = _planner.Create(
            Candidate(PetIntentKind.Approach),
            new ActivityContext(SceneKind.CasualConversation, false, false, false),
            control);

        Assert.Equal(PetExpression.Caring, plan.Expression);
        Assert.Equal(PetMotionCue.None, plan.Motion);
        Assert.True(plan.AllowProactiveSpeech);
    }

    [Fact]
    public void DisabledSpeech_RemovesSpeechPermission()
    {
        var control = PetControlState.Default with { ActiveSpeechEnabled = false };

        var plan = _planner.Create(
            Candidate(PetIntentKind.Encourage),
            new ActivityContext(SceneKind.SolvingAlgorithm, false, false, true),
            control);

        Assert.False(plan.AllowProactiveSpeech);
        Assert.Equal(PetExpression.Caring, plan.Expression);
    }

    private static IntentCandidate Candidate(PetIntentKind kind) =>
        new(Guid.NewGuid(), kind, 0.8, Now, "test");
}

