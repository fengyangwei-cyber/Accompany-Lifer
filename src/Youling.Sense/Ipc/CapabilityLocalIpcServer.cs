using System.IO.Pipes;
using Youling.Contracts.Capabilities;
using Youling.Infrastructure.Windows.Ipc;
using Youling.Sense.Capabilities;
using Youling.Sense.Capture;

namespace Youling.Sense.Ipc;

/// <summary>
/// 当前用户范围的本地控制管道。每个实例只允许一条连接；
/// 客户端必须在空闲超时前发送心跳，但心跳不会延长采集租约。
/// </summary>
public sealed class CapabilityLocalIpcServer(
    CapabilityLeaseCoordinator coordinator,
    ISenseClock clock,
    string? pipeName = null,
    TimeSpan? ioTimeout = null)
{
    private readonly CapabilityLeaseCoordinator _coordinator =
        coordinator ?? throw new ArgumentNullException(nameof(coordinator));
    private readonly ISenseClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly string _pipeName =
        pipeName ?? CapabilityPipeNames.CreateCurrentUserCapabilityPipe();
    private readonly TimeSpan _ioTimeout = ValidateTimeout(ioTimeout ?? TimeSpan.FromSeconds(5));
    private int _started;

    public string PipeName => _pipeName;

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("The capability IPC server is already running.");
        }

        var firstInstance = true;
        while (!cancellationToken.IsCancellationRequested)
        {
            await using var pipe = CreateServerPipe(firstInstance);
            firstInstance = false;
            try
            {
                await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await HandleConnectionAsync(pipe, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (IOException)
            {
                // 单个客户端断开或畸形连接只结束当前会话，Sense 服务继续接受下一次连接。
            }
            catch (InvalidDataException)
            {
                // 超限、半帧、畸形 JSON 一律关闭连接，不回显或记录原始内容。
            }
            catch (CapabilityProtocolFormatException)
            {
                // 解码失败只关闭当前会话。
            }
        }
    }

    private async ValueTask HandleConnectionAsync(
        NamedPipeServerStream pipe,
        CancellationToken serverCancellationToken)
    {
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(serverCancellationToken);
        using var sendGate = new SemaphoreSlim(1, 1);

        try
        {
            await RunCommandsAsync(pipe, sendGate, connection.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!serverCancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (IOException)
        {
            return;
        }
    }

    private async Task RunCommandsAsync(
        NamedPipeServerStream pipe,
        SemaphoreSlim sendGate,
        CancellationToken connectionCancellationToken)
    {
        while (!connectionCancellationToken.IsCancellationRequested)
        {
            CapabilityProtocolMessage? message;
            using (var readTimeout =
                   CancellationTokenSource.CreateLinkedTokenSource(connectionCancellationToken))
            {
                readTimeout.CancelAfter(_ioTimeout);
                try
                {
                    message = await CapabilityProtocolFraming
                        .ReadAsync(pipe, readTimeout.Token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!connectionCancellationToken.IsCancellationRequested)
                {
                    return;
                }
            }

            if (message is null)
            {
                return;
            }

            CapabilityProtocolMessage response;
            try
            {
                response = await DispatchAsync(message, connectionCancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!connectionCancellationToken.IsCancellationRequested)
            {
                // 命令处理超时只关闭当前会话；已收到的撤销和紧急停止不响应超时取消。
                return;
            }

            await SendAsync(pipe, sendGate, response, connectionCancellationToken).ConfigureAwait(false);
        }
    }

    private async ValueTask<CapabilityProtocolMessage> DispatchAsync(
        CapabilityProtocolMessage message,
        CancellationToken connectionCancellationToken)
    {
        using var processingTimeout =
            CancellationTokenSource.CreateLinkedTokenSource(connectionCancellationToken);
        processingTimeout.CancelAfter(_ioTimeout);

        return message switch
        {
            CapabilityEmergencyStopRequest emergency => await _coordinator
                .EmergencyStopAsync(emergency, CancellationToken.None)
                .ConfigureAwait(false),
            CapabilityStopRequest stop => await _coordinator.HandleAsync(stop, CancellationToken.None).ConfigureAwait(false),
            CapabilityLeaseRevoke revoke => await _coordinator
                .HandleAsync(revoke, CancellationToken.None)
                .ConfigureAwait(false),
            SenseHealthProbe health => HandleHealth(health),
            CapabilityStateQuery stateQuery
                when stateQuery.ProtocolVersion == CapabilityProtocol.CurrentVersion
                     && stateQuery.MessageId != Guid.Empty
                     && stateQuery.SentAt != default => HandleStateQuery(stateQuery),
            _ => await _coordinator.HandleAsync(message, processingTimeout.Token).ConfigureAwait(false)
        };
    }

    private CapabilityStateQueryResult HandleStateQuery(CapabilityStateQuery query)
    {
        var now = _clock.UtcNow;
        return new CapabilityStateQueryResult(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            now,
            query.MessageId,
            _coordinator.GetSnapshots());
    }

    private SenseHealthAcknowledgement HandleHealth(SenseHealthProbe probe)
    {
        var now = _clock.UtcNow;
        if (probe.ProtocolVersion != CapabilityProtocol.CurrentVersion)
        {
            return new SenseHealthAcknowledgement(
                CapabilityProtocol.CurrentVersion,
                Guid.NewGuid(),
                now,
                probe.MessageId,
                SenseHealthState.RejectedUnsupportedVersion);
        }

        if (probe.MessageId == Guid.Empty || probe.SentAt == default)
        {
            return new SenseHealthAcknowledgement(
                CapabilityProtocol.CurrentVersion,
                Guid.NewGuid(),
                now,
                probe.MessageId,
                SenseHealthState.RejectedInvalidMessage);
        }

        return new SenseHealthAcknowledgement(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            now,
            probe.MessageId,
            _coordinator.IsEmergencyStopped
                ? SenseHealthState.EmergencyStopped
                : SenseHealthState.Ready);
    }

    private async ValueTask SendAsync(
        Stream pipe,
        SemaphoreSlim sendGate,
        CapabilityProtocolMessage message,
        CancellationToken connectionCancellationToken)
    {
        await sendGate.WaitAsync(connectionCancellationToken).ConfigureAwait(false);
        try
        {
            using var writeTimeout =
                CancellationTokenSource.CreateLinkedTokenSource(connectionCancellationToken);
            writeTimeout.CancelAfter(_ioTimeout);
            await CapabilityProtocolFraming
                .WriteAsync(pipe, message, writeTimeout.Token)
                .ConfigureAwait(false);
        }
        finally
        {
            sendGate.Release();
        }
    }

    private NamedPipeServerStream CreateServerPipe(bool firstInstance)
    {
        var options = PipeOptions.Asynchronous
            | PipeOptions.CurrentUserOnly
            | PipeOptions.WriteThrough;
        if (firstInstance)
        {
            options |= PipeOptions.FirstPipeInstance;
        }

        return new NamedPipeServerStream(
            _pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            options);
    }

    private static TimeSpan ValidateTimeout(TimeSpan timeout) =>
        timeout > TimeSpan.Zero && timeout <= TimeSpan.FromSeconds(30)
            ? timeout
            : throw new ArgumentOutOfRangeException(nameof(timeout));
}
