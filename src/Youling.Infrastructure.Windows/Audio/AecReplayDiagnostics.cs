namespace Youling.Infrastructure.Windows.Audio;

public sealed record AecReplayResult(
    int FramesProcessed,
    double EchoRms,
    double OutputRms,
    double AttenuationDb,
    long NativeErrors);

/// <summary>
/// 不依赖文件或真实设备的确定性 AEC 回放。输入是内存中的合成远端噪声和
/// 40 ms 延迟回声；只输出聚合数值，不保存或打印原始音频。
/// </summary>
public static class AecReplayDiagnostics
{
    private const int FrameCount = 500;
    private const int TailFrameCount = 100;
    private const int EchoDelayFrames = 4;
    private const float EchoGain = 0.5f;

    public static AecReplayResult RunSelfTest(
        IAudioProcessingPipeline pipeline,
        int randomSeed = 20_261_225)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (pipeline.Status.IsMicrophoneProcessingActive)
        {
            throw new InvalidOperationException(
                "AEC self-test requires an inactive microphone pipeline.");
        }

        var random = new Random(randomSeed);
        var farFrames = Enumerable.Range(0, FrameCount)
            .Select(_ =>
            {
                var frame = new float[WebRtcAudioProcessingPipeline.FrameSizeSamples];
                for (var sample = 0; sample < frame.Length; sample++)
                {
                    frame[sample] = (float)((random.NextDouble() * 2d - 1d) * 0.2d);
                }

                return frame;
            })
            .ToArray();
        var processedTail = new List<float>(
            TailFrameCount * WebRtcAudioProcessingPipeline.FrameSizeSamples);
        var maximumSamples =
            TailFrameCount * WebRtcAudioProcessingPipeline.FrameSizeSamples;
        EventHandler<ProcessedAudioFrameEventArgs> handler = (_, eventArgs) =>
        {
            processedTail.AddRange(eventArgs.Samples.Span.ToArray());
            if (processedTail.Count > maximumSamples)
            {
                processedTail.RemoveRange(0, processedTail.Count - maximumSamples);
            }
        };

        pipeline.FrameProcessed += handler;
        try
        {
            pipeline.BeginMicrophone();
            for (var frame = 0; frame < farFrames.Length; frame++)
            {
                pipeline.ProcessReference(farFrames[frame]);
                var near = new float[WebRtcAudioProcessingPipeline.FrameSizeSamples];
                if (frame >= EchoDelayFrames)
                {
                    for (var sample = 0; sample < near.Length; sample++)
                    {
                        near[sample] =
                            farFrames[frame - EchoDelayFrames][sample] * EchoGain;
                    }
                }

                pipeline.ProcessMicrophone(near);
            }

            var echoedTail = farFrames
                .Skip(farFrames.Length - TailFrameCount - EchoDelayFrames)
                .Take(TailFrameCount)
                .SelectMany(frame => frame)
                .Select(sample => sample * EchoGain);
            var echoRms = RootMeanSquare(echoedTail);
            var outputRms = RootMeanSquare(processedTail);
            var attenuationDb = outputRms <= double.Epsilon
                ? 120d
                : 20d * Math.Log10(echoRms / outputRms);
            foreach (var frame in farFrames)
            {
                Array.Clear(frame);
            }

            return new AecReplayResult(
                FrameCount,
                echoRms,
                outputRms,
                attenuationDb,
                pipeline.Status.NativeErrors);
        }
        finally
        {
            pipeline.FrameProcessed -= handler;
            pipeline.EndMicrophone();
            processedTail.Clear();
        }
    }

    private static double RootMeanSquare(IEnumerable<float> samples)
    {
        double sumSquares = 0;
        var count = 0;
        foreach (var sample in samples)
        {
            sumSquares += sample * sample;
            count++;
        }

        return count == 0 ? 0 : Math.Sqrt(sumSquares / count);
    }
}
