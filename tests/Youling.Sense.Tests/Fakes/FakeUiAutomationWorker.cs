using Youling.Infrastructure.Windows.UiAutomation;

namespace Youling.Sense.Tests.Fakes;

internal sealed class FakeUiAutomationWorkerProcessFactory(
    Func<FakeUiAutomationWorkerProcess> create) : IUiAutomationWorkerProcessFactory
{
    public int StartCalls { get; private set; }
    public FakeUiAutomationWorkerProcess? Process { get; private set; }

    public IUiAutomationWorkerProcess Start(UiAutomationWorkerLaunchOptions options)
    {
        StartCalls++;
        _ = options;
        Process = create();
        return Process;
    }
}

internal sealed class FakeUiAutomationWorkerProcess(
    Stream standardOutput) : IUiAutomationWorkerProcess
{
    public MemoryStream Input { get; } = new();
    public Stream StandardInput => Input;
    public Stream StandardOutput { get; } = standardOutput;
    public bool HasExited { get; private set; }
    public bool KillCalled { get; private set; }
    public bool WaitCalled { get; private set; }
    public bool Disposed { get; private set; }

    public void KillEntireTree()
    {
        KillCalled = true;
        HasExited = true;
    }

    public ValueTask WaitForExitAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WaitCalled = true;
        HasExited = true;
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}

internal sealed class BlockingWorkerOutputStream : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        _ = buffer;
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        return 0;
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();
    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) =>
        throw new NotSupportedException();
    public override void SetLength(long value) =>
        throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();
}
