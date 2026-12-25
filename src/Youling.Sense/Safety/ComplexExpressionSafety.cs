namespace Youling.Sense.Safety;

public sealed record DraftSafetyReview(
    string OriginalText,
    string? SuggestedAlternative,
    bool UserMaySendOriginal,
    string? ReasonCode);

/// <summary>
/// 高冲突草稿只给可选替代表达，不强制改写、不拦截用户发送原话。
/// 调用方必须保留 OriginalText，模型不能替用户决定是否发送。
/// </summary>
public sealed class DraftSafetyReviewService
{
    public DraftSafetyReview Review(string originalText)
    {
        if (string.IsNullOrWhiteSpace(originalText))
        {
            throw new ArgumentException("Draft text is required.", nameof(originalText));
        }

        var normalized = originalText.ToLowerInvariant();
        var highConflict = normalized.Contains("闭嘴", StringComparison.Ordinal)
            || normalized.Contains("滚", StringComparison.Ordinal)
            || normalized.Contains("shut up", StringComparison.Ordinal)
            || normalized.Contains("you always", StringComparison.Ordinal);
        return highConflict
            ? new(
                originalText,
                "我现在很生气，也需要被认真听见。我们先停一下，等能安全沟通时再继续。",
                UserMaySendOriginal: true,
                "high-conflict-optional-alternative")
            : new(
                originalText,
                SuggestedAlternative: null,
                UserMaySendOriginal: true,
                ReasonCode: null);
    }
}

public sealed record HalfSentenceEntry(
    string OwnerKey,
    string OriginalText,
    DateTimeOffset ExpiresAt);

/// <summary>
/// 仅用户明确保存时驻留内存；不写日志，不调用模型，默认 15 分钟过期。
/// 返回原话时绝不改写。
/// </summary>
public sealed class EphemeralHalfSentenceVault
{
    private readonly object _sync = new();
    private readonly Dictionary<string, HalfSentenceEntry> _entries =
        new(StringComparer.Ordinal);

    public void Save(
        string ownerKey,
        string originalText,
        DateTimeOffset now,
        TimeSpan? ttl = null)
    {
        if (string.IsNullOrWhiteSpace(ownerKey)
            || ownerKey.Length > 64
            || string.IsNullOrWhiteSpace(originalText)
            || originalText.Length > 1024)
        {
            throw new ArgumentException("Half-sentence vault input is invalid.");
        }

        var lifetime = ttl ?? TimeSpan.FromMinutes(15);
        if (lifetime <= TimeSpan.Zero || lifetime > TimeSpan.FromHours(1))
        {
            throw new ArgumentOutOfRangeException(nameof(ttl));
        }

        lock (_sync)
        {
            RemoveExpired(now);
            if (_entries.Count >= 32 && !_entries.ContainsKey(ownerKey))
            {
                throw new InvalidOperationException("Half-sentence vault capacity is full.");
            }

            _entries[ownerKey] = new(ownerKey, originalText, now.Add(lifetime));
        }
    }

    public bool TryTakeOriginal(
        string ownerKey,
        DateTimeOffset now,
        out string? originalText)
    {
        lock (_sync)
        {
            RemoveExpired(now);
            if (_entries.Remove(ownerKey, out var entry))
            {
                originalText = entry.OriginalText;
                return true;
            }

            originalText = null;
            return false;
        }
    }

    public bool Discard(string ownerKey, DateTimeOffset now)
    {
        lock (_sync)
        {
            RemoveExpired(now);
            return _entries.Remove(ownerKey);
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
        }
    }

    private void RemoveExpired(DateTimeOffset now)
    {
        foreach (var pair in _entries.ToArray())
        {
            if (pair.Value.ExpiresAt <= now)
            {
                _entries.Remove(pair.Key);
            }
        }
    }
}
