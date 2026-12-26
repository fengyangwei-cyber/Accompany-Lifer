using System.IO;
using SkiaSharp;
using Youling.Contracts.Sensing;

namespace Youling.Desktop.Integration;

internal enum AutonomousFrameDecision
{
    Waiting,
    Ready,
    Unchanged,
    Throttled
}

/// <summary>
/// 自主看屏的一次运行期状态。这里只保存低分辨率画面指纹和最近发送时间，不保存截图。
/// </summary>
internal sealed class AutonomousScreenSession
{
    public const int HourlyObservationLimit = 20;
    public const int RunObservationLimit = 160;
    private const long InitialSettleMilliseconds = 1_200;

    private readonly long _started;
    private readonly Queue<long> _sentAt = new();
    private byte[]? _lastSignature;
    private long _window;
    private long _foreground;
    private long _stableAfter;
    private bool _retryUsed;
    private long _nextCaptureAt;
    private SceneKind _scene = SceneKind.Unknown;
    private ScreenCadence _cadence = ScreenObservationPolicy.For(SceneKind.Unknown);
    private long _lastCommentAt = long.MinValue / 2;

    public AutonomousScreenSession(long started)
    {
        _started = started;
        _nextCaptureAt = started + InitialSettleMilliseconds;
    }

    public int Sent { get; private set; }
    public SceneKind Scene => _scene;
    public TimeSpan Cadence => _cadence.Interval;
    public string LastComment { get; private set; } = "";

    public bool FrameDue(long now)
    {
        Prune(now);
        return Sent < RunObservationLimit
            && _sentAt.Count < HourlyObservationLimit
            && now >= _stableAfter && now >= _nextCaptureAt;
    }

    public void Defer(long now, SceneReadIssue issue)
    {
        var delay = issue switch
        {
            SceneReadIssue.ProtectedContent or SceneReadIssue.PolicyBlocked => 6_000,
            SceneReadIssue.WindowChanged => 2_500,
            SceneReadIssue.VerificationUnavailable => 20_000,
            SceneReadIssue.Timeout or SceneReadIssue.AccessDenied or SceneReadIssue.CaptureFailed => 15_000,
            SceneReadIssue.FrameTooLarge => 30_000,
            _ => 8_000
        };
        _nextCaptureAt = now + delay;
    }

    public void ObserveScene(SceneKind scene, long now)
    {
        if (scene == _scene) return;
        _scene = scene;
        _cadence = ScreenObservationPolicy.For(scene);
        // Local scene hints can alternate with the visual classification. They must
        // never postpone an already scheduled frame or reset a foreground switch.
        if (Sent > 0 && _window == _foreground)
            _nextCaptureAt = Math.Min(_nextCaptureAt, now + (long)_cadence.Interval.TotalMilliseconds);
    }

    /// <summary>
    /// 只在本机观察前台句柄是否变化；不读取标题、进程或内容。切换到新窗口时把等待缩短到约两秒。
    /// </summary>
    public void ObserveForeground(nint handle, long now)
    {
        if (handle == 0) return;
        var value = handle.ToInt64();
        if (_foreground != 0 && value != _foreground)
        {
            _stableAfter = now + 2_000;
            if (value != _window) _nextCaptureAt = _stableAfter;
        }
        _foreground = value;
    }

    public void AnalysisFailed(long now)
    {
        // A failed upload still consumes budget. Retry an identical image only once.
        if (_window != _foreground) return;
        if (!_retryUsed) _lastSignature = null;
        _retryUsed = true;
        Defer(now, SceneReadIssue.Timeout);
    }

    public void AnalysisSucceeded() => _retryUsed = false;

    public AutonomousFrameDecision Evaluate(long window, byte[] jpeg, long now, SceneKind scene)
    {
        Prune(now);
        if (Sent >= RunObservationLimit || _sentAt.Count >= HourlyObservationLimit)
            return AutonomousFrameDecision.Throttled;
        if (now < _nextCaptureAt || now < _stableAfter) return AutonomousFrameDecision.Waiting;
        if (window == 0 || jpeg.Length == 0) return AutonomousFrameDecision.Unchanged;

        using var image = SKBitmap.Decode(jpeg) ?? throw new InvalidDataException();
        using var small = image.Resize(new SKImageInfo(48, 32, SKColorType.Gray8, SKAlphaType.Opaque),
            new SKSamplingOptions(SKFilterMode.Linear)) ?? throw new InvalidDataException();
        var signature = small.GetPixelSpan().ToArray();
        var sameWindow = window == _window && _lastSignature != null;
        if (sameWindow)
        {
            var changed = 0;
            for (var index = 0; index < signature.Length; index++)
                if (Math.Abs(signature[index] - _lastSignature![index]) > 24) changed++;
            if (changed * 100d < signature.Length * _cadence.ChangePercent)
            {
                _nextCaptureAt = now + (long)_cadence.Interval.TotalMilliseconds;
                return AutonomousFrameDecision.Unchanged;
            }
        }

        if (_window != window || _lastSignature != null) _retryUsed = false;
        _window = window;
        _lastSignature = signature;
        Sent++;
        _sentAt.Enqueue(now);
        ObserveScene(scene, now);
        _nextCaptureAt = now + (long)_cadence.Interval.TotalMilliseconds;
        return AutonomousFrameDecision.Ready;
    }

    public bool CanSpeak(long now, SceneKind scene)
    {
        var cooldown = scene switch
        {
            SceneKind.WatchingVideo => 20_000,
            SceneKind.CasualConversation => 60_000,
            SceneKind.Unknown => 90_000,
            _ => 120_000
        };
        return now - _lastCommentAt >= cooldown;
    }

    public void MarkSpoke(long now, string comment)
    {
        _lastCommentAt = now;
        LastComment = comment;
    }

    public TimeSpan RunElapsed(long now) => TimeSpan.FromMilliseconds(Math.Max(0, now - _started));

    private void Prune(long now)
    {
        while (_sentAt.Count > 0 && now - _sentAt.Peek() >= 3_600_000)
            _sentAt.Dequeue();
    }
}
