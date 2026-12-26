using Youling.Application.Expressions;

namespace Youling.Application.Life;

public enum CompanionActionId
{
    None,
    LanternGreeting,
    QuietReading,
    HeadphoneDance,
    NightPatrol,
    BubbleWish,
    SeaBreeze,
    StarlightCheer,
    LuckyTide,
    Goodnight,
    Daydream
}

/// <summary>
/// 桌宠与小剧场的公共动作契约。桌面窗口、自动陪伴和测试都通过同一个标识找到动作和配套台词。
/// </summary>
public sealed record CompanionActionPreset(
    CompanionActionId Id,
    string Key,
    string Title,
    string Glyph,
    string Tagline,
    string Accent,
    PetExpression Expression,
    PetMotionCue Motion,
    double DurationSeconds);

public static class CompanionActionPresets
{
    public static IReadOnlyList<CompanionActionPreset> All { get; } =
    [
        new(CompanionActionId.LanternGreeting, "lantern-greeting", "提灯问好", "灯",
            "晃着小灯，认真和你打招呼。", "#F3B653",
            PetExpression.Happy, PetMotionCue.Play, 4.8),
        new(CompanionActionId.QuietReading, "quiet-reading", "灯下读一页", "书",
            "把海风翻成一页慢时光。", "#67B6B1",
            PetExpression.Focused, PetMotionCue.Settle, 6.2),
        new(CompanionActionId.HeadphoneDance, "headphone-dance", "海盐耳机舞", "舞",
            "戴好耳机，跟着节拍摇一摇。", "#DF86A6",
            PetExpression.Happy, PetMotionCue.Breathe, 7.68),
        new(CompanionActionId.NightPatrol, "night-patrol", "夜航巡游", "航",
            "提着灯，沿海面巡一小圈。", "#769CE0",
            PetExpression.Curious, PetMotionCue.Observe, 5.4),
        new(CompanionActionId.BubbleWish, "bubble-wish", "把愿望吹成泡泡", "泡",
            "一串泡泡，托起今天的小心愿。", "#68BFE2",
            PetExpression.Curious, PetMotionCue.Observe, 5.5),
        new(CompanionActionId.SeaBreeze, "sea-breeze", "迎着海风冲浪", "风",
            "让海浪替你松开肩膀。", "#58B99F",
            PetExpression.Happy, PetMotionCue.Play, 4.6),
        new(CompanionActionId.StarlightCheer, "starlight-cheer", "给你放颗小星星", "星",
            "今天也值得被好好夸一句。", "#EBA2CC",
            PetExpression.Happy, PetMotionCue.Play, 4.9),
        new(CompanionActionId.LuckyTide, "lucky-tide", "捞到一枚好运", "运",
            "潮水退下去，好运留下来。", "#EF9565",
            PetExpression.Happy, PetMotionCue.Play, 4.8),
        new(CompanionActionId.Goodnight, "goodnight", "晚安，收灯啦", "夜",
            "灯光调暗，把今天轻轻收好。", "#848FD3",
            PetExpression.Sleepy, PetMotionCue.Rest, 6.4),
        new(CompanionActionId.Daydream, "daydream", "枕着鲸歌发呆", "梦",
            "什么都不做，也可以是一小会儿正事。", "#76A4C5",
            PetExpression.Caring, PetMotionCue.Settle, 6.5)
    ];

    public static CompanionActionPreset? Find(CompanionActionId id) =>
        All.FirstOrDefault(item => item.Id == id);

    public static CompanionActionPreset Get(CompanionActionId id) =>
        Find(id) ?? throw new ArgumentOutOfRangeException(nameof(id));
}

/// <summary>
/// 自动陪伴的单一规则表：先选问候语境，再由这里决定同一时刻展示哪一幕动作。
/// 时段、意图、专注结束和工作场景共享这张表，避免台词说“休息”却触发庆祝动作。
/// </summary>
public static class CompanionActionRules
{
    public static CompanionActionId ForGreeting(CompanionGreetingKind kind) => kind switch
    {
        CompanionGreetingKind.Morning => CompanionActionId.LanternGreeting,
        CompanionGreetingKind.Noon => CompanionActionId.SeaBreeze,
        CompanionGreetingKind.Afternoon => CompanionActionId.StarlightCheer,
        CompanionGreetingKind.Evening => CompanionActionId.NightPatrol,
        CompanionGreetingKind.LateNight => CompanionActionId.Goodnight,
        CompanionGreetingKind.Encourage => CompanionActionId.StarlightCheer,
        CompanionGreetingKind.EncourageAlgorithm => CompanionActionId.BubbleWish,
        CompanionGreetingKind.SuggestRest => CompanionActionId.SeaBreeze,
        CompanionGreetingKind.Play => CompanionActionId.BubbleWish,
        CompanionGreetingKind.Approach => CompanionActionId.Daydream,
        CompanionGreetingKind.Celebrate => CompanionActionId.LuckyTide,
        CompanionGreetingKind.FocusComplete => CompanionActionId.SeaBreeze,
        CompanionGreetingKind.Programming => CompanionActionId.NightPatrol,
        CompanionGreetingKind.Writing => CompanionActionId.Daydream,
        CompanionGreetingKind.SolvingAlgorithm => CompanionActionId.BubbleWish,
        CompanionGreetingKind.FocusedWork => CompanionActionId.QuietReading,
        CompanionGreetingKind.MusicPlaying => CompanionActionId.HeadphoneDance,
        _ => CompanionActionId.None
    };

    public static CompanionActionPreset ForGreetingPreset(CompanionGreetingKind kind) =>
        CompanionActionPresets.Get(ForGreeting(kind));
}
