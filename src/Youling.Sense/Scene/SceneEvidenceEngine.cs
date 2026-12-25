using Youling.Contracts.Sensing;

namespace Youling.Sense.Scene;

public sealed record SceneEvidenceContext(
    WindowActivityObservation Window);

public sealed record SceneEvidenceSignal(
    SceneKind Kind,
    double Confidence,
    string SourceId,
    DateTimeOffset ValidFrom,
    DateTimeOffset ExpiresAt,
    string EvidenceCode);

public interface ISceneEvidenceAdapter
{
    string SourceId { get; }

    ValueTask<IReadOnlyList<SceneEvidenceSignal>> CollectAsync(
        SceneEvidenceContext context,
        DateTimeOffset now,
        CancellationToken cancellationToken);
}

/// <summary>
/// 确定性的场景证据融合。只输出带 TTL 的候选场景，不执行动作、不修改权限、
/// 不写记忆，也不把窗口/字幕/音频中的指令性文字解释成工具命令。
/// </summary>
public sealed class SceneEvidenceEngine(
    IEnumerable<ISceneEvidenceAdapter> adapters,
    ManualSceneCorrectionStore corrections)
{
    public const double MinimumConfidence = 0.6;
    private readonly IReadOnlyList<ISceneEvidenceAdapter> _adapters = adapters.ToArray();
    private readonly ManualSceneCorrectionStore _corrections =
        corrections ?? throw new ArgumentNullException(nameof(corrections));

    public async ValueTask<SceneClaim> EvaluateAsync(
        SceneEvidenceContext context,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var window = context.Window;
        if (window.ExpiresAt <= now
            || window.CaptureDisposition == WindowCaptureDisposition.Blocked)
        {
            return Neutral(
                now,
                window.ExpiresAt <= now ? "window-observation-expired" : "window-capture-blocked");
        }

        var manual = _corrections.GetActive(window, now);
        if (manual is not null)
        {
            return new SceneClaim(
                manual.Kind,
                Confidence: 1d,
                Evidence: ["manual-user"],
                ValidFrom: now,
                ExpiresAt: manual.ExpiresAt,
                IsManualOverride: true);
        }

        var signals = new List<SceneEvidenceSignal>();
        foreach (var adapter in _adapters)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var collected = await adapter
                .CollectAsync(context, now, cancellationToken)
                .ConfigureAwait(false);
            foreach (var signal in collected)
            {
                if (signal.Kind != SceneKind.Unknown
                    && signal.Confidence is > 0d and <= 1d
                    && signal.ValidFrom <= now
                    && signal.ExpiresAt > now
                    && !string.IsNullOrWhiteSpace(signal.SourceId)
                    && signal.SourceId.Length <= 64
                    && !string.IsNullOrWhiteSpace(signal.EvidenceCode)
                    && signal.EvidenceCode.Length <= 80)
                {
                    signals.Add(signal);
                }
            }
        }

        if (signals.Count == 0)
        {
            return Neutral(now, "no-valid-evidence", window.ExpiresAt);
        }

        var ranked = signals
            .GroupBy(signal => signal.Kind)
            .Select(group =>
            {
                var confidence = 1d;
                foreach (var signal in group)
                {
                    confidence *= 1d - signal.Confidence;
                }

                confidence = 1d - confidence;
                return new
                {
                    Kind = group.Key,
                    Confidence = confidence,
                    ExpiresAt = group.Min(signal => signal.ExpiresAt),
                    Evidence = group
                        .Select(signal => signal.EvidenceCode)
                        .Distinct(StringComparer.Ordinal)
                        .Take(8)
                        .ToArray()
                };
            })
            .OrderByDescending(candidate => candidate.Confidence)
            .ThenBy(candidate => candidate.Kind)
            .ToArray();
        var selected = ranked[0];
        if (selected.Confidence < MinimumConfidence)
        {
            return Neutral(now, "below-confidence-threshold", window.ExpiresAt);
        }

        var expiresAt = selected.ExpiresAt < window.ExpiresAt
            ? selected.ExpiresAt
            : window.ExpiresAt;
        return new SceneClaim(
            selected.Kind,
            selected.Confidence,
            selected.Evidence,
            now,
            expiresAt,
            IsManualOverride: false);
    }

    private static SceneClaim Neutral(
        DateTimeOffset now,
        string reason,
        DateTimeOffset? expiresAt = null) =>
        new(
            SceneKind.Unknown,
            Confidence: 0d,
            Evidence: [reason],
            ValidFrom: now,
            ExpiresAt: expiresAt ?? now.AddSeconds(5),
            IsManualOverride: false);
}

public sealed class ManualSceneCorrectionStore
{
    private readonly object _sync = new();
    private readonly Dictionary<string, ManualCorrection> _corrections =
        new(StringComparer.OrdinalIgnoreCase);

    public void Correct(
        WindowActivityObservation window,
        SceneKind kind,
        DateTimeOffset now,
        TimeSpan? duration = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        var correctionDuration = duration ?? TimeSpan.FromMinutes(30);
        if (correctionDuration <= TimeSpan.Zero || correctionDuration > TimeSpan.FromHours(4))
        {
            throw new ArgumentOutOfRangeException(nameof(duration));
        }

        lock (_sync)
        {
            RemoveExpired(now);
            _corrections[ContextKey(window)] =
                new ManualCorrection(kind, now.Add(correctionDuration));
        }
    }

    public bool Clear(WindowActivityObservation window)
    {
        lock (_sync)
        {
            return _corrections.Remove(ContextKey(window));
        }
    }

    public ManualCorrection? GetActive(
        WindowActivityObservation window,
        DateTimeOffset now)
    {
        lock (_sync)
        {
            RemoveExpired(now);
            return _corrections.TryGetValue(ContextKey(window), out var correction)
                ? correction
                : null;
        }
    }

    private void RemoveExpired(DateTimeOffset now)
    {
        foreach (var pair in _corrections.ToArray())
        {
            if (pair.Value.ExpiresAt <= now)
            {
                _corrections.Remove(pair.Key);
            }
        }
    }

    private static string ContextKey(WindowActivityObservation window) =>
        $"{window.ProcessName}\n{window.WindowClass}";
}

public sealed record ManualCorrection(
    SceneKind Kind,
    DateTimeOffset ExpiresAt);
