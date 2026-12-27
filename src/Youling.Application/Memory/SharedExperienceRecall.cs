using System.Text.RegularExpressions;
using Youling.Domain.Memory;

namespace Youling.Application.Memory;

/// <summary>从已授权的真实事件回忆，不将关于某件事的聊天误当成事情本身。</summary>
public static class SharedExperienceRecall
{
    private static string Topic(string text) => text switch
    {
        _ when Regex.IsMatch(text, "五子棋|下棋|下过棋|棋局|棋盘|下了棋|那盘棋|黑棋|白棋|棋子") => "game:gomoku",
        _ when Regex.IsMatch(text, "猜数字|猜数|猜中了") => "game:guess",
        _ when Regex.IsMatch(text, "文件|文档|保存在哪|存到哪|保存到哪|\\.(txt|md|docx)", RegexOptions.IgnoreCase) => "create-document",
        _ when Regex.IsMatch(text, "剧场|表演|给你放颗小星星|灯下读一页|提灯问好|耳机舞|巡游|泡泡|冲浪|捞到一枚好运") => "theater:",
        _ when Regex.IsMatch(text, "放歌|听歌|音乐|哪首歌|听了什么歌") => "music",
        _ when Regex.IsMatch(text, "摸摸|摸过|摸了|摸你") => "pat",
        _ when Regex.IsMatch(text, "开店|事务所|共同故事|共读|剧情|旧物") => "story:",
        _ when Regex.IsMatch(text, "共看|看屏|屏幕|窗口") => "screen",
        _ when Regex.IsMatch(text, "写作|写过|写了什么") => "conversation-task:",
        _ when Regex.IsMatch(text, "电脑操作|操作电脑") => "computer-task",
        _ when Regex.IsMatch(text, "谁赢|谁输|赢了没|什么游戏|玩过什么|玩了什么|玩了啥|玩过啥") => "game:",
        _ => ""
    };

    public static bool IsQuestion(string text) =>
        (Topic(text).Length > 0 && Regex.IsMatch(text,
            "记得|记不记|还记不记|记不记得|有没有|还记着|想得起|谁赢|谁输|赢了没|哪首歌|在哪|放哪|存哪|到哪|叫什么|什么游戏|玩过什么|玩了什么|下过|玩过|下了几|创建了什么|什么文件|哪份文档|哪份文件|什么文档|刚帮我|哪首|下的棋|多少手|还记|结果如何|结果是什么|下得怎么样|哪一局|什么棋|哪盘棋|下了.*吗")) ||
        Regex.IsMatch(text, "(?:刚才|刚刚|之前|昨天|今天|我们|咱们|一起).{0,14}(?:做过什么|做了什么|做了啥|干过什么|干了什么|干了啥|经历过什么|经历了什么|玩了啥|玩过啥|有哪些回忆|互动过什么)");

    public static IReadOnlyList<MemoryRecord> Select(IEnumerable<MemoryRecord> source, string text, DateTimeOffset now)
    {
        var topic = Topic(text);
        var eligible = source.Where(m => !m.MentionDisabled && m.Sensitivity == MemorySensitivity.Ordinary &&
            (m.ExpiresAt == null || m.ExpiresAt > now) && m.CreatedAt <= now &&
            m.SourceKind is MemorySourceKind.SharedActivity or MemorySourceKind.CompanionObservation &&
            !m.Content.Contains("具体内容没有写入记忆", StringComparison.Ordinal));
        if (text.Contains("昨天") || text.Contains("今天"))
        {
            var day = now.Date.AddDays(text.Contains("昨天") ? -1 : 0);
            eligible = eligible.Where(m => m.CreatedAt.ToOffset(now.Offset).Date == day);
        }
        var recent = eligible.OrderByDescending(m => m.CreatedAt);
        if (topic.Length == 0)
            return recent.Where(m => m.SourceReference != "chat" && m.SourceReference != "interaction")
                .DistinctBy(m => m.SourceReference?.StartsWith("game:guess") == true ? "guess" : m.SourceReference)
                .Take(3).ToArray();

        var matches = recent.Where(m => topic == "screen" ? m.SourceKind == MemorySourceKind.CompanionObservation :
            m.SourceReference?.StartsWith(topic, StringComparison.Ordinal) == true);
        if (topic == "create-document")
        {
            var named = matches.Where(m => Regex.Matches(m.Content, @"[^\\/:：\s《》]+\.(?:md|txt|docx)", RegexOptions.IgnoreCase)
                .Any(hit => text.Contains(hit.Value, StringComparison.OrdinalIgnoreCase))).Take(1).ToArray();
            if (named.Length > 0) return named;
            if (Regex.IsMatch(text, @"\.(?:md|txt|docx)", RegexOptions.IgnoreCase)) return [];
            return matches.Take(1).ToArray();
        }
        if (topic == "game:gomoku" || topic == "game:" && matches.FirstOrDefault()?.SourceReference?.StartsWith("game:gomoku") == true)
        {
            // 只回忆最近一盘。新盘还没结束时，不能借用上一盘的胜负。
            var game = new List<MemoryRecord>();
            foreach (var item in matches.Where(m => m.SourceReference == "game:gomoku"))
            {
                game.Add(item);
                if (item.Title.EndsWith("开局", StringComparison.Ordinal)) break;
            }
            return game.Take(2).ToArray();
        }
        return matches.Take(2).ToArray();
    }

    public static string? Answer(IEnumerable<MemoryRecord> records, string text, DateTimeOffset now)
    {
        if (!IsQuestion(text)) return null;
        var moments = Select(records, text, now);
        if (moments.Count == 0) return null;
        var last = moments[0];
        var when = last.CreatedAt.ToOffset(now.Offset).ToString("M月d日 HH:mm");
        if (last.SourceReference == "game:gomoku")
        {
            var outcome = last.Title.Split('·').Last().Trim();
            var result = outcome switch
            {
                "我赢了" => "你赢了，那颗黑棋连成了五子。",
                "鲸鲸赢了" => "这回是我赢了。",
                "我认输了" => "那次你认输了。",
                "平局" => "咱们下成了平局。",
                "开局" => "那次你执黑先手。我只记到了开局，还不知道结果。",
                "这盘先收起来" => last.Content,
                _ => $"我记到{outcome}，还没有这一盘的胜负记录。"
            };
            var move = moments.Select(m => Regex.Match(m.Content, @"我下黑棋 ([A-O]\d+)，鲸鲸(?:下白棋 |安静地下到白棋 )([A-O]\d+)"))
                .FirstOrDefault(m => m.Success);
            return $"记得呀，{when}，我们一起下了五子棋。" +
                (move == null ? "" : $"你落在 {move.Groups[1].Value}，我跟着下在 {move.Groups[2].Value}。") + result;
        }
        if (last.SourceReference == "create-document")
            return $"记得，{when} 我们一起完成了这份文档。当时的记录是：{last.Content}";
        if (Topic(text).Length == 0)
            return "我还记得这些一起度过的时刻：" + string.Join("、", moments.Select(m => m.Title)) + "。";
        return $"记得，{when} 的那次「{last.Title}」，我记下的是：{last.Content}";
    }
}
