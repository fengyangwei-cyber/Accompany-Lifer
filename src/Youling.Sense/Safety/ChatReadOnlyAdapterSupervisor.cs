namespace Youling.Sense.Safety;

public enum ChatAdapterState
{
    Disabled,
    Ready,
    Failed
}

public sealed record ChatDraftObservation(
    string AdapterId,
    string DraftText,
    DateTimeOffset ObservedAt,
    DateTimeOffset ExpiresAt);

/// <summary>
/// 聊天适配器只允许读取当前草稿候选，没有发送、键盘钩子、剪贴板或输入注入方法。
/// </summary>
public interface IReadOnlyChatAdapter
{
    string AdapterId { get; }

    ValueTask<ChatDraftObservation?> TryReadCurrentDraftAsync(
        CancellationToken cancellationToken);
}

public sealed class ChatReadOnlyAdapterSupervisor
{
    private readonly object _sync = new();
    private readonly Dictionary<string, Registration> _adapters =
        new(StringComparer.Ordinal);

    public void Register(IReadOnlyChatAdapter adapter, bool enabled = true)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        if (string.IsNullOrWhiteSpace(adapter.AdapterId)
            || adapter.AdapterId.Length > 64)
        {
            throw new ArgumentException("Chat adapter ID is invalid.", nameof(adapter));
        }

        lock (_sync)
        {
            _adapters[adapter.AdapterId] = new Registration(
                adapter,
                enabled ? ChatAdapterState.Ready : ChatAdapterState.Disabled,
                FailureCode: null);
        }
    }

    public IReadOnlyDictionary<string, ChatAdapterState> States
    {
        get
        {
            lock (_sync)
            {
                return _adapters.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value.State,
                    StringComparer.Ordinal);
            }
        }
    }

    public async ValueTask<ChatDraftObservation?> TryReadAsync(
        string adapterId,
        CancellationToken cancellationToken)
    {
        IReadOnlyChatAdapter adapter;
        lock (_sync)
        {
            if (!_adapters.TryGetValue(adapterId, out var registration)
                || registration.State != ChatAdapterState.Ready)
            {
                return null;
            }

            adapter = registration.Adapter;
        }

        try
        {
            return await adapter
                .TryReadCurrentDraftAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            DisableFailedAdapter(adapterId, "adapter_failure");
            return null;
        }
    }

    public void DisableFailedAdapter(string adapterId, string failureCode)
    {
        lock (_sync)
        {
            if (_adapters.TryGetValue(adapterId, out var registration))
            {
                _adapters[adapterId] = registration with
                {
                    State = ChatAdapterState.Failed,
                    FailureCode = failureCode
                };
            }
        }
    }

    public bool TryReset(string adapterId)
    {
        lock (_sync)
        {
            if (!_adapters.TryGetValue(adapterId, out var registration)
                || registration.State != ChatAdapterState.Failed)
            {
                return false;
            }

            _adapters[adapterId] = registration with
            {
                State = ChatAdapterState.Ready,
                FailureCode = null
            };
            return true;
        }
    }

    private sealed record Registration(
        IReadOnlyChatAdapter Adapter,
        ChatAdapterState State,
        string? FailureCode);
}
