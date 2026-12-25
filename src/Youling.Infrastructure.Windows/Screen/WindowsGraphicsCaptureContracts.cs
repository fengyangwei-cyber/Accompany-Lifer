namespace Youling.Infrastructure.Windows.Screen;

public enum WindowsGraphicsCaptureStatus
{
    Captured,
    Unsupported,
    AccessDenied,
    WindowUnavailable,
    ProtectedOrBlack,
    TimedOut,
    FrameTooLarge,
    DeviceLost,
    Failed
}

/// <summary>
/// 单帧 BGRA8 像素。对象由调用方拥有；Dispose 会清零并归还共享数组，
/// 不允许把像素写入日志、遥测、磁盘队列或模型请求。
/// </summary>
public sealed class CapturedScreenFrame : IDisposable
{
    private byte[]? _pixels;

    internal CapturedScreenFrame(
        byte[] pixels,
        int width,
        int height,
        int rowPitch,
        DateTimeOffset observedAt)
    {
        _pixels = pixels;
        Width = width;
        Height = height;
        RowPitch = rowPitch;
        ObservedAt = observedAt;
    }

    public int Width { get; }
    public int Height { get; }
    public int RowPitch { get; }
    public DateTimeOffset ObservedAt { get; }
    public ReadOnlyMemory<byte> Pixels =>
        _pixels ?? throw new ObjectDisposedException(nameof(CapturedScreenFrame));

    public void Dispose()
    {
        var pixels = Interlocked.Exchange(ref _pixels, null);
        if (pixels is null)
        {
            return;
        }

        Array.Clear(pixels);
        System.Buffers.ArrayPool<byte>.Shared.Return(pixels);
    }
}

public sealed record WindowsGraphicsCaptureResult(
    WindowsGraphicsCaptureStatus Status,
    CapturedScreenFrame? Frame,
    string? ErrorCode);

public sealed record WindowsGraphicsCaptureLimits(
    int MaximumDimension = 8192,
    long MaximumFrameBytes = 64L * 1024 * 1024,
    int FramePoolBufferCount = 2)
{
    public bool IsValid =>
        MaximumDimension is >= 64 and <= 16_384
        && MaximumFrameBytes is >= 16_384 and <= 256L * 1024 * 1024
        && FramePoolBufferCount is >= 1 and <= 4;
}
