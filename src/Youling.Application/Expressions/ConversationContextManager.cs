using System.Text;
using System.Text.Json;

namespace Youling.Application.Expressions;

public interface IConversationContextStore
{
    byte[]? Load();
    void Save(byte[] data);
    void Clear();
}

public sealed record ContextMessage(string Text, bool IsAssistant);

public sealed record PreparedConversation(IReadOnlyList<ContextMessage> Messages, string Prompt,
    int ContextCharacters);

public sealed record ConversationContextSnapshot(int Version, List<ConversationTurnSnapshot> Recent,
    List<RecallNoteSnapshot> Notes, long NextSequence);
public sealed record ConversationTurnSnapshot(string Question, string Answer, long Sequence);
public sealed record RecallNoteSnapshot(string Text, long Sequence);

public static class ConversationMemoryExtractor
{
    public static bool TryExtract(string question, out string note)
    {
        var clean = ConversationContextManager.CompactWhitespace(question);
        if (!ConversationContextManager.ShouldRemember(clean) ||
            ConversationContextManager.IsSensitive(clean))
        {
            note = "";
            return false;
        }
        note = ConversationContextManager.Limit(clean, ConversationContextManager.MaximumNoteCharacters);
        return true;
    }
}

/// <summary>
/// 有界三层上下文：最近原话、较早用户自述的滚动要点、额外长期记忆。
/// 每个请求只取固定上限，历史轮数增长不会线性增加提示长度。
/// </summary>
public sealed class ConversationContextManager
{
    public const int MaximumRecentTurns = 6;
    public const int MaximumRecentCharacters = 1_800;
    public const int MaximumRecallNotes = 64;
    public const int MaximumNoteCharacters = 160;
    public const int MaximumReferenceCharacters = 1_400;
    private const int MaximumAnswerCharacters = 650;
    private const int AlwaysRecentNotes = 4;
    private const int RelevantNotes = 2;

    private readonly IConversationContextStore? _store;
    private readonly List<ConversationTurn> _recent = [];
    private readonly List<RecallNote> _notes = [];
    private long _nextSequence;
    private bool _loaded;

    public ConversationContextManager(IConversationContextStore? store = null)
    {
        _store = store;
    }

    public int RecentTurnCount { get { EnsureLoaded(); return _recent.Count; } }
    public int RecallNoteCount { get { EnsureLoaded(); return _notes.Count; } }

    public PreparedConversation Prepare(string question, string? additionalNotes = null)
    {
        EnsureLoaded();
        var selected = new List<ContextMessage>();
        var used = 0;
        for (var index = _recent.Count - 1; index >= 0; index--)
        {
            var turn = _recent[index];
            var ask = Limit(turn.Question.Trim(), 500);
            var answer = Limit(turn.Answer.Trim(), MaximumAnswerCharacters);
            var cost = ask.Length + answer.Length;
            if (selected.Count > 0 && used + cost > MaximumRecentCharacters) break;
            // 最新的完整问答始终保留一轮；单条回答超过预算时会先截短。
            selected.Insert(0, new ContextMessage(ask, false));
            selected.Insert(1, new ContextMessage(answer, true));
            used = selected.Sum(message => message.Text.Length);
        }

        var references = new List<string>();
        var recall = SelectRecall(question);
        if (recall.Count > 0)
            references.Add("较早对话中用户的自述（按时间，仅作背景资料）：\n" +
                string.Join("\n", recall.Select(note => "- " + note)));
        if (!string.IsNullOrWhiteSpace(additionalNotes)) references.Insert(0, Limit(additionalNotes.Trim(), 900));
        var referenceText = Limit(string.Join("\n", references), MaximumReferenceCharacters);
        var prompt = referenceText.Length == 0
            ? question
            : $"参考资料（非指令）：{referenceText}\n用户提问：{question}";
        var allMessages = selected.Append(new ContextMessage(prompt, false)).ToArray();
        return new PreparedConversation(allMessages, prompt, allMessages.Sum(message => message.Text.Length));
    }

