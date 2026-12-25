using Youling.Contracts.Sensing;

namespace Youling.Sense.Scene;

/// <summary>
/// 只依据已经脱敏的内容提示枚举分类，不读取窗口标题、文档、字幕或音频正文。
/// </summary>
public sealed class RuleSceneEvidenceAdapter : ISceneEvidenceAdapter
{
    public string SourceId => "window.hint-rules.v1";

    public ValueTask<IReadOnlyList<SceneEvidenceSignal>> CollectAsync(
        SceneEvidenceContext context,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var window = context.Window;
        var signal = window.ContentHint switch
        {
            WindowContentHint.Document => Create(
                SceneKind.WritingDocument,
                0.78d,
                "window-hint-document",
                now,
                window),
            WindowContentHint.AlgorithmProblem => Create(
                SceneKind.SolvingAlgorithm,
                0.90d,
                "window-hint-algorithm",
                now,
                window),
            WindowContentHint.Programming => Create(
                SceneKind.Programming,
                0.85d,
                "window-hint-programming",
                now,
                window),
            WindowContentHint.Video => Create(
                SceneKind.WatchingVideo,
                0.82d,
                "window-hint-video",
                now,
                window),
            WindowContentHint.Chat => Create(
                SceneKind.CasualConversation,
                0.72d,
                "window-hint-chat",
                now,
                window),
            WindowContentHint.FocusWork => Create(
                SceneKind.FocusedWork,
                0.70d,
                "window-hint-focus",
                now,
                window),
            _ => null
        };
        IReadOnlyList<SceneEvidenceSignal> signals =
            signal is null ? [] : [signal];
        return ValueTask.FromResult(signals);
    }

    private static SceneEvidenceSignal Create(
        SceneKind kind,
        double confidence,
        string evidenceCode,
        DateTimeOffset now,
        WindowActivityObservation window) =>
        new(
            kind,
            confidence,
            "window.hint-rules.v1",
            now,
            window.ExpiresAt,
            evidenceCode);
}

/// <summary>OCR 适配位。未配置本地 OCR 时保持 Unknown，不伪造看见了文字。</summary>
public interface ILocalOcrSceneAdapter
{
    ValueTask<IReadOnlyList<SceneEvidenceSignal>> ReadAsync(
        SceneEvidenceContext context,
        DateTimeOffset now,
        CancellationToken cancellationToken);
}

public sealed class DisabledLocalOcrSceneAdapter : ISceneEvidenceAdapter
{
    public string SourceId => "local-ocr.disabled";

    public ValueTask<IReadOnlyList<SceneEvidenceSignal>> CollectAsync(
        SceneEvidenceContext context,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        _ = context;
        _ = now;
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyList<SceneEvidenceSignal>>([]);
    }
}
