namespace Youling.Sense.Voice;

/// <summary>
/// 单次按住说话的能量判句。唤醒门服务于实时打断，阈值偏保守；
/// 听写已经由用户明确授权，因此这里单独按环境底噪判断轻声与停顿。
/// 只分析本机内存中的 10 毫秒帧，不保存音频，也不上传判断结果。
/// </summary>
public sealed class DictationCapturePolicy
{
    private const double AbsoluteSpeechFloorDbfs = -55d;
    private const double NoiseMarginDb = 8d;
    private const double NoiseFloorSmoothing = 0.04d;
    private const int FramesPerSecond = 100;

    private double? _noiseFloorDbfs;
    private int _consecutiveSpeech;
    private int _voicedFrames;
    private int _quietFrames;
    private int _observedFrames;

    public bool SpeechStarted { get; private set; }
    public bool SpeechEnded { get; private set; }
    public bool InitialSilenceExpired => !SpeechStarted && _observedFrames >= 350;
    public bool HasUsableSpeech => _voicedFrames >= 6;

    public void Observe(ReadOnlySpan<float> frame)
    {
        while (!frame.IsEmpty)
        {
            var count = Math.Min(480, frame.Length);
            ObserveFrame(frame[..count]);
            frame = frame[count..];
        }
    }

    private void ObserveFrame(ReadOnlySpan<float> frame)
    {
        _observedFrames++;
        var rmsDbfs = RmsDbfs(frame);
        var noiseFloorDbfs = _noiseFloorDbfs ?? -65d;
        var threshold = Math.Max(AbsoluteSpeechFloorDbfs, noiseFloorDbfs + NoiseMarginDb);
        var speech = rmsDbfs >= threshold;
        // 只让确定较安静的帧更新底噪。第一句话即使离麦克风很近、音量很大，
        // 也不会把底噪抬到抢在自己前面导致整句被忽略。
        if (!speech)
        {
            _noiseFloorDbfs = _noiseFloorDbfs is null
                ? Math.Clamp(rmsDbfs, -90d, -55d)
                : (_noiseFloorDbfs.Value * (1d - NoiseFloorSmoothing)) + (rmsDbfs * NoiseFloorSmoothing);
        }

        if (!SpeechStarted)
        {
            _consecutiveSpeech = speech ? _consecutiveSpeech + 1 : 0;
            if (_consecutiveSpeech < 2) return;
            SpeechStarted = true;
            _voicedFrames = _consecutiveSpeech;
            _quietFrames = 0;
            return;
        }

        if (speech)
        {
            _voicedFrames++;
            _quietFrames = 0;
            return;
        }

        _quietFrames++;
        if (_quietFrames >= 85) SpeechEnded = true;
    }

    private static double RmsDbfs(ReadOnlySpan<float> samples)
    {
        double sumSquares = 0d;
        foreach (var sample in samples)
        {
            var value = Math.Clamp(sample, -1f, 1f);
            sumSquares += value * value;
        }
        var rms = Math.Sqrt(sumSquares / samples.Length);
        return rms <= 1e-9 ? -180d : 20d * Math.Log10(rms);
    }
}
