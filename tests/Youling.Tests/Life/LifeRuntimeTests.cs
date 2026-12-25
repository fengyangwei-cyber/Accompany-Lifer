using Youling.Application.Life;
using Youling.Contracts.Decisions;
using Youling.Contracts.Sensing;
using Youling.Domain.Life;

namespace Youling.Tests.Life;

public sealed class LifeRuntimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Advance_RejectsNegativeElapsedTime()
    {
        var runtime = new LifeRuntime();

        Assert.Throws<ArgumentOutOfRangeException>(() => runtime.Advance(TimeSpan.FromSeconds(-1)));
    }

    [Fact]
    public void Advance_RestoresEnergyWithoutPunishingAbsence()
    {
        var initial = new LifeState(0.1, 0.2, 0.1, 0.6, 0.45);
        var runtime = new LifeRuntime(initial);

        runtime.Advance(TimeSpan.FromHours(8));
        var afterAbsence = runtime.State;

        Assert.True(afterAbsence.Energy > initial.Energy);
        Assert.True(afterAbsence.Curiosity > initial.Curiosity);
        Assert.True(afterAbsence.Playfulness > initial.Playfulness);
        Assert.Equal(initial.SenseOfSafety, afterAbsence.SenseOfSafety);
        Assert.Equal(initial.Closeness, afterAbsence.Closeness);
        Assert.InRange(afterAbsence.Energy, 0, 1);
        Assert.InRange(afterAbsence.Curiosity, 0, 1);
        Assert.InRange(afterAbsence.Playfulness, 0, 1);
    }

    [Fact]
    public void GenerateCandidates_IsDeterministicForSameInput()
    {
        var first = new LifeRuntime();
        var second = new LifeRuntime();

        var firstResult = first.GenerateCandidates(
            SceneKind.Unknown,
            primaryContentPlaying: false,
            userPausedAfterFailure: false,
            Now);
        var secondResult = second.GenerateCandidates(
            SceneKind.Unknown,
            primaryContentPlaying: false,
            userPausedAfterFailure: false,
            Now);

        Assert.Equal(firstResult, secondResult);
    }

    [Theory]
    [InlineData(SceneKind.SelfHarmRisk)]
    [InlineData(SceneKind.HarmToOtherRisk)]
    public void GenerateCandidates_RiskSceneOnlyProducesSeriousResponses(SceneKind scene)
    {
        var runtime = new LifeRuntime();

        var candidates = runtime.GenerateCandidates(
            scene,
            primaryContentPlaying: false,
            userPausedAfterFailure: false,
            Now);

        Assert.Equal(
            new[] { PetIntentKind.KeepDistance, PetIntentKind.Protect },
            candidates.Select(candidate => candidate.Kind).Order());
    }

    [Fact]
    public void GenerateCandidates_FocusedWorkDoesNotProposePlay()
    {
        var runtime = new LifeRuntime(new LifeState(0.8, 0.9, 0.95, 0.8, 0.8));

        var candidates = runtime.GenerateCandidates(
            SceneKind.FocusedWork,
            primaryContentPlaying: true,
            userPausedAfterFailure: false,
            Now);

        Assert.DoesNotContain(candidates, candidate => candidate.Kind == PetIntentKind.Play);
        Assert.Contains(candidates, candidate => candidate.Kind == PetIntentKind.QuietCompanionship);
    }

    [Fact]
    public void GenerateCandidates_AlgorithmPauseAddsEncouragement()
    {
        var runtime = new LifeRuntime();

        var withoutPause = runtime.GenerateCandidates(
            SceneKind.SolvingAlgorithm,
            primaryContentPlaying: false,
            userPausedAfterFailure: false,
            Now);
        var withPause = runtime.GenerateCandidates(
            SceneKind.SolvingAlgorithm,
            primaryContentPlaying: false,
            userPausedAfterFailure: true,
            Now);

        Assert.DoesNotContain(withoutPause, candidate => candidate.Kind == PetIntentKind.Encourage);
        Assert.Contains(withPause, candidate => candidate.Kind == PetIntentKind.Encourage);
    }
}

