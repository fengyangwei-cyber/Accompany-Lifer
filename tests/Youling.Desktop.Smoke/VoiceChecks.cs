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
            using (var probe = new DeepSeekSpeechClient())
            {
                if (!probe.IsConfigured)
                {
                    Console.WriteLine("DeepSeek speech not configured; skipped online voice check.");
                    return 0;
                }
            }
            for (var i = 0; i < NeuralVoiceCatalog.Voices.Count; i++)
            {
                var profile = NeuralVoiceCatalog.Voices[i];
                var preferences = new CompanionPreferences(Voice: profile.DisplayName);
                var path = Path.Combine(directory, $"voice-{i}.wav");
                NeuralVoiceService.SynthesizeAsync(phrases[i % phrases.Length], preferences, path,
                    new CancellationTokenSource(TimeSpan.FromSeconds(50)).Token).GetAwaiter().GetResult();
                var bytes = File.ReadAllBytes(path);
                if (bytes.Length < 1_000 || bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' ||
                    bytes[3] != 'F' || bytes[8] != 'W' || bytes[9] != 'A' || bytes[10] != 'V' || bytes[11] != 'E')
                    throw new InvalidDataException("语音文件无效：" + profile.DisplayName);
                using var reader = new WaveFileReader(path);
                if (reader.TotalTime <= TimeSpan.Zero || reader.WaveFormat.Channels != 1)
                    throw new InvalidDataException("语音时长或声道无效：" + profile.DisplayName);
                Console.WriteLine($"{profile.Id}: {bytes.Length} bytes, {reader.TotalTime.TotalSeconds:F1}s, {reader.WaveFormat.SampleRate} Hz");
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
