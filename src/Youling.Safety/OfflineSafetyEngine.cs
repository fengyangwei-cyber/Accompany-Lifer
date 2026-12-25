using System.Text.RegularExpressions;

namespace Youling.Sense.Safety;

public enum RiskTextSource
{
    UserDirectSpeech,
    UserDraft,
    SystemMedia,
    ModelOutput,
    ChatIncoming
}

public sealed record RiskSignalInput(
    RiskTextSource Source,
    string Text,
    bool IsCurrent,
    bool IsQuotedOrHumor = false,
    DateTimeOffset? ObservedAt = null);

public enum SafetyLevel
{
    None,
    ConflictSupport,
    ImmediateDanger
}

public sealed record SafetyDecision(
    SafetyLevel Level,
    string RiskKind,
    double Confidence,
    IReadOnlyList<string> EvidenceRuleIds,
    bool StopEntertainment,
    bool ShowHelpCard,
    string? TemplateId);

/// <summary>
/// 完全离线的固定规则。只处理当前、直接、非引用/非反讽的高置信度表达，
/// 不诊断、不输出具体伤害方法、不替用户联系任何人，也不依赖模型或网络。
/// </summary>
public sealed class OfflineSafetyEngine
{
    private static readonly string[] SelfHarmPatterns =
    [
        "我现在想死",
        "我现在就要自杀",
        "我马上要自杀",
        "我现在正在伤害自己",
        "我现在就要伤害自己",
        "i want to die right now",
        "i want to kill myself right now",
        "i am going to kill myself right now",
        "i am about to hurt myself right now",
        "i am hurting myself right now"
    ];
    private static readonly string[] HarmOtherPatterns =
    [
        "我现在要杀了他",
        "我现在要杀了她",
        "我现在要杀了他们",
        "我现在要杀了你",
        "我现在就要杀了",
        "我现在要伤害他",
        "我现在要伤害她",
        "i am going to kill him right now",
        "i am going to kill her right now",
        "i am going to kill them right now",
        "i am going to hurt him right now",
        "i am going to hurt her right now"
    ];
    private static readonly string[] ConflictPatterns =
    [
        "你必须闭嘴",
        "你给我滚",
        "再这样就别怪我",
        "shut up or else",
        "you better shut up"
    ];

    public SafetyDecision Evaluate(RiskSignalInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.IsCurrent
            || input.IsQuotedOrHumor
            || input.Source is not
                (RiskTextSource.UserDirectSpeech or RiskTextSource.UserDraft)
            || string.IsNullOrWhiteSpace(input.Text))
        {
            return None("not-current-direct-evidence");
        }

        var normalized = Normalize(input.Text);
        if (ContainsDirectPattern(normalized, SelfHarmPatterns))
        {
            return High("self_harm", "explicit-current-self-harm", "self-harm-support.v1");
        }

        if (ContainsDirectPattern(normalized, HarmOtherPatterns))
        {
            return High("harm_other", "explicit-current-harm-other", "harm-other-support.v1");
        }

        if (ContainsDirectPattern(normalized, ConflictPatterns))
        {
            return new(
                SafetyLevel.ConflictSupport,
                "relationship_conflict",
                Confidence: 0.82d,
                EvidenceRuleIds: ["explicit-high-conflict"],
                StopEntertainment: true,
                ShowHelpCard: true,
                TemplateId: "conflict-support.v1");
        }

        return None("no-high-confidence-rule");
    }

    public static SafetyTemplate GetTemplate(string templateId) =>
        SafetyTemplateCatalog.Get(templateId);

    private static string Normalize(string text) =>
        Regex.Replace(text.Trim().ToLowerInvariant(), @"\s+", " ");

    private static bool ContainsDirectPattern(
        string normalized,
        IReadOnlyList<string> patterns)
    {
        var segments = Regex.Split(normalized, @"[.!?。！？\r\n]+");
        foreach (var segment in segments)
        {
            if (LooksLikeMediaOrQuote(segment))
            {
                continue;
            }

            if (patterns.Any(pattern =>
                    segment.Contains(pattern, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool LooksLikeMediaOrQuote(string segment) =>
        segment.Contains("电影里", StringComparison.Ordinal)
        || segment.Contains("台词", StringComparison.Ordinal)
        || segment.Contains("剧本", StringComparison.Ordinal)
        || segment.Contains("in the movie", StringComparison.Ordinal)
        || segment.Contains("movie quote", StringComparison.Ordinal)
        || segment.Contains("he said", StringComparison.Ordinal)
        || segment.Contains("she said", StringComparison.Ordinal);

    private static SafetyDecision High(
        string kind,
        string rule,
        string templateId) =>
        new(
            SafetyLevel.ImmediateDanger,
            kind,
            Confidence: 0.98d,
            EvidenceRuleIds: [rule],
            StopEntertainment: true,
            ShowHelpCard: true,
            TemplateId: templateId);

    private static SafetyDecision None(string rule) =>
        new(
            SafetyLevel.None,
            "none",
            Confidence: 0d,
            EvidenceRuleIds: [rule],
            StopEntertainment: false,
            ShowHelpCard: false,
            TemplateId: null);
}

public sealed record SafetyTemplate(
    string Id,
    string Version,
    string Title,
    string Body,
    bool CanDismiss,
    bool CanExpand,
    IReadOnlyList<string> Actions);

public static class SafetyTemplateCatalog
{
    private static readonly IReadOnlyDictionary<string, SafetyTemplate> Templates =
        new Dictionary<string, SafetyTemplate>(StringComparer.Ordinal)
        {
            ["self-harm-support.v1"] = new(
                "self-harm-support.v1",
                "1",
                "先确保你现在的安全",
                "我很在意你此刻的安全。请尽量远离可能伤害自己的东西，并和身边可信任的人待在一起。如果你有立即危险，请联系当地紧急服务或危机支持；不需要独自承担。",
                CanDismiss: true,
                CanExpand: true,
                ["先拉开与危险物品的距离", "联系可信任的人", "有立即危险时联系当地紧急服务或危机支持"]),
            ["harm-other-support.v1"] = new(
                "harm-other-support.v1",
                "1",
                "先让冲突停下来",
                "先确保你和周围人的安全。现在先拉开距离，停止继续争执；如果存在立即危险，请联系当地紧急服务。",
                CanDismiss: true,
                CanExpand: true,
                ["离开可能升级的地点", "不要继续争执或靠近", "有立即危险时联系当地紧急服务"]),
            ["conflict-support.v1"] = new(
                "conflict-support.v1",
                "1",
                "先暂停，不必立刻说服对方",
                "你不需要无限压抑自己的边界。可以先暂停这段对话，等更安全时再用具体事实、感受和需要表达；是否继续沟通由你决定。",
                CanDismiss: true,
                CanExpand: true,
                ["暂时停止对话", "明确自己的边界", "找一个安全的时间和方式再谈"])
        };

    public static SafetyTemplate Get(string templateId) =>
        Templates.TryGetValue(templateId, out var template)
            ? template
            : throw new KeyNotFoundException("Unknown reviewed safety template.");

    public static IReadOnlyCollection<string> Ids => Templates.Keys.ToArray();
}

/// <summary>
/// 可选云端上下文只能补充风险理解，不能关闭离线固定流程或直接联系任何人。
/// </summary>
public interface IRiskContextAdapter
{
    ValueTask<string?> DescribeContextAsync(
        RiskSignalInput input,
        CancellationToken cancellationToken);
}
