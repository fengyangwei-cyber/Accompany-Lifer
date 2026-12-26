using Youling.Contracts.Sensing;

namespace Youling.Desktop.Integration;

internal static class ScreenReadMessages
{
    public static string For(SceneReadIssue issue, bool forcedWindowChange = false)
    {
        if (forcedWindowChange) issue = SceneReadIssue.WindowChanged;
        return issue switch
        {
            SceneReadIssue.FrameTooLarge =>
                "这个窗口的画面尺寸超过取帧上限，未上传。请先退出跨屏、超宽或超高显示状态，恢复成普通窗口后再试。",
            SceneReadIssue.ProtectedContent =>
                "这个窗口包含密码、支付、会议或受保护画面，按隐私规则不读取，未上传。",
            SceneReadIssue.PolicyBlocked =>
                "这个窗口被本地隐私规则排除了，没有读取也没有上传。请换一个普通应用窗口。",
            SceneReadIssue.VerificationUnavailable =>
                "系统没能确认这个窗口是否含密码框，为安全起见本次没有读取、未上传。请稍后重试，或换成普通应用窗口。",
            SceneReadIssue.Permission =>
                "屏幕读取授权未通过，未上传。请确认单次看屏或共看已经开启，并稍后重试。",
            SceneReadIssue.AccessDenied =>
                "Windows 拒绝读取这个窗口的画面，未上传。请换一个普通应用窗口，避免读取以管理员权限独占显示的窗口。",
            SceneReadIssue.Timeout =>
                "等待窗口画面超时，未上传。请保持目标窗口在前台，再重新读取一次。",
            SceneReadIssue.Unsupported =>
                "当前系统不支持读取窗口画面，未上传。",
            SceneReadIssue.WindowChanged =>
                "读取期间前台窗口发生了变化，未上传。请重新发起，并保持目标窗口在前台。",
            SceneReadIssue.EncodeFailed =>
                "已经读到窗口画面，但生成预览失败，未上传。请重试或先缩小窗口。",
            SceneReadIssue.CaptureFailed =>
                "Windows 这次没有返回可用画面，未上传。请保持目标窗口在前台后重试。",
            _ =>
                "这次没有读到可用的窗口画面，未上传。请保持目标窗口在前台后重试。"
        };
    }
}
