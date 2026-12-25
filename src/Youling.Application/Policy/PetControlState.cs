namespace Youling.Application.Policy;

public enum VoiceProactivityLevel
{
    Off,
    ImportantOnly,
    Low,
    Normal
}

/// <summary>
/// 用户可控制的本机状态。采集能力和实际工作状态必须另行由感知进程确认。
/// </summary>
public sealed record PetControlState(
    bool ActiveMotionEnabled,
    bool ActiveSpeechEnabled,
    bool QuietMode,
    DateTimeOffset? PausedUntil,
    DateTimeOffset? QuietUntil,
    VoiceProactivityLevel VoiceProactivity,
    bool SafetyResponsesEnabled)
{
    public static PetControlState Default { get; } = new(
        ActiveMotionEnabled: true,
        ActiveSpeechEnabled: true,
        QuietMode: false,
        PausedUntil: null,
        QuietUntil: null,
        VoiceProactivity: VoiceProactivityLevel.Normal,
        SafetyResponsesEnabled: true);

    public bool IsPausedAt(DateTimeOffset now) =>
        PausedUntil is { } pausedUntil && pausedUntil > now;

    public bool IsQuietAt(DateTimeOffset now) =>
        QuietMode || (QuietUntil is { } quietUntil && quietUntil > now);
}

/// <summary>
/// 纯控制状态机。它不采集、不发声、不调度动作，只计算用户的控制意图。
/// </summary>
public sealed class PetControlStateMachine
{
    public PetControlStateMachine(PetControlState? initialState = null)
    {
        State = initialState ?? PetControlState.Default;
    }

    public PetControlState State { get; private set; }

    public PetControlState Pause(TimeSpan duration, DateTimeOffset now)
    {
        if (duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), "Pause duration must be positive.");
        }

        var candidate = now + duration;
        var pausedUntil = State.PausedUntil is { } existing && existing > candidate
            ? existing
            : candidate;

        State = State with { PausedUntil = pausedUntil };
        return State;
    }

    public PetControlState PauseUntil(DateTimeOffset until, DateTimeOffset now)
    {
        if (until <= now)
        {
            throw new ArgumentOutOfRangeException(nameof(until), "Pause end must be in the future.");
        }

        State = State with { PausedUntil = until };
        return State;
    }

    public PetControlState Resume()
    {
        State = State with { PausedUntil = null };
        return State;
    }

    public PetControlState SetQuiet(bool enabled, TimeSpan? duration, DateTimeOffset now)
    {
        if (duration is { } value && value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), "Quiet duration must be positive.");
        }

        State = enabled
            ? State with { QuietMode = duration is null, QuietUntil = duration is null ? null : now + duration }
            : State with { QuietMode = false, QuietUntil = null };
        return State;
    }

    public PetControlState SetActiveMotion(bool enabled)
    {
        State = State with { ActiveMotionEnabled = enabled };
        return State;
    }

    public PetControlState SetActiveSpeech(bool enabled)
    {
        State = State with { ActiveSpeechEnabled = enabled };
        return State;
    }

    public PetControlState SetVoiceProactivity(VoiceProactivityLevel level)
    {
        State = State with { VoiceProactivity = level };
        return State;
    }

    public PetControlState SetSafetyResponses(bool enabled)
    {
        State = State with { SafetyResponsesEnabled = enabled };
        return State;
    }

    public PetControlState NormalizeExpired(DateTimeOffset now)
    {
        State = State with
        {
            PausedUntil = State.PausedUntil is { } pausedUntil && pausedUntil > now ? pausedUntil : null,
            QuietUntil = State.QuietUntil is { } quietUntil && quietUntil > now ? quietUntil : null
        };
        return State;
    }
}
