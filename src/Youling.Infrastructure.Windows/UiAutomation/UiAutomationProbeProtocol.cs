using System.Text.Json;
using System.Text.Json.Serialization;

namespace Youling.Infrastructure.Windows.UiAutomation;

public static class UiAutomationProbeProtocol
{
    public const int CurrentVersion = 1;
    public const int MaximumFrameBytes = 256 * 1024;
    public const int MaximumDepth = 16;
    public const int MaximumNodes = 1000;

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 16,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
}

public sealed record UiAutomationLimits(
    int MaximumDepth = 8,
    int MaximumNodes = 200)
{
    public bool IsValid =>
        MaximumDepth is >= 1 and <= UiAutomationProbeProtocol.MaximumDepth
        && MaximumNodes is >= 1 and <= UiAutomationProbeProtocol.MaximumNodes;
}

public sealed record UiAutomationProbeRequest(
    int ProtocolVersion,
    Guid RequestId,
    ulong WindowHandle,
    UiAutomationLimits Limits);

public enum UiAutomationProbeStatus
{
    Ok,
    NoElement,
    AccessDenied,
    Unavailable,
    TimedOut,
    Cancelled,
    InvalidRequest,
    WorkerStartFailed
}

public sealed record UiAutomationBounds(
    int Left,
    int Top,
    int Width,
    int Height);

/// <summary>
/// 有界 UI 结构摘要。故意不包含 Name、Value、AutomationId 或任何文本正文。
/// </summary>
public sealed record UiControlSummary(
    int Depth,
    string ControlType,
    string? ClassName,
    string? FrameworkId,
    UiAutomationBounds Bounds,
    bool IsEnabled,
    bool IsKeyboardFocusable,
    bool HasKeyboardFocus,
    bool IsPassword);

public sealed record UiAutomationProbeResponse(
    int ProtocolVersion,
    Guid RequestId,
    UiAutomationProbeStatus Status,
    IReadOnlyList<UiControlSummary> Controls,
    bool ContainsPasswordField,
    bool Truncated,
    string? ErrorCode);

public interface IUiAutomationProbeClient
{
    ValueTask<UiAutomationProbeResponse> ProbeAsync(
        nint windowHandle,
        UiAutomationLimits? limits = null,
        CancellationToken cancellationToken = default);
}
