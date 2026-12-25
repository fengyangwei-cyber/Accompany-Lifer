using Youling.Contracts.Capabilities;

namespace Youling.Infrastructure.Windows.Ipc;

public static class SenseStatusClient
{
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
