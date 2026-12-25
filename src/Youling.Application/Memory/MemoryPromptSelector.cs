using Youling.Application.Expressions;
using Youling.Domain.Memory;

namespace Youling.Application.Memory;

/// <summary>
/// 按当前问题选择最相关的少量普通记忆。只返回固定条数和字数，不把整库记忆放进提示。
/// </summary>
public static class MemoryPromptSelector
{
    public static IReadOnlyList<string> Select(IEnumerable<MemoryRecord> records, string query,
        int maximumItems = 2, int maximumCharactersPerItem = 180, DateTimeOffset? now = null)
    {
        if (maximumItems <= 0 || maximumCharactersPerItem < 32) return [];
        var queryTokens = TextFeatures.Tokens(query);
        if (queryTokens.Count == 0) return [];
        return records
            .Where(record => record.Sensitivity == MemorySensitivity.Ordinary && !record.MentionDisabled &&
                record.Title.Trim().Length >= 2 && (now is null || record.ExpiresAt is null || record.ExpiresAt > now))
            .Select(record =>
            {
                var haystack = record.Title + " " + record.Content;
                var overlap = TextFeatures.Overlap(queryTokens, TextFeatures.Tokens(haystack));
                var titleBonus = query.Contains(record.Title, StringComparison.OrdinalIgnoreCase) ? 4 : 0;
                return (Record: record, Score: overlap + titleBonus);
            })
            .Where(item => item.Score > 0)
            .OrderByDescending(item => item.Score)
            .ThenByDescending(item => item.Record.CreatedAt)
            .Take(maximumItems)
            .Select(item =>
            {
                var content = item.Record.Content.Trim();
                if (content.Length > maximumCharactersPerItem - item.Record.Title.Length - 3)
                    content = content[..Math.Max(1, maximumCharactersPerItem - item.Record.Title.Length - 4)] + "…";
                return item.Record.Title.Trim() + " · " + content;
            })
            .ToArray();
    }
}
