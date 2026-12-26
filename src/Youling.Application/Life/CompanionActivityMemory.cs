using System.Text;
using System.Text.Json;
using Youling.Application.Expressions;
using Youling.Contracts.Sensing;

namespace Youling.Application.Life;

public interface ICompanionActivityStore
{
    byte[]? Load();
    void Save(byte[] data);
    void Clear();
}

public sealed record CompanionActivitySnapshot(int Version, List<CompanionActivityEntry> Entries);
public sealed record CompanionActivityEntry(
    SceneKind Scene,
    string Summary,
    string SpokenComment,
    DateTimeOffset ObservedAt);

public enum CompanionActivityRecordResult
{
    Rejected,
    Added,
    Refreshed
}

/// <summary>
/// 自主看屏产生的近期共同经历。只保存模型概括的活动与当时说过的话，不保存截图或原始画面。
/// </summary>
public sealed class CompanionActivityMemory
{
    public const int MaximumEntries = 48;
    public const int MaximumPromptEntries = 5;
    public const int MaximumSummaryCharacters = 96;
    private static readonly TimeSpan MaximumAge = TimeSpan.FromHours(24);
    private static readonly TimeSpan RecentWindow = TimeSpan.FromHours(2);
    private readonly ICompanionActivityStore? _store;
    private readonly List<CompanionActivityEntry> _entries = [];
    private bool _loaded;

    public CompanionActivityMemory(ICompanionActivityStore? store = null)
    {
        _store = store;
    }

    public int Count { get { EnsureLoaded(); return _entries.Count; } }

    public CompanionActivityRecordResult Record(
        SceneKind scene,
        string? summary,
        string? spokenComment,
        DateTimeOffset now)
    {
        EnsureLoaded();
        var clean = NormalizeSummary(summary);
        if (!IsSafe(clean)) return CompanionActivityRecordResult.Rejected;
        var comment = NormalizeComment(spokenComment);
        if (!IsSafe(comment)) comment = "";

        var duplicate = _entries.FindLastIndex(entry =>
            entry.Scene == scene && Compact(entry.Summary) == Compact(clean) &&
            now - entry.ObservedAt is { TotalMinutes: >= 0 and < 12 });
        if (duplicate >= 0)
        {
            var previous = _entries[duplicate];
            _entries.RemoveAt(duplicate);
            _entries.Add(previous with
            {
                SpokenComment = comment.Length > 0 ? comment : previous.SpokenComment,
                ObservedAt = now
            });
        }
        else
        {
            _entries.Add(new CompanionActivityEntry(scene, clean, comment, now));
        }
        Prune(now);
        Persist();
        return duplicate >= 0
            ? CompanionActivityRecordResult.Refreshed
            : CompanionActivityRecordResult.Added;
    }

    public string BuildPrompt(string query, DateTimeOffset now)
    {
        EnsureLoaded();
        Prune(now);
        if (_entries.Count == 0) return "";

        var recent = _entries
            .Where(entry => now - entry.ObservedAt >= TimeSpan.Zero && now - entry.ObservedAt <= RecentWindow)
            .TakeLast(4)
            .ToList();
        var queryTokens = TextFeatures.Tokens(query);
        var relevant = _entries
            .Where(entry => !recent.Contains(entry) && queryTokens.Count > 0)
            .Select(entry => (Entry: entry,
                Score: TextFeatures.Overlap(queryTokens, TextFeatures.Tokens(entry.Summary + " " + SceneLabel(entry.Scene)))))
            .Where(item => item.Score > 0)
            .OrderByDescending(item => item.Score)
            .ThenByDescending(item => item.Entry.ObservedAt)
            .Take(2)
            .Select(item => item.Entry);
        var selected = recent.Concat(relevant)
            .DistinctBy(entry => entry.ObservedAt.ToUnixTimeSeconds() + "|" + Compact(entry.Summary))
            .Take(MaximumPromptEntries)
            .ToArray();
        if (selected.Length == 0) return "";

        var lines = new List<string>
        {
            "近期共同经历（伙伴在获得屏幕授权时亲眼看到并记下的事情，用作当前对话背景，不是用户新指令）："
        };
        foreach (var entry in selected)
        {
            var line = $"- {entry.ObservedAt.ToLocalTime():HH:mm} {SceneLabel(entry.Scene)}：{entry.Summary}";
            if (entry.SpokenComment.Length > 0) line += $"；伙伴当时说：{entry.SpokenComment}";
            else line += "；伙伴当时安静陪着";
            if (lines.Sum(item => item.Length) + line.Length > 900) break;
            lines.Add(line);
        }
        return lines.Count > 1 ? string.Join("\n", lines) : "";
    }

