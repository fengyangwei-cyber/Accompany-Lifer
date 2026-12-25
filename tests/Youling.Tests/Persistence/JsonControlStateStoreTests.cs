using Youling.Application.Policy;
using Youling.Infrastructure.Local.Controls;

namespace Youling.Tests.Persistence;

public sealed class JsonControlStateStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "youling-tests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveThenLoad_RestoresPauseAndOtherSettings()
    {
        var path = Path.Combine(_directory, "control-state.json");
        using var store = new JsonControlStateStore(path);
        var now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        var machine = new PetControlStateMachine();
        machine.Pause(TimeSpan.FromHours(1), now);
        machine.SetVoiceProactivity(VoiceProactivityLevel.Low);
        machine.SetQuiet(enabled: true, TimeSpan.FromMinutes(15), now);

        await store.SaveAsync(machine.State, CancellationToken.None);
        var restored = await store.LoadAsync(CancellationToken.None);

        Assert.Equal(machine.State, restored);
        Assert.NotNull(restored);
        Assert.True(restored.IsPausedAt(now + TimeSpan.FromMinutes(30)));
    }

    [Fact]
    public async Task Load_ReturnsNullWhenThisUserHasNoSavedState()
    {
        using var store = new JsonControlStateStore(Path.Combine(_directory, "missing.json"));

        var restored = await store.LoadAsync(CancellationToken.None);

        Assert.Null(restored);
    }

    [Fact]
    public async Task Save_ReplacesPreviousDocumentWithoutLeavingTemporaryFiles()
    {
        var path = Path.Combine(_directory, "control-state.json");
        using var store = new JsonControlStateStore(path);
        var first = PetControlState.Default with { QuietMode = true };
        var second = PetControlState.Default with { ActiveSpeechEnabled = false };

        await store.SaveAsync(first, CancellationToken.None);
        await store.SaveAsync(second, CancellationToken.None);

        var restored = await store.LoadAsync(CancellationToken.None);
        Assert.Equal(second, restored);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public async Task Load_RejectsUnsupportedSchemaInsteadOfGuessing()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "control-state.json");
        await File.WriteAllTextAsync(
            path,
            """{"schemaVersion":999,"state":{}}""",
            CancellationToken.None);
        using var store = new JsonControlStateStore(path);

        await Assert.ThrowsAsync<InvalidDataException>(
            async () => await store.LoadAsync(CancellationToken.None));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
