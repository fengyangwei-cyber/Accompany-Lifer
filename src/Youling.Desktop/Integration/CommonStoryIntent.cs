using System.Text.RegularExpressions;

namespace Youling.Desktop.Integration;

/// <summary>
/// 共同故事入口只识别少量明确动作；“你觉得选哪个”是询问意见，“你来选”才是委托点击。
/// </summary>
internal static class CommonStoryIntent
{
    public static bool IsStart(string text) => Regex.IsMatch(text,
        @"^(?:请)?(?:和(?:我|你|鲸鲸)|跟我|我们)?(?:一起|共同)?(?:玩|体验|看|经历|经营).{0,18}(?:共同故事|共同游戏|万物告白事务所|偏向你的伞|这个游戏|这个故事|正在打开的故事)(?:吧|呀|好不好)?$",
        RegexOptions.IgnoreCase);

    public static bool IsStop(string text) => text.TrimEnd('。', '！', '!') is "打烊吧" or "鲸鲸，打烊吧" || Regex.IsMatch(text,
        @"^(?:结束|关闭|退出|不玩|不看了).{0,5}(?:共同故事|共同游戏|一起看故事|共同游玩)(?:吧|呀)?$");

    public static bool IsDelegation(string text) => Regex.IsMatch(
        Regex.Replace(text.Trim().TrimEnd('。', '！', '!', '.', '～', '~'), @"^鲸鲸[，,]\s*|[，,]\s*(?=你来选)", ""),
        @"^(?:那|这次|这一题|这一项|这个选择)?(?:就)?(?:让)?(?:鲸鲸|你)(?:你|来|替我|帮我|直接)*(?:选|决定)(?:吧|一下|个|个吧|一个|一个吧|这一项|这个|这题|这题吧|一个合适的|一个你觉得好的)?$|^(?:那)?帮我(?:来)?(?:选|决定)(?:吧|一下|个|个吧|一个|一个吧|这一项|这个|这题|一个合适的|一个你觉得好的)?$|^(?:就)?按你(?:选|说)的(?:来|办)?(?:吧)?$|^听你的(?:吧)?$|^(?:那|这次|这一题|这一项|这个选择)?交给你(?:来)?(?:选|决定)(?:吧|一下|个|个吧|一个|一个吧|这一项|这个|这题|一个合适的|一个你觉得好的)?$",
        RegexOptions.IgnoreCase);

    public static bool IsOpinionRequest(string text) => Regex.IsMatch(text,
        @"你还记得|你听见|你有没有发现|你注意到|你会留下|你舍得|你更想|我们刚才|你觉得|你怎么看|你会(?:怎么|选什么|选哪)|选(?:哪个|哪一个)|怎么选|给我.{0,5}建议|有.{0,4}建议|鲸鲸.{0,4}(?:呢|怎么看)",
        RegexOptions.IgnoreCase);
}
