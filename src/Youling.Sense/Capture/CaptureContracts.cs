using Youling.Contracts.Capabilities;

namespace Youling.Sense.Capture;

/// <summary>
/// 最小采集句柄边界。真实 Windows 捕获适配器在后续 B2/B3 中实现；
/// 当前接口用于证明授权、撤销和过期确实控制句柄，而不只是控制界面状态。
/// </summary>
public interface ICaptureAdapter
{
    CapabilityKind Capability { get; }
    bool IsCapturing { get; }
    event EventHandler<CaptureProbeObservedEventArgs>? ProbeObserved;

    ValueTask StartAsync(CaptureActivation activation, CancellationToken cancellationToken);
    ValueTask StopAsync(CancellationToken cancellationToken);
}

public sealed record CaptureActivation(
    SensorLease Lease,
    SystemAudioCaptureScope? SystemAudioScope);

/// <summary>
/// 只用于 B0 假采集器和后续最小测试的无原文探针，不是屏幕或音频载荷。
/// </summary>
public readonly record struct CaptureProbe(Guid ProbeId, DateTimeOffset ObservedAt);

public sealed class CaptureProbeObservedEventArgs(CaptureProbe probe) : EventArgs
{
    public CaptureProbe Probe { get; } = probe;
}

public interface ISenseClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemSenseClock : ISenseClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
