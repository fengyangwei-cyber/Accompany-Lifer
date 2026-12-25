using System.IO;
using System.Text.Json;
using Youling.Gateway.Protocol;

namespace Youling.Desktop.Integration;

internal sealed record CharacterBond(int Interactions, DateTimeOffset LastInteraction);
internal sealed record CharacterBondSnapshot(int Version, Dictionary<string, CharacterBond> Bonds);

/// <summary>
/// 每个角色分别积累互动次数和关系阶段，只保存计数与最后互动时间，不保存聊天内容。
/// </summary>
internal static class CharacterBondStore
{
    private static readonly object Sync = new();
    private static string FilePath => Path.Combine(CloudPreferences.DirectoryPath, "character-bonds.json");

    public static CharacterBond Record(string? archetypeId)
    {
        if (string.IsNullOrWhiteSpace(archetypeId)) return new CharacterBond(0, DateTimeOffset.MinValue);
        lock (Sync)
        {
            var snapshot = Load();
            var previous = snapshot.Bonds.GetValueOrDefault(archetypeId) ??
                new CharacterBond(0, DateTimeOffset.MinValue);
            var updated = new CharacterBond(previous.Interactions + 1, DateTimeOffset.UtcNow);
            snapshot.Bonds[archetypeId] = updated;
            try { CloudPreferences.Write(FilePath, JsonSerializer.SerializeToUtf8Bytes(snapshot)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return updated;
        }
    }

    public static CharacterBond Get(string? archetypeId)
    {
        if (string.IsNullOrWhiteSpace(archetypeId)) return new CharacterBond(0, DateTimeOffset.MinValue);
        lock (Sync) return Load().Bonds.GetValueOrDefault(archetypeId) ??
            new CharacterBond(0, DateTimeOffset.MinValue);
    }

    public static string Describe(string? archetypeId) => DescribeCount(Get(archetypeId).Interactions);

    public static string DescribeCount(int interactions) => interactions switch
    {
        < 5 => "刚刚认识，还在熟悉彼此的节奏",
        < 20 => "渐渐熟悉，会主动记住彼此的小事",
        < 50 => "互相信任，语气和动作更自然亲近",
        _ => "很有默契，会用专属动作回应日常"
    };

    private static CharacterBondSnapshot Load()
    {
        try
        {
            if (File.Exists(FilePath) &&
                JsonSerializer.Deserialize<CharacterBondSnapshot>(File.ReadAllText(FilePath)) is
                    { Version: 1, Bonds.Count: <= 128 } snapshot)
                return snapshot;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new CharacterBondSnapshot(1, new Dictionary<string, CharacterBond>(StringComparer.Ordinal));
    }
}
