namespace Youling.Contracts.CommonStories;

/// <summary>
/// 玩家此刻已经看见的故事表面。这里刻意不包含剧本节点、未来分支、引擎变量或隐藏结局。
/// </summary>
public enum CommonStorySurface
{
    Title,
    Dialogue,
    Narration,
    Decision,
    Puzzle,
    Ending,
    Checkpoint,
    Other
}

public enum CommonStorySource
{
    AccessibleDocument,
    Screenshot
}

public sealed record CommonStoryChoice(
    string Id,
    string Text,
    string Note = "",
    string Status = "",
    bool Completed = false);

/// <summary>
/// 跨适配层共享的只读故事快照。Id 只在当次界面上用于稳定去重和确认点击，不是游戏内部节点标识。
/// </summary>
public sealed record CommonStorySnapshot(
    string GameId,
    string GameTitle,
    string Route,
    string Chapter,
    string Location,
    string Layer,
    CommonStorySurface Surface,
    string Speaker,
    string Direction,
    string Text,
    string Prompt,
    string Hint,
    IReadOnlyList<CommonStoryChoice> Choices,
    DateTimeOffset ObservedAt,
    CommonStorySource Source)
{
    public string StableKey
    {
        get
        {
            var choices = string.Join('\u001e', Choices.Select(choice =>
                $"{choice.Id}\u001d{choice.Text}\u001d{choice.Note}\u001d{choice.Status}\u001d{choice.Completed}"));
            return string.Join('\u001f', GameId, Route, Chapter, Location, Layer, Surface, Speaker,
                Direction, Text, Prompt, Hint, choices);
        }
    }
}

public sealed record CommonStoryCompanionReply(
    string Reaction,
    string Suggestion,
    string PreferredChoiceId = "",
    bool SpeakNow = false)
{
    public string Text => Suggestion.Length == 0 || Reaction.Contains(Suggestion, StringComparison.Ordinal)
        ? Reaction
        : Reaction + Suggestion;
}
