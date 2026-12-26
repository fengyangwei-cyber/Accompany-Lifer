using System.IO;
using Youling.Desktop.Integration;

internal static class InteractionIntentChecks
{
    public static int Run()
    {
        var music = new (string Text, MusicAction Action, string Query)[]
        {
            ("帮我放首歌", MusicAction.Play, ""),
            ("给我点一首周杰伦的稻香", MusicAction.Play, "周杰伦的稻香"),
            ("帮我点首歌", MusicAction.Play, ""),
            ("点歌 晴天", MusicAction.Play, "晴天"),
            ("想听周杰伦", MusicAction.Play, "周杰伦"),
            ("暂停音乐", MusicAction.Pause, ""),
            ("换一首", MusicAction.Next, "")
        };
        foreach (var item in music)
        {
            var parsed = MusicRequest.Parse(item.Text);
            if (parsed == null || parsed.Action != item.Action || parsed.Query != item.Query)
                throw new InvalidDataException($"Music intent mismatch: {item.Text} -> {parsed}");
        }
        var discoveries = new (string Text, string Mood)[]
        {
            ("找一首好听的流行歌", "流行"),
            ("帮我找几首适合跑步听的动感歌曲", "运动"),
            ("有没有好听的热门歌曲", "热门"),
            ("想听一些抒情的老歌", "经典"),
            ("推荐几首华语流行歌曲并播放", "流行"),
            ("找首歌", "")
        };
        foreach (var item in discoveries)
        {
            var parsed = MusicRequest.Parse(item.Text);
            if (parsed is not { Action: MusicAction.Play, Query: "" } || parsed.Mood != item.Mood)
                throw new InvalidDataException(
                    $"Music discovery mismatch: {item.Text} -> query={parsed?.Query}, mood={parsed?.Mood}");
        }
        if (MusicRequest.Parse("放一首好听的《晴天》") is not { Query: "晴天", Mood: "" } ||
            MusicRequest.Parse("找一首歌名叫《月光》") is not { Query: "月光", Mood: "" } ||
            MusicRequest.Parse("播放周杰伦的《晴天》") is not { Query: "周杰伦 晴天", Mood: "" })
            throw new InvalidDataException("Explicit song titles were mistaken for style descriptions.");
        if (MusicRequest.NormalizePlanned("好听的流行歌", "", "", null) is not
            { Action: MusicAction.Play, Query: "", Mood: "流行" })
            throw new InvalidDataException("Semantic planner output was not normalized before music search.");
        var popPick = new CompanionMusic().Suggest("流行");
        if (popPick is not ("稻香" or "晴天" or "小幸运" or "告白气球" or "夜曲" or "演员"))
            throw new InvalidDataException("Pop discovery did not choose a real candidate instead of the style phrase.");
        if (MusicRequest.Parse("帮我放个电影") != null || MusicRequest.Parse("放弃这个想法") != null)
            throw new InvalidDataException("Non-music requests were captured.");
        var continuous = MusicRequest.Parse("你能不能一直给我放薛之谦的歌呀？你怎么又放回卡农了？");
        if (continuous is not { Action: MusicAction.Play, Artist: "薛之谦", Query: "" })
            throw new InvalidDataException($"Continuous artist intent failed: {continuous}");
        var playlist = MusicRequest.Parse("嗯，你把我的歌单都调成薛之谦的，我想多听几首，比如那个什么意外。");
        if (playlist is not { Artist: "薛之谦", Query: "意外" })
            throw new InvalidDataException($"Artist playlist intent failed: {playlist}");
        var ordered = MusicRequest.Parse("我要先听意外，然后再听认真认真的学。");
        if (ordered is not { Action: MusicAction.Play, Query: "意外" } ||
            ordered.Queue is not ["认真的雪"])
            throw new InvalidDataException($"Ordered music intent failed: {ordered}");
        if (MusicRequest.Parse("多听几首", new MusicContext("薛之谦")) is not { Artist: "薛之谦" })
            throw new InvalidDataException("Contextual artist continuation failed.");
        if (MusicRequest.Parse("放啊！", new MusicContext("薛之谦", HasQueue: true)) is not { Action: MusicAction.Next })
            throw new InvalidDataException("Contextual pending playback retry failed.");
        if (MusicRequest.Parse("下一首，你你倒是放啊！", new MusicContext("薛之谦", HasQueue: true))
                is not { Action: MusicAction.Next })
            throw new InvalidDataException("Impatient next-track request failed.");
        var addressedThree = MusicRequest.Parse("晶晶，我要先听《意外》，再听《认真的雪》，再听《违违背的青春》。");
        if (addressedThree is not { Action: MusicAction.Play, Query: "意外" } ||
            addressedThree.Queue is not ["认真的雪", "违背的青春"])
            throw new InvalidDataException($"Addressed three-track queue failed: {addressedThree}");
        if (MusicRequest.Parse("你不能帮我把意外放出来吗？",
                new MusicContext("薛之谦", HasQueue: true, LastQuery: "意外"))
                is not { Action: MusicAction.Play, Query: "意外" })
            throw new InvalidDataException("Natural retry request was not routed to music.");

        foreach (var item in new[]
        {
            ("帮我写一个关于鲸鱼的小说开头", ConversationTaskKind.Writing),
            ("写论文", ConversationTaskKind.Writing),
            ("帮我润色这段文字", ConversationTaskKind.Writing),
            ("帮我改文档", ConversationTaskKind.Document),
            ("推荐三部适合晚上看的动漫", ConversationTaskKind.Recommendation)
        })
        {
            if (!ConversationTaskIntent.TryRecognize(item.Item1, out var kind) || kind != item.Item2)
                throw new InvalidDataException($"Task intent mismatch: {item.Item1}");
        }
        foreach (var ordinary in new[] { "我今天有点累", "帮我解释一下为什么下雨", "陪我玩猜数字", "你给我讲个笑话" })
            if (ConversationTaskIntent.TryRecognize(ordinary, out _))
                throw new InvalidDataException($"Ordinary chat was captured: {ordinary}");
        if (!ConversationTaskIntent.TryRecognize("再温柔一点", out var followUp,
                ConversationTaskKind.Recommendation) || followUp != ConversationTaskKind.Recommendation)
            throw new InvalidDataException("A conversational follow-up lost the previous task.");
        var prompt = ConversationTaskIntent.BuildPrompt("再短一点", ConversationTaskKind.Writing, "第一版正文");
        if (!prompt.Contains("第一版正文", StringComparison.Ordinal))
            throw new InvalidDataException("The previous task result was not available for revision.");
        Console.WriteLine("Natural music and conversation task intent checks passed.");
        return 0;
    }
}
