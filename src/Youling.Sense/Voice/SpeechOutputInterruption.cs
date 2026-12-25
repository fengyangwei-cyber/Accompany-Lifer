namespace Youling.Sense.Voice;

public interface IInterruptibleSpeechOutput
{
    ValueTask<bool> TryInterruptAsync(
        string reason,
        CancellationToken cancellationToken = default);
}

public sealed class SpeechOutputInterruptionController : IInterruptibleSpeechOutput, IDisposable
{
    private readonly object _sync = new();
    private SpeechOutputSession? _current;
    private long _generation;

    public SpeechOutputSession BeginOutput()
    {
        lock (_sync)
        {
            _current?.Cancel();
            var session = new SpeechOutputSession(++_generation);
            _current = session;
            return session;
        }
    }

    public ValueTask<bool> TryInterruptAsync(
        string reason,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 64)
        {
            throw new ArgumentException("Interruption reason is invalid.", nameof(reason));
        }

        lock (_sync)
        {
            var hadActiveOutput = _current is not null && !_current.IsCompleted;
            _current?.Cancel();
            _current = null;
            return ValueTask.FromResult(hadActiveOutput);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _current?.Cancel();
            _current = null;
        }
    }
}

public sealed class SpeechOutputSession : IDisposable
{
    private readonly CancellationTokenSource _cancellation = new();
    private int _completed;

    internal SpeechOutputSession(long generation)
    {
        Generation = generation;
    }

    public long Generation { get; }
    public CancellationToken CancellationToken => _cancellation.Token;
    public bool IsInterrupted => _cancellation.IsCancellationRequested;
    public bool IsCompleted => Volatile.Read(ref _completed) != 0;

    public void Complete()
    {
        if (Interlocked.Exchange(ref _completed, 1) == 0)
        {
            _cancellation.Dispose();
        }
    }

    public void Dispose() => Complete();

    internal void Cancel()
    {
        if (Volatile.Read(ref _completed) != 0)
        {
            return;
        }

        try
        {
            _cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已完成会话。
        }
    }
}
