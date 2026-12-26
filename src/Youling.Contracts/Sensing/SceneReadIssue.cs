namespace Youling.Contracts.Sensing;

/// <summary>
/// 单帧窗口读取失败的中性原因。只描述本地策略或抓帧阶段，不携带窗口标题、控件或画面内容。
/// </summary>
public enum SceneReadIssue
{
    None,
    Permission,
    ProtectedContent,
    PolicyBlocked,
    VerificationUnavailable,
    FrameTooLarge,
    AccessDenied,
    Timeout,
    Unsupported,
    WindowChanged,
    CaptureFailed,
    EncodeFailed,
    Unavailable
}
