namespace Youling.Domain.Memory;

public enum MemoryKind
{
    Identity,
    Preference,
    Relationship,
    SharedEvent,
    EmotionalBoundary,
    AlgorithmGrowth,
    ComfortWords,
    UnspokenSentence,
    SharedMedia
}

public enum MemorySourceKind
{
    ExplicitUserText,
    UserApprovedProposal,
    ExplicitCareAction,
    UserApprovedEvent,
    ConversationInteraction,
    CompanionObservation,
    SharedActivity
}

public enum MemorySensitivity
{
    Ordinary,
    Sensitive
}

public sealed record MemoryRecord(
    Guid Id,
    Guid PetId,
    MemoryKind Kind,
    string Title,
    string Content,
    MemorySourceKind SourceKind,
    string? SourceReference,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    bool MentionDisabled,
    MemorySensitivity Sensitivity);

public enum MementoKind
{
    ClothKnot,
    Gear,
    FoldedNote,
    TicketStub,
    BlueCloth,
    Star
}

public enum MementoBehaviorType
{
    PreferRestOn,
    PlayWith,
    Collect,
    WaitForUserRetrieval,
    MentionWhenPaused
}

public sealed record MementoBehavior(
    MementoBehaviorType Type,
    string Target,
    string Value);

public sealed record MementoRecord(
    Guid Id,
    Guid MemoryId,
    MementoKind Kind,
    MementoBehavior Behavior,
    DateTimeOffset CreatedAt);

public sealed record DiaryEntry(
    Guid Id,
    Guid PetId,
    string Title,
    string Body,
    DateTimeOffset PeriodStart,
    DateTimeOffset PeriodEnd,
    IReadOnlyList<Guid> SourceMemoryIds,
    DateTimeOffset CreatedAt,
    bool IsUserEdited);

public sealed record DiaryPreview(
    Guid PetId,
    string Title,
    string Body,
    DateTimeOffset PeriodStart,
    DateTimeOffset PeriodEnd,
    IReadOnlyList<MemoryRecord> Sources,
    bool IsUserEdited);

public sealed record MemoryProposal(
    Guid PetId,
    MemoryKind Kind,
    string Title,
    string Content,
    string SourceReference,
    DateTimeOffset ProposedAt,
    MemorySensitivity Sensitivity = MemorySensitivity.Ordinary);

public enum MemoryPocketKind
{
    Text,
    Link,
    ScreenshotReference,
    FileReference
}

public sealed record MemoryPocketItem(
    Guid Id,
    Guid PetId,
    MemoryPocketKind Kind,
    string DisplayName,
    string ContentOrReference,
    DateTimeOffset AddedAt);