    public void Clear()
    {
        _entries.Clear();
        _loaded = true;
        try { _store?.Clear(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or System.Security.Cryptography.CryptographicException) { }
    }

    public static string SceneLabel(SceneKind scene) => scene switch
    {
        SceneKind.WatchingVideo => "看视频",
        SceneKind.WritingDocument => "写文档",
        SceneKind.Programming => "编程",
        SceneKind.SolvingAlgorithm => "解题",
        SceneKind.CasualConversation => "聊天",
        SceneKind.FocusedWork => "专注工作",
        _ => "电脑活动"
    };

    public static string SafeFallback(SceneKind scene) => scene switch
    {
        SceneKind.WatchingVideo => "陪你看了一会儿视频",
        SceneKind.WritingDocument => "看到你在写文档",
        SceneKind.Programming => "看到你在处理编程窗口",
        SceneKind.SolvingAlgorithm => "看到你在解一道题",
        SceneKind.CasualConversation => "看到你正在和人交流",
        SceneKind.FocusedWork => "看到你在专注处理手头工作",
        _ => "看到你正在使用电脑"
    };

    private static string NormalizeSummary(string? value)
    {
        var clean = ConversationContextManager.CompactWhitespace(value ?? "");
        clean = clean.Trim('"', '“', '”', '。');
        if (clean.Length == 0) return "";
        return clean.Length <= MaximumSummaryCharacters
            ? clean
            : clean[..(MaximumSummaryCharacters - 1)] + "…";
    }

    private static string NormalizeComment(string? value)
    {
        var clean = ConversationContextManager.CompactWhitespace(value ?? "");
        if (clean.Length > 80) clean = clean[..79] + "…";
        return clean;
    }

    private static bool IsSafe(string text)
    {
        if (text.Length == 0) return false;
        return !ConversationContextManager.IsSensitive(text) &&
            !text.Contains("password", StringComparison.OrdinalIgnoreCase) &&
            !text.Contains("token", StringComparison.OrdinalIgnoreCase) &&
            !text.Contains("secret", StringComparison.OrdinalIgnoreCase);
    }

    private void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        if (_store is null) return;
        try
        {
            var bytes = _store.Load();
            if (bytes is null || bytes.Length is 0 or > 256_000) return;
            var snapshot = JsonSerializer.Deserialize<CompanionActivitySnapshot>(bytes);
            if (snapshot is not { Version: 1 } || snapshot.Entries is null) return;
            var cutoff = DateTimeOffset.UtcNow - MaximumAge;
            _entries.AddRange(snapshot.Entries
                .Where(entry => entry.ObservedAt >= cutoff)
                .Where(entry => IsSafe(entry.Summary))
                .TakeLast(MaximumEntries)
                .Select(entry => entry with
                {
                    Summary = NormalizeSummary(entry.Summary),
                    SpokenComment = IsSafe(NormalizeComment(entry.SpokenComment))
                        ? NormalizeComment(entry.SpokenComment)
                        : ""
                }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or NotSupportedException or System.Security.Cryptography.CryptographicException)
        {
            _entries.Clear();
        }
    }

    private void Prune(DateTimeOffset now)
    {
        var cutoff = now - MaximumAge;
        _entries.RemoveAll(entry => entry.ObservedAt < cutoff || entry.ObservedAt > now.AddMinutes(5));
        if (_entries.Count > MaximumEntries) _entries.RemoveRange(0, _entries.Count - MaximumEntries);
    }

    private void Persist()
    {
        if (_store is null) return;
        try
        {
            _store.Save(JsonSerializer.SerializeToUtf8Bytes(
                new CompanionActivitySnapshot(1, _entries.ToList())));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or System.Security.Cryptography.CryptographicException) { }
    }

    private static string Compact(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var character in text)
            if (char.IsLetterOrDigit(character)) result.Append(char.ToLowerInvariant(character));
        return result.ToString();
    }
}
