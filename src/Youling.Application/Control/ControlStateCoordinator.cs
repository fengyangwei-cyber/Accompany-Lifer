using Youling.Application.Abstractions;
using Youling.Application.Policy;

namespace Youling.Application.Control;

/// <summary>
/// 将纯控制状态机与用户设置存储连接起来，保证每次控制变化立即持久化。
/// </summary>
public sealed class ControlStateCoordinator
{
    private readonly IControlStateStore _store;
    private readonly IClock _clock;
    private PetControlStateMachine _machine = new();

    public ControlStateCoordinator(IControlStateStore store, IClock clock)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public PetControlState State => _machine.State;

    public async ValueTask InitializeAsync(CancellationToken cancellationToken)
    {
        var restored = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (restored is null)
        {
            return;
        }

        _machine = new PetControlStateMachine(restored);
        var beforeExpiration = _machine.State;
        var normalized = _machine.NormalizeExpired(_clock.UtcNow);
        if (normalized != beforeExpiration)
        {
            await _store.SaveAsync(normalized, cancellationToken).ConfigureAwait(false);
        }
    }

    public ValueTask PauseAsync(TimeSpan duration, CancellationToken cancellationToken) =>
        CommitAsync(_machine.Pause(duration, _clock.UtcNow), cancellationToken);

    public ValueTask PauseUntilAsync(DateTimeOffset until, CancellationToken cancellationToken) =>
        CommitAsync(_machine.PauseUntil(until, _clock.UtcNow), cancellationToken);

    public ValueTask ResumeAsync(CancellationToken cancellationToken) =>
        CommitAsync(_machine.Resume(), cancellationToken);

    public ValueTask SetQuietAsync(
        bool enabled,
        TimeSpan? duration,
        CancellationToken cancellationToken) =>
        CommitAsync(_machine.SetQuiet(enabled, duration, _clock.UtcNow), cancellationToken);

    public ValueTask SetActiveMotionAsync(bool enabled, CancellationToken cancellationToken) =>
        CommitAsync(_machine.SetActiveMotion(enabled), cancellationToken);

    public ValueTask SetActiveSpeechAsync(bool enabled, CancellationToken cancellationToken) =>
        CommitAsync(_machine.SetActiveSpeech(enabled), cancellationToken);

    public ValueTask SetVoiceProactivityAsync(
        VoiceProactivityLevel level,
        CancellationToken cancellationToken) =>
        CommitAsync(_machine.SetVoiceProactivity(level), cancellationToken);

    public ValueTask SetSafetyResponsesAsync(bool enabled, CancellationToken cancellationToken) =>
        CommitAsync(_machine.SetSafetyResponses(enabled), cancellationToken);

    private async ValueTask CommitAsync(PetControlState state, CancellationToken cancellationToken)
    {
        await _store.SaveAsync(state, cancellationToken).ConfigureAwait(false);
    }
}

