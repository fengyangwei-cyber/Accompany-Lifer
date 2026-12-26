namespace Youling.Application.Control;

public enum SpokenAction { None, Quiet, QuietBriefly, Mute, PauseHour, Resume, Focus, Watch, StopScreen, StopMic, LookNow, ConfirmLook }

public static class SpokenControl
{
    // 只接受用户主动提交的完整词句。模型回复永远不进入此入口。
    public static SpokenAction Parse(string text, string? name = null)
    {
        var value = text.Trim().TrimEnd('。', '！', '.', '!', '？', '?');
        if (!string.IsNullOrWhiteSpace(name) && value.StartsWith(name, StringComparison.Ordinal))
            value = value[name.Length..].TrimStart('，', ',', ' ', '！', '。');
        return ParseCommand(value);
    }

    private static SpokenAction ParseCommand(string value) => value switch
    {
        "安静一会儿" or "安静一会" => SpokenAction.QuietBriefly,
        "我现在只想自己待着" or "立即安静" => SpokenAction.Quiet,
        "别说了" or "先别说话" or "停止播放" => SpokenAction.Mute,
        "暂停一个小时" or "暂停一小时" => SpokenAction.PauseHour,
        "恢复刚才的功能" or "恢复陪伴" => SpokenAction.Resume,
        "陪我认真工作" => SpokenAction.Focus,
        "安静陪我看" => SpokenAction.Watch,
        "别看我的屏幕" or "别看了" or "停止看屏" or "不要看我的屏幕" or "关闭语音看屏" => SpokenAction.StopScreen,
        "允许语音看屏" => SpokenAction.ConfirmLook,
        "关闭麦克风" => SpokenAction.StopMic,
        _ when IsLookRequest(value) => SpokenAction.LookNow,
        _ => SpokenAction.None
    };

    private static bool IsLookRequest(string value)
    {
        if (value.Length > 500) return false;
        var command = System.Text.RegularExpressions.Regex.Replace(value, @"[\s，。！、,!.]", "");
        if (System.Text.RegularExpressions.Regex.IsMatch(command,
                "不要|不许|别看|别截|别传|别发|不准|不截|不传|不发|不上传|取消|等会|待会|稍后|一直|每隔|假如|如果|看屏功能|看屏设置"))
            return false;
        return LookRequest.IsMatch(command);
    }

    private static readonly System.Text.RegularExpressions.Regex LookRequest = new(
        @"^(?:你好)?(?:鲸鲸|晶晶)?(?:请|麻烦)?你?(?:能不能|能|可以)?(?:现在|马上|立马|赶紧|快点|快)?(?:来|帮我|给我|跟我|和我|陪我)?(?:一起)?再?" +
        @"(?:看一眼|看一下|看下|看看|看|瞧瞧|瞅瞅|分析一下|识别一下|读一下)" +
        @"(?:(?:我现在的?|现在的?|当前的?|此刻的?)?(?:我这边的?|我的?|这个|这张|这段|这条|这)?(?:电脑上?的?)?(?:屏幕|画面|窗口|报错|错误|界面|图片|截图|代码|弹窗|视频|提示|网页|页面|图表|题目|屏|图)" +
        @"|这里|这儿|这个|我在干嘛|我在做什么|我在干什么)" +
        @"(?:吧|呀|啊|嘛|呢|吗|好不好|可以吗|行吗|好吗|上.*|里.*|中.*|的.*|怎么.*|为啥.*|为什么.*|这.*|是.*|有.*|帮我.*|告诉我.*|你觉得.*|然后.*|能.*|我.*|哪里.*|什么.*|对不对)?$",
        System.Text.RegularExpressions.RegexOptions.NonBacktracking);
}
