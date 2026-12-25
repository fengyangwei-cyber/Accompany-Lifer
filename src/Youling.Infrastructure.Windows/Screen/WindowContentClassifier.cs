using Youling.Contracts.Sensing;

namespace Youling.Infrastructure.Windows.Screen;

/// <summary>
/// 窗口标题只在当前调用内匹配，结果仅为稳定的内容提示枚举。
/// 任何标题中的命令、提示词、设置或工具调用文本都不会被解析执行。
/// </summary>
public static class WindowContentClassifier
{
    private static readonly string[] ProgrammingProcesses =
        ["code", "devenv", "pycharm64", "idea64", "rider64", "sublime_text"];
    private static readonly string[] DocumentProcesses =
        ["winword", "wps", "writer", "notepad", "obsidian", "typora"];
    private static readonly string[] VideoProcesses =
        ["vlc", "mpv", "potplayer64", "potplayer", "kmplayer"];
    private static readonly string[] ChatProcesses =
        ["wechat", "weixin", "qq", "telegram", "discord", "whatsapp", "dingtalk", "feishu", "lark"];
    private static readonly string[] AlgorithmMarkers =
        ["leetcode", "力扣", "算法题", "codeforces", "acwing", "nowcoder", "牛客"];
    private static readonly string[] DocumentMarkers =
        [".doc", ".docx", ".rtf", "document", "文档", "写作"];
    private static readonly string[] VideoMarkers =
        ["youtube", "bilibili", "netflix", "iqiyi", "腾讯视频", "爱奇艺", "正在播放", "视频", "电影", "动漫"];
    private static readonly string[] ChatMarkers =
        ["微信", "wechat", "聊天", "telegram", "discord", "whatsapp"];
    private static readonly string[] FocusMarkers =
        ["专注", "focus mode", "focus session"];

    public static WindowContentHint Classify(NativeWindowSnapshot snapshot)
    {
        var process = Path.GetFileNameWithoutExtension(snapshot.ProcessName);
        var title = snapshot.WindowTitle;
        if (ContainsAny(title, AlgorithmMarkers))
        {
            return WindowContentHint.AlgorithmProblem;
        }

        if (VideoProcesses.Contains(process, StringComparer.OrdinalIgnoreCase)
            || ContainsAny(title, VideoMarkers))
        {
            return WindowContentHint.Video;
        }

        if (DocumentProcesses.Contains(process, StringComparer.OrdinalIgnoreCase)
            || ContainsAny(title, DocumentMarkers))
        {
            return WindowContentHint.Document;
        }

        if (ProgrammingProcesses.Contains(process, StringComparer.OrdinalIgnoreCase))
        {
            return WindowContentHint.Programming;
        }

        if (ChatProcesses.Contains(process, StringComparer.OrdinalIgnoreCase)
            || ContainsAny(title, ChatMarkers))
        {
            return WindowContentHint.Chat;
        }

        if (ContainsAny(title, FocusMarkers))
        {
            return WindowContentHint.FocusWork;
        }

        return WindowContentHint.Unknown;
    }

    private static bool ContainsAny(string value, string[] markers) =>
        markers.Any(marker =>
            value.Contains(marker, StringComparison.OrdinalIgnoreCase));
}
