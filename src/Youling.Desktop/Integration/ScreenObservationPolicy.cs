using Youling.Contracts.Sensing;

namespace Youling.Desktop.Integration;

internal sealed record ScreenCadence(TimeSpan Interval, int MaximumSends, double ChangePercent);

/// <summary>
/// 屏幕共看的节奏只由结构化场景决定，不把画面内容、标题或用户输入写入策略层。
/// 看剧需要跟得上情节和笑点；文档、编程和专注工作降低截图上云频率。
/// </summary>
internal static class ScreenObservationPolicy
{
    public static ScreenCadence For(SceneKind scene) => scene switch
    {
        SceneKind.WatchingVideo => new(TimeSpan.FromSeconds(14), 12, 4d),
        SceneKind.CasualConversation => new(TimeSpan.FromSeconds(24), 8, 8d),
        SceneKind.WritingDocument or SceneKind.Programming or SceneKind.SolvingAlgorithm
            or SceneKind.FocusedWork => new(TimeSpan.FromSeconds(75), 4, 12d),
        _ => new(TimeSpan.FromSeconds(40), 5, 8d)
    };

    public static string Label(SceneKind scene) => scene switch
    {
        SceneKind.WatchingVideo => "看剧 · 跟情节",
        SceneKind.CasualConversation => "交流 · 适度接话",
        SceneKind.WritingDocument => "写文档 · 低频安静",
        SceneKind.Programming => "编程 · 低频安静",
        SceneKind.SolvingAlgorithm => "解题 · 低频等待",
        SceneKind.FocusedWork => "工作 · 低频安静",
        _ => "判断场景 · 适中"
    };

    public static SceneKind Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "video" or "watching" => SceneKind.WatchingVideo,
        "document" or "writing" => SceneKind.WritingDocument,
        "programming" or "code" => SceneKind.Programming,
        "algorithm" or "solving" => SceneKind.SolvingAlgorithm,
        "conversation" or "chat" => SceneKind.CasualConversation,
        "work" or "focus" => SceneKind.FocusedWork,
        _ => SceneKind.Unknown
    };
}
