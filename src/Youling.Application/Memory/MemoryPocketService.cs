using Youling.Application.Abstractions;
using Youling.Domain.Memory;

namespace Youling.Application.Memory;

/// <summary>
/// 宠物化记忆口袋。文件/截图只记录用户明确拖入的引用路径，不读取或上传文件正文。
/// </summary>
public sealed class MemoryPocketService
{
    private readonly ILocalMemoryStore _store;

    public MemoryPocketService(ILocalMemoryStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public async ValueTask<MemoryPocketItem> PutAsync(
        Guid petId,
        MemoryPocketKind kind,
        string displayName,
        string contentOrReference,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (petId == Guid.Empty)
        {
            throw new ArgumentException("Pet id is required.", nameof(petId));
        }

        if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(contentOrReference))
        {
            throw new ArgumentException("Pocket item requires a name and content/reference.");
        }

        var item = new MemoryPocketItem(
            Guid.NewGuid(),
            petId,
            kind,
            displayName.Trim(),
            contentOrReference.Trim(),
            now);
        await _store.AddPocketItemAsync(item, cancellationToken).ConfigureAwait(false);
        return item;
    }

    public async ValueTask<IReadOnlyList<MemoryPocketItem>> FindAsync(
        Guid petId,
        string query,
        CancellationToken cancellationToken = default)
    {
        var all = await _store.ListPocketItemsAsync(petId, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(query))
        {
            return all;
        }

        var term = query.Trim();
        return all
            .Where(item =>
                item.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.ContentOrReference.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    public ValueTask<IReadOnlyList<MemoryPocketItem>> ListAsync(
        Guid petId,
        CancellationToken cancellationToken = default) =>
        _store.ListPocketItemsAsync(petId, cancellationToken);

    public ValueTask<bool> RemoveAsync(
        Guid itemId,
        CancellationToken cancellationToken = default) =>
        _store.DeletePocketItemAsync(itemId, cancellationToken);
}
