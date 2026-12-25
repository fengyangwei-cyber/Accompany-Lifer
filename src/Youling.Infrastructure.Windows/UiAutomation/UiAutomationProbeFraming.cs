using System.Buffers.Binary;

namespace Youling.Infrastructure.Windows.UiAutomation;

public static class UiAutomationProbeFraming
{
    public static async ValueTask WriteRequestAsync(
        Stream stream,
        UiAutomationProbeRequest request,
        CancellationToken cancellationToken)
    {
        var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            request,
            UiAutomationProbeProtocol.JsonOptions);
        await WriteAsync(stream, payload, cancellationToken).ConfigureAwait(false);
    }

    public static async ValueTask WriteResponseAsync(
        Stream stream,
        UiAutomationProbeResponse response,
        CancellationToken cancellationToken)
    {
        var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            response,
            UiAutomationProbeProtocol.JsonOptions);
        await WriteAsync(stream, payload, cancellationToken).ConfigureAwait(false);
    }

    public static async ValueTask<UiAutomationProbeRequest?> ReadRequestAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        var payload = await ReadPayloadAsync(stream, cancellationToken).ConfigureAwait(false);
        return payload is null
            ? null
            : System.Text.Json.JsonSerializer.Deserialize<UiAutomationProbeRequest>(
                payload,
                UiAutomationProbeProtocol.JsonOptions);
    }

    public static async ValueTask<UiAutomationProbeResponse?> ReadResponseAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        var payload = await ReadPayloadAsync(stream, cancellationToken).ConfigureAwait(false);
        return payload is null
            ? null
            : System.Text.Json.JsonSerializer.Deserialize<UiAutomationProbeResponse>(
                payload,
                UiAutomationProbeProtocol.JsonOptions);
    }

    private static async ValueTask WriteAsync(
        Stream stream,
        byte[] payload,
        CancellationToken cancellationToken)
    {
        if (payload.Length < 1 || payload.Length > UiAutomationProbeProtocol.MaximumFrameBytes)
        {
            throw new InvalidDataException("UI Automation probe frame exceeds its byte limit.");
        }

        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask<byte[]?> ReadPayloadAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        var header = new byte[sizeof(int)];
        var headerRead = await ReadUpToAsync(stream, header, cancellationToken).ConfigureAwait(false);
        if (headerRead == 0)
        {
            return null;
        }

        if (headerRead != header.Length)
        {
            throw new InvalidDataException("UI Automation probe frame header is incomplete.");
        }

        var payloadLength = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (payloadLength < 1 || payloadLength > UiAutomationProbeProtocol.MaximumFrameBytes)
        {
            throw new InvalidDataException("UI Automation probe frame length is invalid.");
        }

        var payload = new byte[payloadLength];
        if (await ReadUpToAsync(stream, payload, cancellationToken).ConfigureAwait(false)
            != payload.Length)
        {
            throw new InvalidDataException("UI Automation probe frame payload is incomplete.");
        }

        return payload;
    }

    private static async ValueTask<int> ReadUpToAsync(
        Stream stream,
        Memory<byte> destination,
        CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < destination.Length)
        {
            var read = await stream.ReadAsync(destination[total..], cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }
}
