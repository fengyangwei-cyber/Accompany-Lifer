using System.Diagnostics;

namespace Youling.Desktop.Rendering;

public sealed record SurfacePerformanceSnapshot(
    int TargetFps,
    long RenderedFrames,
    double ElapsedSeconds,
    double AverageFps,
    double AverageRenderMilliseconds,
    double MaximumRenderMilliseconds,
    double CpuSeconds,
    double WorkingSetMegabytes);

/// <summary>
/// 只记录帧数、耗时与资源数值，不记录屏幕内容、输入或语音。
/// </summary>
public sealed class SurfacePerformanceMonitor
{
    private readonly Stopwatch _wallClock = new();
    private readonly Process _process = Process.GetCurrentProcess();
    private TimeSpan _cpuAtStart;
    private long _frames;
    private double _renderMilliseconds;
    private double _maxRenderMilliseconds;

    public SurfacePerformanceMonitor(int targetFps)
    {
        if (targetFps is not 30 and not 60)
        {
            throw new ArgumentOutOfRangeException(nameof(targetFps), "Probe target must be 30 or 60 FPS.");
        }

        TargetFps = targetFps;
    }

    public int TargetFps { get; }

    public void Start()
    {
        _process.Refresh();
        _cpuAtStart = _process.TotalProcessorTime;
        _wallClock.Restart();
    }

    public void RecordFrame(double renderMilliseconds)
    {
        if (_wallClock.IsRunning)
        {
            _frames++;
            _renderMilliseconds += renderMilliseconds;
            _maxRenderMilliseconds = Math.Max(_maxRenderMilliseconds, renderMilliseconds);
        }
    }

    public SurfacePerformanceSnapshot Stop()
    {
        _wallClock.Stop();
        _process.Refresh();
        var elapsed = Math.Max(_wallClock.Elapsed.TotalSeconds, 0.001);
        return new SurfacePerformanceSnapshot(
            TargetFps,
            _frames,
            elapsed,
            _frames / elapsed,
            _frames == 0 ? 0 : _renderMilliseconds / _frames,
            _maxRenderMilliseconds,
            Math.Max(0, (_process.TotalProcessorTime - _cpuAtStart).TotalSeconds),
            _process.WorkingSet64 / 1024d / 1024d);
    }
}
