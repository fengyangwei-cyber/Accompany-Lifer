using System.Text;
using Youling.Application.Abstractions;
using Youling.Application.Expressions;
using Youling.Application.Life;
using Youling.Domain.Memory;

namespace Youling.Application.Memory;

/// <summary>
/// 所有长期记忆和派生日记的唯一应用入口。模型只能提交 MemoryProposal，不能直接写入。
/// </summary>
public sealed class CompanionMemoryService
{
    private readonly ILocalMemoryStore _store;

    public CompanionMemoryService(ILocalMemoryStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public ValueTask InitializeAsync(CancellationToken cancellationToken = default) =>
        _store.InitializeAsync(cancellationToken);

    public async ValueTask<MemoryRecord> RememberExplicitlyAsync(
        Guid petId,
        MemoryKind kind,
        string title,
        string content,
        string? sourceReference,
        DateTimeOffset? expiresAt,
        MemorySensitivity sensitivity,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ValidateMemory(petId, title, content, expiresAt, now);
        var memory = new MemoryRecord(
            Guid.NewGuid(),
            petId,
            kind,
            title.Trim(),
            content.Trim(),
            MemorySourceKind.ExplicitUserText,
            NormalizeOptional(sourceReference),
            now,
            expiresAt,
            MentionDisabled: false,
            sensitivity);
        await _store.AddMemoryAsync(memory, cancellationToken).ConfigureAwait(false);
        return memory;
    }

    public async ValueTask<MemoryRecord> AcceptProposalAsync(
        MemoryProposal proposal,
        DateTimeOffset? expiresAt,
        DateTimeOffset acceptedAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ValidateMemory(proposal.PetId, proposal.Title, proposal.Content, expiresAt, acceptedAt);
        var memory = new MemoryRecord(
            Guid.NewGuid(),
            proposal.PetId,
            proposal.Kind,
            proposal.Title.Trim(),
            proposal.Content.Trim(),
            MemorySourceKind.UserApprovedProposal,
            NormalizeOptional(proposal.SourceReference),
            acceptedAt,
            expiresAt,
            MentionDisabled: false,
            proposal.Sensitivity);
        await _store.AddMemoryAsync(memory, cancellationToken).ConfigureAwait(false);
        return memory;
    }

    public async ValueTask<MemoryRecord?> RememberInteractionAsync(
        Guid petId,
        string userText,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (!ConversationMemoryExtractor.TryExtract(userText, out var note)) return null;
        var existing = await _store.ListMemoriesAsync(petId, includeMentionDisabled: true, cancellationToken)
            .ConfigureAwait(false);
        var compact = Compact(note);
        if (existing.FirstOrDefault(memory => memory.SourceKind == MemorySourceKind.ConversationInteraction &&
            Compact(memory.Content) == compact) is { } duplicate) return duplicate;
        var kind = note.Contains("喜欢", StringComparison.Ordinal) ||
                   note.Contains("讨厌", StringComparison.Ordinal) ||
                   note.Contains("习惯", StringComparison.Ordinal)
            ? MemoryKind.Preference
            : note.Contains("我叫", StringComparison.Ordinal) || note.Contains("我是", StringComparison.Ordinal) ||
              note.Contains("住在", StringComparison.Ordinal) || note.Contains("来自", StringComparison.Ordinal)
                ? MemoryKind.Identity
                : MemoryKind.SharedEvent;
        var memory = new MemoryRecord(Guid.NewGuid(), petId, kind, NaturalTitle(note), note,
            MemorySourceKind.ConversationInteraction, "conversation", now, null, false,
            MemorySensitivity.Ordinary);
        await _store.AddMemoryAsync(memory, cancellationToken).ConfigureAwait(false);
        return memory;
    }

    public async ValueTask<MemoryRecord?> RememberObservedActivityAsync(
        Guid petId,
        string sceneLabel,
        string summary,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (petId == Guid.Empty) throw new ArgumentException("Pet id is required.", nameof(petId));
        var clean = ConversationContextManager.CompactWhitespace(summary);
        if (clean.Length < 3 || clean.Length > CompanionActivityMemory.MaximumSummaryCharacters ||
            ConversationContextManager.IsSensitive(clean) ||
            clean.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            clean.Contains("token", StringComparison.OrdinalIgnoreCase) ||
            clean.Contains("secret", StringComparison.OrdinalIgnoreCase))
            return null;
        var existing = await _store.ListMemoriesAsync(petId, includeMentionDisabled: true, cancellationToken)
            .ConfigureAwait(false);
        var compact = Compact(clean);
        if (existing.FirstOrDefault(memory => memory.SourceKind == MemorySourceKind.CompanionObservation &&
            memory.CreatedAt > now.AddMinutes(-12) && Compact(memory.Content) == compact) is { } duplicate)
            return duplicate;
        if (existing.FirstOrDefault(memory => memory.SourceKind == MemorySourceKind.CompanionObservation &&
            memory.CreatedAt > now.AddMinutes(-15) &&
            memory.Title.StartsWith(sceneLabel.Trim(), StringComparison.Ordinal)) is { } recentScene)
            return recentScene;

        var label = string.IsNullOrWhiteSpace(sceneLabel) ? "陪你时看到" : sceneLabel.Trim();
        var title = label.Length + 1 + NaturalTitle(clean).Length <= 32
            ? label + " · " + NaturalTitle(clean)
            : label;
        var memory = new MemoryRecord(
            Guid.NewGuid(), petId, MemoryKind.SharedEvent, title, clean,
            MemorySourceKind.CompanionObservation, "autonomous-screen",
            now, now.AddHours(24), false, MemorySensitivity.Ordinary);
        await _store.AddMemoryAsync(memory, cancellationToken).ConfigureAwait(false);
        return memory;
    }

    /// <summary>
    /// Saves a concrete moment the user and companion spent together. This is
    /// deliberately separate from preference extraction: a game, a theatre
    /// performance or an ordinary chat is worth remembering even when it says
    /// nothing about the user's identity or preferences.
    /// </summary>
    public async ValueTask<MemoryRecord> RememberSharedExperienceAsync(
        Guid petId,
        string title,
        string content,
        string? sourceReference,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (petId == Guid.Empty) throw new ArgumentException("Pet id is required.", nameof(petId));
        var cleanTitle = ConversationContextManager.CompactWhitespace(title);
        var cleanContent = ConversationContextManager.CompactWhitespace(content);
        if (cleanTitle.Length == 0) cleanTitle = "和鲸鲸的互动";
        if (cleanTitle.Length > 40) cleanTitle = cleanTitle[..40];
        if (cleanContent.Length == 0) cleanContent = "我们一起待了一会儿。";
        if (ConversationContextManager.ContainsSensitiveContent(cleanContent) ||
            cleanContent.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            cleanContent.Contains("token", StringComparison.OrdinalIgnoreCase))
            cleanContent = "一次涉及隐私或凭据的交流，具体内容没有写入记忆。";
        if (cleanContent.Length > 360) cleanContent = cleanContent[..360] + "…";
        ValidateMemory(petId, cleanTitle, cleanContent, null, now);
        var memory = new MemoryRecord(Guid.NewGuid(), petId, MemoryKind.SharedEvent,
            cleanTitle, cleanContent, MemorySourceKind.SharedActivity,
            NormalizeOptional(sourceReference), now, null, false, MemorySensitivity.Ordinary);
        await _store.AddMemoryAsync(memory, cancellationToken).ConfigureAwait(false);
        return memory;
    }

    public static string NaturalTitle(string content)
    {
        var clean = ConversationContextManager.CompactWhitespace(content);
        return clean.Length <= 16 ? clean : clean[..16].TrimEnd('，', '。', '：', ' ') + "…";
    }

    public async ValueTask<MemoryRecord?> UpdateContentAsync(
        Guid memoryId,
        string title,
        string content,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var existing = await _store.GetMemoryAsync(memoryId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return null;
        }

        ValidateMemory(existing.PetId, title, content, existing.ExpiresAt, now);
        var updated = existing with { Title = title.Trim(), Content = content.Trim() };
        await _store.UpdateMemoryAsync(updated, cancellationToken).ConfigureAwait(false);
        return updated;
    }

    public async ValueTask<MemoryRecord?> SetMentionEnabledAsync(
        Guid memoryId,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        var existing = await _store.GetMemoryAsync(memoryId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return null;
        }

        var updated = existing with { MentionDisabled = !enabled };
        await _store.UpdateMemoryAsync(updated, cancellationToken).ConfigureAwait(false);
        return updated;
    }

    public async ValueTask<IReadOnlyList<MemoryRecord>> BuildPromptContextAsync(
        Guid petId,
        DateTimeOffset now,
        int maximumItems = 24,
        CancellationToken cancellationToken = default)
    {
        if (maximumItems <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumItems));
        }

