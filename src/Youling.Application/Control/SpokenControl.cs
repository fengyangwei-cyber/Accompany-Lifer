namespace Youling.Application.Control;

public enum SpokenAction { None, Quiet, QuietBriefly, Mute, PauseHour, Resume, Focus, Watch, StopScreen, StopMic }

public static class SpokenControl
{
    // 只接受用户主动提交的完整词句。模型回复永远不进入此入口。
    public static SpokenAction Parse(string text) => text.Trim().TrimEnd('。', '！', '.', '!') switch
    {
        "安静一会儿" or "安静一会" => SpokenAction.QuietBriefly,
        "我现在只想自己待着" or "立即安静" => SpokenAction.Quiet,
        "别说了" or "先别说话" or "停止播放" => SpokenAction.Mute,
        "暂停一个小时" or "暂停一小时" => SpokenAction.PauseHour,
        "恢复刚才的功能" or "恢复陪伴" => SpokenAction.Resume,
        "陪我认真工作" => SpokenAction.Focus,
        "一起看这个" => SpokenAction.Watch,
        "别看我的屏幕" => SpokenAction.StopScreen,
        "关闭麦克风" => SpokenAction.StopMic,
        _ => SpokenAction.None
    };
}
