using Youling.Domain.Memory;

namespace Youling.Application.Abstractions;

public interface ILocalMemoryStore
{
    ValueTask InitializeAsync(CancellationToken cancellationToken);

    ValueTask AddMemoryAsync(MemoryRecord memory, CancellationToken cancellationToken);

    ValueTask UpdateMemoryAsync(MemoryRecord memory, CancellationToken cancellationToken);

    ValueTask<MemoryRecord?> GetMemoryAsync(Guid memoryId, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<MemoryRecord>> ListMemoriesAsync(
        Guid petId,
        bool includeMentionDisabled,
        CancellationToken cancellationToken);

    ValueTask<bool> DeleteMemoryAsync(Guid memoryId, CancellationToken cancellationToken);

    ValueTask AddMementoAsync(MementoRecord memento, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<MementoRecord>> ListMementosAsync(
        Guid petId,
        CancellationToken cancellationToken);

    ValueTask AddDiaryEntryAsync(DiaryEntry entry, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<DiaryEntry>> ListDiaryEntriesAsync(
        Guid petId,
        CancellationToken cancellationToken);

    ValueTask<bool> DeleteDiaryEntryAsync(Guid diaryId, CancellationToken cancellationToken);

    ValueTask AddPocketItemAsync(MemoryPocketItem item, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<MemoryPocketItem>> ListPocketItemsAsync(
        Guid petId,
        CancellationToken cancellationToken);

    ValueTask<bool> DeletePocketItemAsync(Guid itemId, CancellationToken cancellationToken);
}

