using System.IO;
using NAudio.Wave;
using Youling.Desktop.Integration;
using Youling.Infrastructure.Windows.Cloud;

internal static class VoiceChecks
{
    public static int Run(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var phrases = new[] { "早上好呀！今天也要轻松一点。", "别怕，我在这里陪你，慢一点也没关系。" };
            var early = new StreamingTextChunker();
            if (early.Feed("嗯，").Count != 0) throw new InvalidDataException("过短语气词不应立即切句。");
            var first = early.Feed("嗯，我在这里陪你。");
            if (first.Count != 1 || first[0] != "嗯，我在这里陪你。")
                throw new InvalidDataException("首句没有及时切分。");
            var comma = new StreamingTextChunker();
            var quick = comma.Feed("如果你今天真的很累，");
            if (quick.Count != 1 || !quick[0].EndsWith('，'))
                throw new InvalidDataException("较长前半句没有提前开始合成。");
            var tail = comma.Complete("如果你今天真的很累，就先休息一下。");
            if (tail.Count != 1 || tail[0] != "就先休息一下。")
                throw new InvalidDataException("收尾文字没有完整送入语音合成。");
            if (VoiceLeadCache.SelectKind("今天有点累，想和你说说", false) != VoiceLeadKind.Comfort ||
                VoiceLeadCache.SelectKind("帮我分析一个复杂问题", true) != VoiceLeadKind.Thinking ||
                VoiceLeadCache.SelectKind("今天中午吃了面条", false) != VoiceLeadKind.Listening)
                throw new InvalidDataException("语音接话语气选择错误。");
            Console.WriteLine("Streaming speech chunker OK");
            using (var probe = new DeepSeekSpeechClient())
            {
                if (!probe.IsConfigured)
                {
                    Console.WriteLine("DeepSeek speech not configured; skipped online voice check.");
                    return 0;
                }
            }
            if (Environment.GetEnvironmentVariable("YOULING_PCM_ONLY") is { Length: > 0 } pcmRequest)
            {
                using var client = new DeepSeekSpeechClient();
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var profile = NeuralVoiceCatalog.Resolve(pcmRequest == "1" ? "星晓 · 自然女声" : pcmRequest);
                var session = client.OpenPcmStreamAsync(profile.ApiVoice, deadline.Token).GetAwaiter().GetResult();
                long firstByteMs = 0, total = 0;
                long firstAudioMs = 0;
                using var player = pcmRequest == "1" ? null : new PcmStreamPlayer(profile, 35, () =>
                    firstAudioMs = watch.ElapsedMilliseconds);
                try
                {
                    session.EnqueueText("你好，我在听。");
                    session.CompleteText();
                    while (session.ReceivePcmAsync(deadline.Token).GetAwaiter().GetResult() is { } chunk)
                    {
                        if (firstByteMs == 0) firstByteMs = watch.ElapsedMilliseconds;
                        total += chunk.Length;
                        player?.AddPcm(chunk);
                    }
                    if (player != null) player.CompleteAsync(deadline.Token).GetAwaiter().GetResult();
                }
                finally { session.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
                if (total < 9_600) throw new InvalidDataException("PCM 数据不足。");
                Console.WriteLine($"PCM streaming OK: {profile.Id}, first byte {firstByteMs}ms, audio start {firstAudioMs}ms, {total} bytes, {total / 48000d:F1}s");
                return 0;
            }
            for (var i = 0; i < NeuralVoiceCatalog.Voices.Count; i++)
            {
                var profile = NeuralVoiceCatalog.Voices[i];
                var preferences = new CompanionPreferences(Voice: profile.DisplayName);
                var path = Path.Combine(directory, $"voice-{i}.wav");
                var watch = System.Diagnostics.Stopwatch.StartNew();
                NeuralVoiceService.SynthesizeAsync(phrases[i % phrases.Length], preferences, path,
                    new CancellationTokenSource(TimeSpan.FromSeconds(50)).Token).GetAwaiter().GetResult();
                watch.Stop();
                var bytes = File.ReadAllBytes(path);
                if (bytes.Length < 1_000 || bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' ||
                    bytes[3] != 'F' || bytes[8] != 'W' || bytes[9] != 'A' || bytes[10] != 'V' || bytes[11] != 'E')
                    throw new InvalidDataException("语音文件无效：" + profile.DisplayName);
                using var reader = new WaveFileReader(path);
                if (reader.TotalTime <= TimeSpan.Zero || reader.WaveFormat.Channels != 1)
                    throw new InvalidDataException("语音时长或声道无效：" + profile.DisplayName);
                Console.WriteLine($"{profile.Id}: {bytes.Length} bytes, {reader.TotalTime.TotalSeconds:F1}s, {reader.WaveFormat.SampleRate} Hz, synth {watch.ElapsedMilliseconds}ms");
            }
            Console.WriteLine("Neural voice OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