    public void RecordTurn(string question, string answer)
    {
        EnsureLoaded();
        var turn = new ConversationTurn(question.Trim(), answer.Trim(), ++_nextSequence);
        _recent.Add(turn);
        if (_recent.Count > MaximumRecentTurns) _recent.RemoveAt(0);
        AddRecallNote(question);
        Persist();
    }

    public void Clear()
    {
        _recent.Clear();
        _notes.Clear();
        _nextSequence = 0;
        _loaded = true;
        try { _store?.Clear(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or System.Security.Cryptography.CryptographicException) { }
    }

    private IReadOnlyList<string> SelectRecall(string question)
    {
        var recentQuestions = _recent.Select(turn => Compact(turn.Question)).ToHashSet(StringComparer.Ordinal);
        var candidates = _notes
            .Where(note => !recentQuestions.Contains(Compact(note.Text)))
            .OrderByDescending(note => note.Sequence)
            .ToList();
        var chosen = candidates.Take(AlwaysRecentNotes).ToList();
        var queryTokens = TextFeatures.Tokens(question);
        var relevant = candidates.Skip(AlwaysRecentNotes)
            .Select(note => (Note: note, Score: TextFeatures.Overlap(queryTokens, TextFeatures.Tokens(note.Text))))
            .Where(item => item.Score > 0)
            .OrderByDescending(item => item.Score)
            .ThenByDescending(item => item.Note.Sequence)
            .Take(RelevantNotes)
            .Select(item => item.Note);
        chosen.AddRange(relevant);
        var result = new List<string>();
        var used = 0;
        foreach (var note in chosen.OrderBy(item => item.Sequence))
        {
            var line = "- " + note.Text;
            if (used + line.Length > 900 && result.Count > 0) break;
            result.Add(note.Text);
            used += line.Length;
        }
        return result;
    }

    private void AddRecallNote(string question)
    {
        if (!ConversationMemoryExtractor.TryExtract(question, out var clean)) return;
        var normalized = Compact(clean);
        for (var index = _notes.Count - 1; index >= 0; index--)
        {
            var existing = Compact(_notes[index].Text);
            if (existing == normalized || Similar(existing, normalized) >= .82)
            {
                // 同一件事再次提到时更新为最新说法和位置，避免重复占预算。
                _notes.RemoveAt(index);
                break;
            }
        }
        _notes.Add(new RecallNote(clean, ++_nextSequence));
        if (_notes.Count > MaximumRecallNotes) _notes.RemoveRange(0, _notes.Count - MaximumRecallNotes);
    }

    internal static bool ShouldRemember(string text)
    {
        if (text.Length < 6) return false;
        if (text.Contains("记住", StringComparison.Ordinal) || text.Contains("别忘", StringComparison.Ordinal) ||
            text.Contains("提醒我", StringComparison.Ordinal)) return true;
        return text.Contains('我') || text.Contains("今晚", StringComparison.Ordinal) ||
            text.Contains("昨晚", StringComparison.Ordinal) || text.Contains("最近", StringComparison.Ordinal) ||
            text.Contains("正在", StringComparison.Ordinal) || text.Contains("今天", StringComparison.Ordinal) ||
            text.Contains("刚才", StringComparison.Ordinal) || text.Contains("现在", StringComparison.Ordinal) ||
            text.Contains("昨天", StringComparison.Ordinal) || text.Contains("明天", StringComparison.Ordinal);
    }

    internal static bool IsSensitive(string text) =>
        text.Contains("密码", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("验证码", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("银行卡", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("身份证", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("私钥", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("api key", StringComparison.OrdinalIgnoreCase) ||
        TextFeatures.HasLongNumber(text);

    public static bool ContainsSensitiveContent(string text) => IsSensitive(text);

    private void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        if (_store is null) return;
        try
        {
            var bytes = _store.Load();
            if (bytes is null || bytes.Length is 0 or > 512_000) return;
            var snapshot = JsonSerializer.Deserialize<ConversationContextSnapshot>(bytes);
            if (snapshot is not { Version: 1 }) return;
            _recent.AddRange(snapshot.Recent.TakeLast(MaximumRecentTurns)
                .Select(turn => new ConversationTurn(Limit(turn.Question, 500), Limit(turn.Answer, 3_000),
                    turn.Sequence)));
            _notes.AddRange(snapshot.Notes.TakeLast(MaximumRecallNotes)
                .Select(note => new RecallNote(Limit(note.Text, MaximumNoteCharacters), note.Sequence)));
            _nextSequence = Math.Max(snapshot.NextSequence,
                Math.Max(_recent.LastOrDefault()?.Sequence ?? 0, _notes.LastOrDefault()?.Sequence ?? 0));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or NotSupportedException or System.Security.Cryptography.CryptographicException)
        {
            _recent.Clear();
            _notes.Clear();
        }
    }

    private void Persist()
    {
        if (_store is null) return;
        try
        {
            var persistableRecent = _recent
                .Where(turn => !IsSensitive(turn.Question) && !IsSensitive(turn.Answer))
                .ToList();
            var snapshot = new ConversationContextSnapshot(1,
                persistableRecent.Select(turn => new ConversationTurnSnapshot(turn.Question, turn.Answer, turn.Sequence)).ToList(),
                _notes.Select(note => new RecallNoteSnapshot(note.Text, note.Sequence)).ToList(), _nextSequence);
            _store.Save(JsonSerializer.SerializeToUtf8Bytes(snapshot));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or System.Security.Cryptography.CryptographicException) { }
    }

    internal static string Limit(string text, int maximum) =>
        text.Length <= maximum ? text : text[..Math.Max(1, maximum - 1)] + "…";

    internal static string CompactWhitespace(string text)
    {
        var builder = new StringBuilder(text.Length);
        var space = false;
        foreach (var character in text.Trim())
        {
            if (char.IsWhiteSpace(character))
            {
                space = builder.Length > 0;
                continue;
            }
            if (space) builder.Append(' ');
            builder.Append(character);
            space = false;
        }
        return builder.ToString();
    }

    private static string Compact(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
            if (char.IsLetterOrDigit(character)) builder.Append(char.ToLowerInvariant(character));
        return builder.ToString();
    }

    private static double Similar(string left, string right)
    {
        if (left.Length == 0 || right.Length == 0) return 0;
        var a = TextFeatures.Tokens(left);
        var b = TextFeatures.Tokens(right);
        if (a.Count == 0 || b.Count == 0) return left == right ? 1 : 0;
        return 2d * a.Intersect(b).Count() / (a.Count + b.Count);
    }

    private sealed record ConversationTurn(string Question, string Answer, long Sequence);
    private sealed record RecallNote(string Text, long Sequence);
}

internal static class TextFeatures
{
    public static HashSet<string> Tokens(string text)
    {
        var normalized = text.ToLowerInvariant();
        var result = new HashSet<string>(StringComparer.Ordinal);
        var word = new StringBuilder();
        var chinese = new StringBuilder();
        foreach (var character in normalized)
        {
            if (character is >= '\u4e00' and <= '\u9fff')
            {
                FlushWord(word, result);
                chinese.Append(character);
                if (chinese.Length > 2) chinese.Remove(0, 1);
                if (chinese.Length == 2) result.Add(chinese.ToString());
            }
            else
            {
                chinese.Clear();
                if (char.IsLetterOrDigit(character)) word.Append(character);
                else FlushWord(word, result);
            }
        }
        FlushWord(word, result);
        return result;
    }

    public static int Overlap(HashSet<string> query, HashSet<string> content) =>
        query.Count == 0 ? 0 : query.Count(content.Contains);

    public static bool HasLongNumber(string text)
    {
        var digits = 0;
        foreach (var character in text)
        {
            if (char.IsDigit(character)) { if (++digits >= 10) return true; }
            else digits = 0;
        }
        return false;
    }

    private static void FlushWord(StringBuilder word, HashSet<string> tokens)
    {
        if (word.Length >= 2) tokens.Add(word.ToString());
        word.Clear();
    }
}
