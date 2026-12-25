using Youling.Contracts.Capabilities;
using Youling.Infrastructure.Windows.Ipc;

namespace Youling.Guard.Ipc;

/// <summary>
/// Guard 使用当前用户范围内的能力管道发送紧急停止或健康探针。
/// 两个调用都不读取采集数据，也不延长任何能力租约。
/// </summary>
public sealed class GuardSenseClient(
    string? pipeName = null,
    TimeSpan? callTimeout = null)
{
    private readonly string _pipeName =
        pipeName ?? CapabilityPipeNames.CreateCurrentUserCapabilityPipe();
    private readonly TimeSpan _callTimeout =
        callTimeout ?? TimeSpan.FromSeconds(3);

    public async ValueTask<CapabilityEmergencyStopAcknowledgement?> RequestEmergencyStopAsync(
        CancellationToken cancellationToken = default)
    {
        var request = new CapabilityEmergencyStopRequest(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "guard-emergency-stop");
        return await SendAndWaitAsync<CapabilityEmergencyStopAcknowledgement>(
            request,
            acknowledgement => acknowledgement.CommandMessageId == request.MessageId,
            cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<bool> IsHealthyAsync(CancellationToken cancellationToken = default)
    {
        var request = new SenseHealthProbe(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            DateTimeOffset.UtcNow);
        var acknowledgement = await SendAndWaitAsync<SenseHealthAcknowledgement>(
            request,
            candidate => candidate.CommandMessageId == request.MessageId,
            cancellationToken).ConfigureAwait(false);
        return acknowledgement is
        {
            State: SenseHealthState.Ready or SenseHealthState.EmergencyStopped
        };
    }

    private async ValueTask<TResponse?> SendAndWaitAsync<TResponse>(
        CapabilityProtocolMessage request,
        Func<TResponse, bool> isMatchingResponse,
        CancellationToken cancellationToken)
        where TResponse : CapabilityProtocolMessage
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_callTimeout);
        try
        {
            await using var client = await CapabilityPipeClient.ConnectAsync(
                    _pipeName,
                    _callTimeout,
                    deadline.Token)
                .ConfigureAwait(false);
            await client.SendAsync(request, deadline.Token).ConfigureAwait(false);

            while (!deadline.IsCancellationRequested)
            {
                var response = await client.ReadAsync(deadline.Token).ConfigureAwait(false);
                if (response is null)
                {
                    return null;
                }

                if (response is TResponse typed && isMatchingResponse(typed))
                {
                    return typed;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
        catch (CapabilityProtocolFormatException)
        {
            return null;
        }

        return null;
    }
}
