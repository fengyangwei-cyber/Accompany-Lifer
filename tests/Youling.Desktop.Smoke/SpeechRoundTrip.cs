using System.Diagnostics;
using System.IO;
using Youling.Application.Expressions;
using Youling.Desktop.Integration;
using Youling.Infrastructure.Windows.Cloud;

internal static class SpeechRoundTrip
{
    public static async Task<int> RunAsync(bool online)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        var token = timeout.Token;
        var profile = NeuralVoiceCatalog.Resolve(CompanionPreferences.Load().Voice);
        foreach (var legacy in new[] { "星糖 · 元气轻快", "星语 · 温柔舒缓", "stella-lively", "stella-warm" })
            if (NeuralVoiceCatalog.Resolve(legacy).ApiVoice != "stella") throw new InvalidDataException(legacy);
        foreach (var legacy in new[] { "潮汐 · 沉稳低语", "晴川 · 清朗明快", "tide-clear", "tide-calm" })
            if (NeuralVoiceCatalog.Resolve(legacy).ApiVoice != "tide") throw new InvalidDataException(legacy);
        Console.WriteLine($"Native voice: {profile.DisplayName}");
        using (var tiny = new PcmStreamPlayer(0))
        {
            tiny.AddPcm(new byte[401]);
            tiny.AddPcm(new byte[399]);
            await tiny.CompleteAsync(token).WaitAsync(TimeSpan.FromSeconds(3));
            if (!tiny.HasStarted) throw new InvalidDataException("Short PCM failed.");
        }
        using (var empty = new PcmStreamPlayer(0))
        {
            try { await empty.CompleteAsync(token); return 1; }
            catch (IOException) { }
        }
        using (var jitter = new PcmStreamPlayer(0))
        {
            // 先播放 280 毫秒，再故意等缓存接近耗尽；保护应在读空前暂停，
            // 续入 180 毫秒后继续，避免把网络抖动变成填零断音。
            jitter.AddPcm(new byte[24_000 * 2 * 280 / 1_000]);
            await Task.Delay(340, token);
            jitter.AddPcm(new byte[24_000 * 2 * 180 / 1_000]);
            await Task.Delay(80, token);
            jitter.AddPcm(new byte[24_000 * 2 * 80 / 1_000]);
            await jitter.CompleteAsync(token).WaitAsync(TimeSpan.FromSeconds(3));
            if (!jitter.HasStarted || jitter.RebufferCount == 0)
                throw new InvalidDataException("Jitter buffer did not protect low-water playback.");
            Console.WriteLine($"Jitter buffer protected {jitter.RebufferCount} low-water pause.");
        }
        Console.WriteLine("Short, odd packet, empty audio and jitter checks passed.");
        if (!online) return 0;
        using var dialogue = DialogueClient.FromEnvironment() ?? throw new InvalidOperationException("Missing gateway.");
        using var speech = new DeepSeekSpeechClient();
        using var input = new MemoryStream();
        await speech.SynthesizeAsync("你好，请用一句话告诉我，天空是什么颜色的？", profile.ApiVoice, input, token);
        Console.WriteLine($"Test WAV: {input.Length} bytes");
        var timer = Stopwatch.StartNew();
        var transcript = await speech.RecognizeWaveAsync(input.ToArray(), token);
        if (!transcript.Contains("天空")) throw new InvalidDataException("ASR mismatch.");
        Console.WriteLine($"ASR OK: {timer.ElapsedMilliseconds} ms");
        timer.Restart();
        long first = 0;
        var reply = await dialogue.AskAsync(transcript, token, progress: partial =>
        {
            if (partial.Length > 0 && first == 0) first = timer.ElapsedMilliseconds;
        });
        Console.WriteLine($"Chat: first {first} ms, {reply.Length} chars");
        timer.Restart();
        await using var pcm = await speech.OpenPcmStreamAsync(profile.ApiVoice, token);
        using var player = new PcmStreamPlayer(24, () => Console.WriteLine($"Playback start {timer.ElapsedMilliseconds} ms"));
        pcm.EnqueueText(reply);
        pcm.CompleteText();
        long count = 0;
        while (await pcm.ReceivePcmAsync(token) is { } chunk)
        {
            await player.WaitForSpaceAsync(chunk.Length, token);
            player.AddPcm(chunk);
            count += chunk.Length;
        }
        await player.CompleteAsync(token);
        Console.WriteLine($"Playback complete: {count / 48000d:F2} s, total {timer.ElapsedMilliseconds} ms");
        return count > 4800 && player.HasStarted ? 0 : 1;
    }
}
