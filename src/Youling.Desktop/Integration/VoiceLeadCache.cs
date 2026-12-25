using System.Collections.Concurrent;
using System.IO;
using Youling.Gateway.Protocol;

namespace Youling.Desktop.Integration;

internal enum VoiceLeadKind
{
    Listening,
    Thinking,
    Comfort
}

/// <summary>
/// 预先合成少量无个人内容的自然接话声，用它在模型和长句语音准备期间立即开口。
/// 只按实际需要的语气懒生成，缓存不保存对话内容。
/// </summary>
internal static class VoiceLeadCache
{
    private static readonly ConcurrentDictionary<string, Task> Warming = new(StringComparer.Ordinal);

    public static string DirectoryPath => Path.Combine(CloudPreferences.DirectoryPath, "voice-leads");
    public static string PathFor(NeuralVoiceProfile profile, VoiceLeadKind kind) =>
        Path.Combine(DirectoryPath, profile.Id, kind.ToString().ToLowerInvariant() + ".wav");

    public static VoiceLeadKind SelectKind(string userText, bool thoughtful)
    {
        if (thoughtful) return VoiceLeadKind.Thinking;
        return ContainsComfort(userText) ? VoiceLeadKind.Comfort : VoiceLeadKind.Listening;
    }

    public static VoiceLeadKind SelectKindForReply(string reply) =>
        ContainsComfort(reply) ? VoiceLeadKind.Comfort : VoiceLeadKind.Listening;

    public static void WarmInBackground(NeuralVoiceProfile profile, VoiceLeadKind kind = VoiceLeadKind.Listening)
    {
        MigrateLegacy(profile);
        var path = PathFor(profile, kind);
        if (File.Exists(path) && new FileInfo(path).Length > 1_000) return;
        var key = profile.Id + ":" + kind;
        _ = Warming.GetOrAdd(key, _ => CreateAsync(profile, kind, path));
    }

    public static bool TryCopyLead(NeuralVoiceProfile profile, VoiceLeadKind preferred,
        string targetDirectory, out string copy)
    {
        MigrateLegacy(profile);
        var cached = PathFor(profile, preferred);
        if (!Usable(cached))
        {
            WarmInBackground(profile, preferred);
            cached = PathFor(profile, VoiceLeadKind.Listening);
        }
        if (!Usable(cached))
        {
            foreach (var kind in Enum.GetValues<VoiceLeadKind>())
            {
                cached = PathFor(profile, kind);
                if (Usable(cached)) break;
            }
        }
        copy = "";
        if (!Usable(cached)) return false;
        var target = Path.Combine(targetDirectory, "lead-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            File.Copy(cached, target, false);
            copy = target;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool ContainsComfort(string text) =>
        new[] { "累", "难受", "难过", "委屈", "烦", "崩", "哭", "害怕", "疼", "辛苦", "别怕", "抱抱", "慢慢" }
            .Any(word => text.Contains(word, StringComparison.Ordinal));

    private static bool Usable(string path) => File.Exists(path) && new FileInfo(path).Length > 1_000;

    private static void MigrateLegacy(NeuralVoiceProfile profile)
    {
        var legacy = Path.Combine(DirectoryPath, profile.Id + ".wav");
        if (!Usable(legacy)) return;
        var target = PathFor(profile, VoiceLeadKind.Listening);
        if (Usable(target)) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(legacy, target, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static async Task CreateAsync(NeuralVoiceProfile profile, VoiceLeadKind kind, string path)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await NeuralVoiceService.SynthesizeAsync(LeadText(kind),
                new CompanionPreferences(Voice: profile.DisplayName), temporary, CancellationToken.None);
            File.Move(temporary, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or Youling.Infrastructure.Windows.Cloud.DeepSeekSpeechException or OperationCanceledException)
        {
            try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        finally { Warming.TryRemove(profile.Id + ":" + kind, out _); }
    }

    private static string LeadText(VoiceLeadKind kind) => kind switch
    {
        VoiceLeadKind.Thinking => "嗯……让我认真想一想。",
        VoiceLeadKind.Comfort => "我在呢，慢慢说。",
        _ => "嗯，我在听。"
    };
}
