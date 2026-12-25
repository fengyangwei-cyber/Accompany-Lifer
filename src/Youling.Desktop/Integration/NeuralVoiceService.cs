using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Youling.Infrastructure.Windows.Cloud;

namespace Youling.Desktop.Integration;

internal static class NeuralVoiceService
{
    public static async Task SynthesizeAsync(string text, CompanionPreferences preferences,
        string path, CancellationToken token)
    {
        var spoken = NeuralVoiceCatalog.Prepare(text);
        if (spoken.Length == 0) throw new ArgumentException("没有可朗读的文字。", nameof(text));
        var profile = NeuralVoiceCatalog.Resolve(preferences.Voice);
        var raw = path + ".raw.wav";
        try
        {
            using var client = new DeepSeekSpeechClient();
            await using (var file = new FileStream(raw, FileMode.Create, FileAccess.Write, FileShare.None,
                16 * 1024, FileOptions.Asynchronous))
            {
                await client.SynthesizeAsync(spoken, profile.ApiVoice, file, token);
                await file.FlushAsync();
            }
            if (Math.Abs(profile.PitchFactor - 1f) < .001f)
            {
                File.Move(raw, path, true);
                return;
            }
            using var reader = new WaveFileReader(raw);
            var shaped = new SmbPitchShiftingSampleProvider(reader.ToSampleProvider())
            {
                PitchFactor = profile.PitchFactor
            };
            WaveFileWriter.CreateWaveFile16(path, shaped);
        }
        finally
        {
            try { File.Delete(raw); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