        var memories = await _store.ListMemoriesAsync(
            petId,
            includeMentionDisabled: false,
            cancellationToken).ConfigureAwait(false);
        return memories
            .Where(memory => memory.ExpiresAt is null || memory.ExpiresAt > now)
            .OrderByDescending(memory => memory.CreatedAt)
            .Take(maximumItems)
            .ToArray();
    }

    public ValueTask<IReadOnlyList<MemoryRecord>> ListForUserAsync(
        Guid petId,
        CancellationToken cancellationToken = default) =>
        _store.ListMemoriesAsync(
            petId,
            includeMentionDisabled: true,
            cancellationToken);

    public async ValueTask<MementoRecord> CreateMementoAsync(
        MemoryRecord memory,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(memory);
        if (memory.ExpiresAt is { } expiresAt && expiresAt <= now)
        {
            throw new InvalidOperationException("Expired memory cannot become a memento.");
        }

        var memento = MementoFactory.Create(memory, now);
        await _store.AddMementoAsync(memento, cancellationToken).ConfigureAwait(false);
        return memento;
    }

    public ValueTask<IReadOnlyList<MementoRecord>> ListMementosAsync(
        Guid petId,
        CancellationToken cancellationToken = default) =>
        _store.ListMementosAsync(petId, cancellationToken);

    public async ValueTask<DiaryPreview> PreviewDiaryAsync(
        Guid petId,
        DateTimeOffset periodStart,
        DateTimeOffset periodEnd,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (periodEnd <= periodStart)
        {
            throw new ArgumentOutOfRangeException(nameof(periodEnd), "Diary period end must be after start.");
        }

        var all = await _store.ListMemoriesAsync(
            petId,
            includeMentionDisabled: false,
            cancellationToken).ConfigureAwait(false);
        var sources = all
            .Where(memory => memory.CreatedAt >= periodStart && memory.CreatedAt < periodEnd)
            .Where(memory => memory.ExpiresAt is null || memory.ExpiresAt > now)
            .OrderBy(memory => memory.CreatedAt)
            .ToArray();

        var title = sources.Length == 0
            ? "今天很安静"
            : $"和你的 {sources.Length} 件小事";
        var body = ComposeDiaryBody(sources);
        return new DiaryPreview(petId, title, body, periodStart, periodEnd, sources, IsUserEdited: false);
    }

    public async ValueTask<DiaryEntry> SaveDiaryAsync(
        DiaryPreview preview,
        string? userEditedBody,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var body = string.IsNullOrWhiteSpace(userEditedBody) ? preview.Body : userEditedBody.Trim();
        if (string.IsNullOrWhiteSpace(body))
        {
            throw new ArgumentException("Diary body cannot be empty.", nameof(userEditedBody));
        }

        var entry = new DiaryEntry(
            Guid.NewGuid(),
            preview.PetId,
            preview.Title,
            body,
            preview.PeriodStart,
            preview.PeriodEnd,
            preview.Sources.Select(memory => memory.Id).ToArray(),
            now,
            IsUserEdited: userEditedBody is not null);
        await _store.AddDiaryEntryAsync(entry, cancellationToken).ConfigureAwait(false);
        return entry;
    }

    public ValueTask<IReadOnlyList<DiaryEntry>> ListDiariesAsync(
        Guid petId,
        CancellationToken cancellationToken = default) =>
        _store.ListDiaryEntriesAsync(petId, cancellationToken);

    public ValueTask<bool> DeleteDiaryAsync(
        Guid diaryId,
        CancellationToken cancellationToken = default) =>
        _store.DeleteDiaryEntryAsync(diaryId, cancellationToken);

    public ValueTask<bool> ForgetAsync(
        Guid memoryId,
        CancellationToken cancellationToken = default) =>
        _store.DeleteMemoryAsync(memoryId, cancellationToken);

    private static string ComposeDiaryBody(IReadOnlyList<MemoryRecord> sources)
    {
        if (sources.Count == 0)
        {
            return "我没有要求今天一定要发生什么。你只是来过，或者安静地忙了一会儿，我也在这里。";
        }

        var builder = new StringBuilder();
        foreach (var memory in sources)
        {
            if (builder.Length > 0)
            {
                builder.AppendLine().AppendLine();
            }

            builder.Append("- ").Append(memory.SourceKind switch
            {
                MemorySourceKind.ConversationInteraction => "听你说过：",
                MemorySourceKind.CompanionObservation => "陪你时看到：",
                MemorySourceKind.SharedActivity => "我们一起经历过：",
                _ => "你曾想让我记得："
            }).Append(memory.Content);
        }

        return builder.ToString();
    }

    private static void ValidateMemory(
        Guid petId,
        string title,
        string content,
        DateTimeOffset? expiresAt,
        DateTimeOffset now)
    {
        if (petId == Guid.Empty)
        {
            throw new ArgumentException("Pet id is required.", nameof(petId));
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("Memory title is required.", nameof(title));
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            throw new ArgumentException("Memory content is required.", nameof(content));
        }

        if (expiresAt is { } expires && expires <= now)
        {
            throw new ArgumentOutOfRangeException(nameof(expiresAt), "Memory expiry must be in the future.");
        }
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Compact(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
            if (char.IsLetterOrDigit(character)) builder.Append(char.ToLowerInvariant(character));
        return builder.ToString();
    }
}

