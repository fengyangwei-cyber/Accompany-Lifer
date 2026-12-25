using Youling.Contracts.Sensing;
using Youling.Sense.Screen;

namespace Youling.Sense.Scene;

/// <summary>
/// 消费 B2 的结构化窗口观察并维护最近场景候选。没有动作执行或记忆写入出口。
/// </summary>
public sealed class SceneEvidenceRuntime(
    WindowActivityObservationStore observations,
    SceneEvidenceEngine engine,
    Func<DateTimeOffset>? clock = null)
{
    private readonly WindowActivityObservationStore _observations =
        observations ?? throw new ArgumentNullException(nameof(observations));
    private readonly SceneEvidenceEngine _engine =
        engine ?? throw new ArgumentNullException(nameof(engine));
    private readonly Func<DateTimeOffset> _clock =
        clock ?? (() => DateTimeOffset.UtcNow);
    private readonly object _sync = new();
    private SceneClaim? _latest;
    private long _evaluated;

    public long EvaluatedCount => Interlocked.Read(ref _evaluated);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await foreach (var observation in _observations.Reader
                           .ReadAllAsync(cancellationToken)
                           .ConfigureAwait(false))
        {
            var now = _clock();
            var claim = await _engine
                .EvaluateAsync(new SceneEvidenceContext(observation), now, cancellationToken)
                .ConfigureAwait(false);
            lock (_sync)
            {
                _latest = claim;
            }

            Interlocked.Increment(ref _evaluated);
        }
    }

    public bool TryGetLatest(DateTimeOffset now, out SceneClaim? claim)
    {
        lock (_sync)
        {
            claim = _latest is not null && _latest.ExpiresAt > now
                ? _latest
                : null;
            return claim is not null;
        }
    }
}

public sealed record SceneEvidenceSmokeResult(
    SceneKind Kind,
    double Confidence,
    bool IsManualOverride,
    bool HasValidTtl,
    long WindowObservations);

public static class SceneEvidenceSmokeRunner
{
    public static async ValueTask<SceneEvidenceSmokeResult> RunAsync(
        Youling.Sense.Capabilities.CapabilityLeaseCoordinator coordinator,
        WindowActivityObservationStore observations,
        SceneEvidenceEngine engine,
        CancellationToken cancellationToken = default)
    {
        var smoke = await WindowEvidenceSmokeRunner
            .RunAsync(coordinator, observations, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        if (!observations.TryGetLatest(now, out var observation)
            || observation is null)
        {
            return new(
                SceneKind.Unknown,
                Confidence: 0d,
                IsManualOverride: false,
                HasValidTtl: false,
                smoke.Observations);
        }

        var claim = await engine
            .EvaluateAsync(new SceneEvidenceContext(observation), now, cancellationToken)
            .ConfigureAwait(false);
        return new(
            claim.Kind,
            claim.Confidence,
            claim.IsManualOverride,
            claim.ExpiresAt > now,
            smoke.Observations);
    }
}
