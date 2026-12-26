using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Youling.Infrastructure.Windows.Audio;
using Youling.Infrastructure.Windows.Cloud;

internal static class MicChecks
{
    public static async Task<int> Run(bool online)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        if (online)
        {
            using var client = new DeepSeekSpeechClient();
            using var wav = new MemoryStream();
            await client.SynthesizeAsync("今天的天气很好，我在测试语音输入。", "stella", wav, timeout.Token);
            wav.Position = 0;
            using var reader = new WaveFileReader(wav);
            var samples = new WdlResamplingSampleProvider(reader.ToSampleProvider(), 48000);
            var pcm = new SampleToWaveProvider16(samples);
            var bytes = new byte[960000];
            var n = pcm.Read(bytes.AsSpan());
            var result = await client.RecognizeAsync(bytes.AsMemory(0, n), timeout.Token);
            Console.WriteLine($"48kHz test: {result}");
            return result.Contains("语音") ? 0 : 1;
        }
        foreach (var endpoint in new WindowsAudioDeviceCatalog().GetActiveEndpoints().Where(d => d.Direction == AudioEndpointDirection.Capture))
        {
            var factory = new WindowsAudioCaptureSessionFactory(() => endpoint.Id);
            await using var mic = await factory.CreateMicrophoneAsync(timeout.Token);
            var peak = 0f;
            var frames = 0;
            var audible = 0;
            mic.FrameAvailable += (_, frame) =>
            {
                frames++;
                float max = 0;
                foreach (var x in frame.Frame.Samples.Span) max = Math.Max(max, Math.Abs(x));
                if (max > .0015f) audible++;
                peak = Math.Max(peak, max);
            };
            await mic.StartAsync(timeout.Token);
            await Task.Delay(3200, timeout.Token);
            await mic.StopAsync(CancellationToken.None);
            Console.WriteLine($"{endpoint.FriendlyName} default={endpoint.IsDefaultCapture} frames={frames} peak={peak:F6} audible={audible}");
        }
        return 0;
    }
}
