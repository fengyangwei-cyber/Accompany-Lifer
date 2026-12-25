using Youling.Application.Policy;

namespace Youling.Tests.Policy;

public sealed class PetControlStateMachineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Default_LeavesSensitiveCapabilitiesOutOfThisStateAndHonorsSafetyResponses()
    {
        var state = PetControlState.Default;

        Assert.False(state.IsPausedAt(Now));
        Assert.False(state.IsQuietAt(Now));
        Assert.True(state.SafetyResponsesEnabled);
        Assert.Equal(VoiceProactivityLevel.Normal, state.VoiceProactivity);
    }

    [Fact]
    public void Pause_KeepsTheLongerExistingDeadline()
    {
        var machine = new PetControlStateMachine();
        machine.Pause(TimeSpan.FromHours(2), Now);

        var state = machine.Pause(TimeSpan.FromMinutes(15), Now + TimeSpan.FromMinutes(5));

        Assert.Equal(Now.AddHours(2), state.PausedUntil);
        Assert.True(state.IsPausedAt(Now + TimeSpan.FromMinutes(60)));
    }

    [Fact]
    public void Pause_RejectsNonPositiveDuration()
    {
        var machine = new PetControlStateMachine();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => machine.Pause(TimeSpan.Zero, Now));
    }

    [Fact]
    public void TimedQuiet_ExpiresWithoutChangingPermanentQuietPreference()
    {
        var machine = new PetControlStateMachine();
        machine.SetQuiet(enabled: true, TimeSpan.FromMinutes(15), Now);

        var before = machine.State;
        var after = machine.NormalizeExpired(Now + TimeSpan.FromMinutes(16));

        Assert.True(before.IsQuietAt(Now + TimeSpan.FromMinutes(10)));
        Assert.False(after.IsQuietAt(Now + TimeSpan.FromMinutes(16)));
        Assert.Null(after.QuietUntil);
    }

    [Fact]
    public void Resume_ClearsPauseButKeepsOtherSettings()
    {
        var machine = new PetControlStateMachine();
        machine.SetVoiceProactivity(VoiceProactivityLevel.ImportantOnly);
        machine.Pause(TimeSpan.FromHours(1), Now);

        var state = machine.Resume();

        Assert.Null(state.PausedUntil);
        Assert.Equal(VoiceProactivityLevel.ImportantOnly, state.VoiceProactivity);
    }
}

