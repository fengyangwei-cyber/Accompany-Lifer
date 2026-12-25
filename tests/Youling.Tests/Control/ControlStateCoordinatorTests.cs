using Youling.Application.Abstractions;
using Youling.Application.Control;
using Youling.Application.Policy;

namespace Youling.Tests.Control;

public sealed class ControlStateCoordinatorTests
{
    [Fact]
    public async Task PauseAndRestart_PreservesRemainingPause()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero));
        var store = new MemoryStore();
        var firstRun = new ControlStateCoordinator(store, clock);

        await firstRun.PauseAsync(TimeSpan.FromHours(1), CancellationToken.None);
        clock.UtcNow += TimeSpan.FromMinutes(20);

        var restartedRun = new ControlStateCoordinator(store, clock);
        await restartedRun.InitializeAsync(CancellationToken.None);

        Assert.True(restartedRun.State.IsPausedAt(clock.UtcNow));
        Assert.Equal(
            TimeSpan.FromMinutes(40),
            restartedRun.State.PausedUntil!.Value - clock.UtcNow);
    }

    [Fact]
    public async Task RestartAfterDeadline_ClearsExpiredPauseAndSavesNormalizedState()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero));
        var store = new MemoryStore();
        var firstRun = new ControlStateCoordinator(store, clock);
        await firstRun.PauseAsync(TimeSpan.FromMinutes(15), CancellationToken.None);

        clock.UtcNow += TimeSpan.FromMinutes(20);
        var restartedRun = new ControlStateCoordinator(store, clock);
        await restartedRun.InitializeAsync(CancellationToken.None);

        Assert.Null(restartedRun.State.PausedUntil);
        Assert.Null(store.State?.PausedUntil);
        Assert.Equal(2, store.SaveCount);
    }

    [Fact]
    public async Task EveryControlChange_IsPersistedImmediately()
    {
        var clock = new TestClock(DateTimeOffset.UnixEpoch);
        var store = new MemoryStore();
        var coordinator = new ControlStateCoordinator(store, clock);

        await coordinator.SetQuietAsync(enabled: true, duration: null, CancellationToken.None);
        await coordinator.SetActiveSpeechAsync(enabled: false, CancellationToken.None);
        await coordinator.SetSafetyResponsesAsync(enabled: false, CancellationToken.None);

        Assert.Equal(3, store.SaveCount);
        Assert.True(store.State?.QuietMode);
        Assert.False(store.State?.ActiveSpeechEnabled);
        Assert.False(store.State?.SafetyResponsesEnabled);
    }

    private sealed class TestClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = now;
    }

    private sealed class MemoryStore : IControlStateStore
    {
        public PetControlState? State { get; private set; }

        public int SaveCount { get; private set; }

        public ValueTask<PetControlState?> LoadAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(State);

        public ValueTask SaveAsync(PetControlState state, CancellationToken cancellationToken)
        {
            State = state;
            SaveCount++;
            return ValueTask.CompletedTask;
        }
    }
}
