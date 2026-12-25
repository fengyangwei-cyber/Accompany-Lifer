using System.IO.Pipes;
using System.Security.Principal;
using Youling.Contracts.Capabilities;

namespace Youling.Infrastructure.Windows.Ipc;

/// <summary>
/// 当前用户范围的能力管道客户端。它只传控制消息，不携带原始屏幕或音频。
/// </summary>
public sealed class CapabilityPipeClient : IAsyncDisposable
{
    private readonly NamedPipeClientStream _stream;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    private CapabilityPipeClient(NamedPipeClientStream stream)
    {
        _stream = stream;
    }

    public static async ValueTask<CapabilityPipeClient> ConnectAsync(
        string pipeName,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ValidatePipeName(pipeName);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Capability local IPC is supported on Windows only.");
        }

        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromSeconds(30))
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        var stream = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
            TokenImpersonationLevel.Identification);
        try
        {
            using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectTimeout.CancelAfter(timeout);
            await stream.ConnectAsync(connectTimeout.Token).ConfigureAwait(false);
            return new CapabilityPipeClient(stream);
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async ValueTask SendAsync(
        CapabilityProtocolMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await CapabilityProtocolFraming.WriteAsync(_stream, message, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public ValueTask<CapabilityProtocolMessage?> ReadAsync(CancellationToken cancellationToken = default) =>
        CapabilityProtocolFraming.ReadAsync(_stream, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _stream.DisposeAsync().ConfigureAwait(false);
        _writeGate.Dispose();
    }

    private static void ValidatePipeName(string pipeName)
    {
        if (string.IsNullOrWhiteSpace(pipeName)
            || pipeName.Length > 200
            || !pipeName.All(character =>
                char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'))
        {
            throw new ArgumentException("Pipe name is invalid.", nameof(pipeName));
        }
    }
}