public static class MementoFactory
{
    public static MementoRecord Create(MemoryRecord memory, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(memory);
        var (kind, behavior) = memory.Kind switch
        {
            MemoryKind.AlgorithmGrowth => (
                MementoKind.Star,
                new MementoBehavior(MementoBehaviorType.PlayWith, "desk-edge", "roll-star")),
            MemoryKind.ComfortWords => (
                MementoKind.ClothKnot,
                new MementoBehavior(MementoBehaviorType.Collect, "pocket", "hold-cloth-when-calm")),
            MemoryKind.UnspokenSentence => (
                MementoKind.FoldedNote,
                new MementoBehavior(MementoBehaviorType.WaitForUserRetrieval, "pocket", "do-not-reopen-automatically")),
            MemoryKind.SharedMedia => (
                MementoKind.TicketStub,
                new MementoBehavior(MementoBehaviorType.MentionWhenPaused, "video-pause", "remember-shared-scene")),
            MemoryKind.Preference => (
                MementoKind.BlueCloth,
                new MementoBehavior(MementoBehaviorType.PreferRestOn, "desk-edge", memory.Content)),
            _ => (
                MementoKind.Gear,
                new MementoBehavior(MementoBehaviorType.Collect, "pocket", "keep-near-favorite-place"))
        };

        return new MementoRecord(Guid.NewGuid(), memory.Id, kind, behavior, now);
    }
}
