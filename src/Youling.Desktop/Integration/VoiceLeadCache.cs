using System.Collections.Concurrent;
using System.IO;
using Youling.Gateway.Protocol;

namespace Youling.Desktop.Integration;

/// <summary>
/// 预先合成一小句无个人内容的自然接话声，用它在模型和长句语音准备期间立即开口。
/// 缓存只保存固定短语的音频，不保存对话内容。
/// </summary>
internal static class VoiceLeadCache
{
    private const string LeadText = "嗯，我在听。";
    private static readonly ConcurrentDictionary<string, Task> Warming = new(StringComparer.Ordinal);

    public static string DirectoryPath => Path.Combine(CloudPreferences.DirectoryPath, "voice-leads");
    public static string PathFor(NeuralVoiceProfile profile) => Path.Combine(DirectoryPath, profile.Id + ".wav");

    public static void WarmInBackground(NeuralVoiceProfile profile)
    {
        var path = PathFor(profile);
        if (File.Exists(path) && new FileInfo(path).Length > 1_000) return;
        _ = Warming.GetOrAdd(profile.Id, _ => CreateAsync(profile, path));
    }

    public static bool TryCopyLead(NeuralVoiceProfile profile, string targetDirectory, out string copy)
    {
        copy = "";
        var cached = PathFor(profile);
        if (!File.Exists(cached) || new FileInfo(cached).Length < 1_000) return false;
        var target = Path.Combine(targetDirectory, "lead-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            File.Copy(cached, target, false);
            copy = target;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static async Task CreateAsync(NeuralVoiceProfile profile, string path)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            await NeuralVoiceService.SynthesizeAsync(LeadText,
                new CompanionPreferences(Voice: profile.DisplayName), temporary, CancellationToken.None);
            File.Move(temporary, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or Youling.Infrastructure.Windows.Cloud.DeepSeekSpeechException or OperationCanceledException)
        {
            try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        finally { Warming.TryRemove(profile.Id, out _); }
    }
}
