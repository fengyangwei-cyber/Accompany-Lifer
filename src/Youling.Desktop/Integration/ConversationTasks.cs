using System.Text.RegularExpressions;

namespace Youling.Desktop.Integration;

internal enum ConversationTaskKind
{
    Writing,
    Document,
    Recommendation
}

/// <summary>
/// 只识别明确需要产出一份内容的请求。普通倾诉、问答和感受交流继续走对话模型，
/// 用户不需要选择任务模式或看到底层执行工具。
/// </summary>
internal static class ConversationTaskIntent
{
    private static readonly Regex Writing = new(
        @"(?:写|起草|创作|续写|拟)(?:一?(?:个|篇|份|段|章)|下)?[^，。！？!?]{0,24}(?:小说|故事|论文|文章|作文|文案|提纲|报告|邮件|演讲稿|剧本|诗歌|开头|结局)|(?:改写|润色|修订|校对)(?:一下)?(?:这段|这篇|这份|我的|文字|文档|文章|稿子)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Document = new(
        @"(?:帮我|给我|请你|麻烦)?(?:改|修改|整理|总结|提炼|重写)(?:一下)?(?:这份|这篇|我的)?(?:文档|论文|文章|报告|稿子)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Recommendation = new(
        @"(?:推荐|找|列)(?:几|三|五|一)?(?:部|个|些)?(?:适合.{0,8}看的)?(?:动漫|动画|电视剧|电影|剧|小说|书)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static bool TryRecognize(string text, out ConversationTaskKind kind,
        ConversationTaskKind? previousKind = null)
    {
        var value = Regex.Replace(text.Trim(), @"\s+", "");
        if (Regex.IsMatch(value, @"(?:玩|来玩|陪我玩).{0,4}猜数字|^猜数字$|猜数字游戏"))
        {
            kind = default;
            return false;
        }
        if (Recommendation.IsMatch(value))
        {
            kind = ConversationTaskKind.Recommendation;
            return true;
        }
        if (Document.IsMatch(value))
        {
            kind = ConversationTaskKind.Document;
            return true;
        }
        if (Writing.IsMatch(value))
        {
            kind = ConversationTaskKind.Writing;
            return true;
        }
        if (previousKind is { } previous && IsFollowUp(value))
        {
            kind = previous;
            return true;
        }
        kind = default;
        return false;
    }

    public static bool IsFollowUp(string text) => Regex.IsMatch(text.Trim(),
        @"^(?:请)?(?:再|把|将|重新)?(?:写|改|修改|重写|缩写|扩写|缩短|精简|润色|调整|换成|写成|续写|接着写|继续写|补一个|加一段|换个|重新).{0,28}$|^(?:再|更|稍微|请再)?(?:短|长|温柔|活泼|正式|口语|简洁|详细)(?:一点|一些|些)?$");

    public static string BuildPrompt(string request, ConversationTaskKind kind, string? previous = null)
    {
        var instruction = kind switch
        {
            ConversationTaskKind.Writing =>
                "直接完成用户的写作请求，给出可以使用的完整正文。不要解释你使用了什么工具或模型。",
            ConversationTaskKind.Document =>
                "把用户的请求当作对文稿的修改要求。用户没有提供原文时，先给出简洁的修改框架并指出还需要哪段原文，不要编造原文。",
            _ => "给出三项贴合用户场景的推荐，每项包含片名、一句无剧透理由，并使用《片名》标出作品名称。"
        };
        var context = string.IsNullOrWhiteSpace(previous) ? "" :
            "\n这是上一版结果，请结合用户这次的要求直接修改它，仍然只输出新版正文：\n" +
            (previous.Length > 6000 ? previous[..6000] : previous);
        return "你是桌面物灵的创作与整理能力。" + instruction +
            " 只输出给用户看的结果，不声称操作了电脑、保存了文件或访问了未提供的材料。不要编造文献和数据。\n用户：" +
            request.Trim() + context;
    }
}
