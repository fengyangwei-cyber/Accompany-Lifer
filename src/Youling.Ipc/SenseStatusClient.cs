using Youling.Contracts.Capabilities;

namespace Youling.Infrastructure.Windows.Ipc;

public static class SenseStatusClient
{
    public static async Task<bool> StopAsync(CapabilityKind capability, string? pipe = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            await using var client = await CapabilityPipeClient.ConnectAsync(
                pipe ?? CapabilityPipeNames.CreateCurrentUserCapabilityPipe(),
                TimeSpan.FromMilliseconds(800), timeout.Token).ConfigureAwait(false);
            var stop = new CapabilityStopRequest(CapabilityProtocol.CurrentVersion, Guid.NewGuid(), DateTimeOffset.UtcNow, capability);
            await client.SendAsync(stop, timeout.Token).ConfigureAwait(false);
            return await client.ReadAsync(timeout.Token).ConfigureAwait(false) is CapabilityLeaseAcknowledgement ack
                && ack.CommandMessageId == stop.MessageId && ack.Capability == capability
                && ack.Result is CapabilityLeaseResult.Revoked or CapabilityLeaseResult.AlreadyStopped;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidDataException
            or CapabilityProtocolFormatException or UnauthorizedAccessException or TimeoutException)
        {
            return false;
        }
    }

    public static async Task<IReadOnlyList<CapabilitySnapshot>?> QueryAsync(string? pipe = null)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await using var client = await CapabilityPipeClient.ConnectAsync(
                pipe ?? CapabilityPipeNames.CreateCurrentUserCapabilityPipe(),
                TimeSpan.FromMilliseconds(600), deadline.Token).ConfigureAwait(false);
            var query = new CapabilityStateQuery(CapabilityProtocol.CurrentVersion, Guid.NewGuid(), DateTimeOffset.UtcNow);
            await client.SendAsync(query, deadline.Token).ConfigureAwait(false);
            while (await client.ReadAsync(deadline.Token).ConfigureAwait(false) is { } message)
            {
                if (message is CapabilityStateQueryResult result &&
                    result.ProtocolVersion == CapabilityProtocol.CurrentVersion &&
                    result.CommandMessageId == query.MessageId)
                    return result.Snapshots;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidDataException
            or CapabilityProtocolFormatException or UnauthorizedAccessException or TimeoutException)
        {
            return null;
        }
        return null;
    }
}
