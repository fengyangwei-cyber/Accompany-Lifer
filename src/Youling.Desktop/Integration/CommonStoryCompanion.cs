using System.Text.Json;
using Youling.Application.CommonStories;
using Youling.Contracts.CommonStories;
using Youling.Infrastructure.Windows.Cloud;

namespace Youling.Desktop.Integration;

/// <summary>
/// 共同故事里的鲸鲸只提出感受与建议。它拿不到游戏引擎或点击能力，提议仍由本地规则校验。
/// </summary>
internal sealed class CommonStoryCompanion(
    Func<string, string, CancellationToken, Task<string>>? complete = null)
{
    private readonly Func<string, string, CancellationToken, Task<string>> _complete = complete ??
        (async (system, user, token) =>
        {
            using var client = new DeepSeekTextClient();
            return await client.CompleteAsync(system, user, token, maxTokens: 520,
                timeout: TimeSpan.FromSeconds(22));
        });

    public async Task<CommonStoryCompanionReply> ConsiderAsync(
        CommonStorySnapshot snapshot,
        IReadOnlyList<CommonStorySnapshot> earlierVisibleBeats,
        string userRequest,
        string companionName,
        CancellationToken token)
    {
        var raw = await _complete(CommonStoryPrompt.System,
            CommonStoryPrompt.BuildUser(snapshot, earlierVisibleBeats, userRequest, companionName), token);
        var reply = Parse(raw);
        var preferred = ResolveChoice(reply.PreferredChoiceId, snapshot.Choices);
        if (userRequest.Trim().Length > 0) reply = reply with { SpeakNow = true };
        return reply with { PreferredChoiceId = preferred };
    }

    internal static CommonStoryCompanionReply Parse(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) throw new DeepSeekTextException("invalid_result", "共同故事回复不是 JSON。");
        try
        {
            using var document = JsonDocument.Parse(text[start..(end + 1)]);
            var root = document.RootElement;
            string Value(string name) => root.TryGetProperty(name, out var value) &&
                value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
            return new(
                Clean(Value("reaction"), 140),
                Clean(Value("suggestion"), 160),
                Clean(Value("preferred_choice_id"), 24),
                root.TryGetProperty("speak_now", out var speak) && speak.ValueKind == JsonValueKind.True);
        }
        catch (JsonException ex)
        {
            throw new DeepSeekTextException("invalid_result", "无法读取共同故事回复。", ex);
        }
    }

    internal static string ResolveChoice(string preferred, IReadOnlyList<CommonStoryChoice> choices)
    {
        var candidate = preferred.Trim();
        if (candidate.Length == 0 || choices.Count == 0) return "";
        var id = choices.FirstOrDefault(choice =>
            choice.Id.Equals(candidate, StringComparison.OrdinalIgnoreCase));
        if (id != null) return id.Id;
        var label = choices.FirstOrDefault(choice =>
            choice.Text.Equals(candidate, StringComparison.OrdinalIgnoreCase));
        if (label != null) return label.Id;
        if (int.TryParse(candidate, out var number) && number >= 1 && number <= choices.Count)
            return choices[number - 1].Id;
        return "";
    }

    private static string Clean(string value, int maximum)
    {
        var clean = value.ReplaceLineEndings(" ").Trim();
        return clean.Length <= maximum ? clean : clean[..maximum];
    }
}
