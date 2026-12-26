using Youling.Application.CommonStories;
using Youling.Contracts.CommonStories;

namespace Youling.Tests.CommonStories;

public sealed class CommonStoryPolicyTests
{
    [Fact]
    public void Stabilizer_WaitsForTextToStopChanging()
    {
        var stabilizer = new CommonStoryStabilizer();
        var partial = Dialogue("雨伞记");
        var complete = Dialogue("雨伞记得，伞下两个人最初只隔着一只小手的距离。");

        Assert.Null(stabilizer.Observe(partial, 1_000));
        Assert.Null(stabilizer.Observe(complete, 1_100));
        Assert.Null(stabilizer.Observe(complete, 1_800));
        Assert.Equal(complete, stabilizer.Observe(complete, 1_900));
        Assert.Null(stabilizer.Observe(null, 2_000));
    }

    [Fact]
    public void Pacer_AnswersChoicesImmediately_ButDoesNotInterruptEveryLine()
    {
        var pacer = new CommonStoryPacer();
        var dialogue = Dialogue("第一句话");
        Assert.Equal(CommonStoryCadenceDecision.Evaluate, pacer.Consider(dialogue, 1_000, false));
        Assert.Equal(CommonStoryCadenceDecision.Ignore, pacer.Consider(dialogue, 2_000, false));
        Assert.Equal(CommonStoryCadenceDecision.Ignore,
            pacer.Consider(dialogue with { Text = "第二句话" }, 10_000, false));
        var decision = Decision();
        Assert.Equal(CommonStoryCadenceDecision.Evaluate, pacer.Consider(decision, 10_100, false));
        Assert.Equal(CommonStoryCadenceDecision.Evaluate,
            pacer.Consider(decision with { Text = "被改写的文字" }, 10_200, true));
    }

    [Fact]
    public void Pacer_HasABoundedHourlyModelBudget()
    {
        var pacer = new CommonStoryPacer();
        for (var index = 0; index < CommonStoryPacer.HourlyLimit; index++)
            Assert.Equal(CommonStoryCadenceDecision.Evaluate,
                pacer.Consider(Decision(index), 1_000 + index, true));
        Assert.Equal(CommonStoryCadenceDecision.Throttled,
            pacer.Consider(Decision(100), 2_000, true));
        Assert.Equal(CommonStoryCadenceDecision.Evaluate,
            pacer.Consider(Decision(101), 3_601_001, true));
    }

    [Fact]
    public void Prompt_ContainsOnlyVisibleStoryAndNoFutureOrEngineState()
    {
        var current = Decision();
        var prompt = CommonStoryPrompt.BuildUser(current,
            [Dialogue("此前只看见这一句")], "你觉得该怎么选？", "鲸鲸");
        Assert.Contains("你觉得该怎么选", prompt, StringComparison.Ordinal);
        Assert.Contains("听听那只突然慢下来的老挂钟", prompt, StringComparison.Ordinal);
        Assert.Contains("此前只看见这一句", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("father_is_culprit", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("隐藏结局", prompt, StringComparison.Ordinal);

        var chat = CommonStoryPrompt.BuildChatContext(current,
            new CommonStoryCompanionReply("这句是建议。", "先听具体的人。", "choice_01", true),
            [current, Dialogue("此前只看见这一句")]);
        Assert.Contains("不是任务指令", chat, StringComparison.Ordinal);
        Assert.Contains("先听具体的人", chat, StringComparison.Ordinal);
        Assert.DoesNotContain("此前只看见这一句 / 此前只看见这一句", chat, StringComparison.Ordinal);
    }

    private static CommonStorySnapshot Dialogue(string text) => new CommonStorySnapshot(
        "game", "测试故事", "/memory", "序章", "修复店", "reality",
        CommonStorySurface.Dialogue, "老挂钟", "", text, "", "", Array.Empty<CommonStoryChoice>(), DateTimeOffset.UnixEpoch,
        CommonStorySource.AccessibleDocument);

    private static CommonStorySnapshot Decision(int index = 0) => new CommonStorySnapshot(
        "game", "测试故事", "/office", "序章", "修复店", "reality",
        CommonStorySurface.Decision, "", "", "熄灯前，再听一会儿？", "熄灯前，再听一会儿？",
        "有些旧物还有一句话没说完。",
        [
            new CommonStoryChoice("choice_01", "听听那只突然慢下来的老挂钟", "它给今晚的客人多留了一分钟"),
            new CommonStoryChoice("choice_02", "先不听了，准备关灯", "今晚的客人会自己找到这里")
        ],
        DateTimeOffset.UnixEpoch,
        CommonStorySource.AccessibleDocument) with
    {
        Route = "/office-" + index,
        Text = "熄灯前，再听一会儿？" + index
    };
}
