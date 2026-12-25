using System.Buffers.Binary;
using Youling.Contracts.Capabilities;

namespace Youling.Infrastructure.Windows.Ipc;

/// <summary>
/// 本地管道使用“4 字节小端长度 + 一份协议消息”。长度在读入载荷前校验。
/// </summary>
public static class CapabilityProtocolFraming
{
    public static async ValueTask WriteAsync(
        Stream stream,
        CapabilityProtocolMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var payload = CapabilityProtocolCodec.Serialize(message);
        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);

        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async ValueTask<CapabilityProtocolMessage?> ReadAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var header = new byte[sizeof(int)];
        var headerBytesRead = await ReadUpToAsync(stream, header, cancellationToken).ConfigureAwait(false);
        if (headerBytesRead == 0)
        {
            return null;
        }

        if (headerBytesRead != header.Length)
        {
            throw new InvalidDataException("The capability protocol frame header is incomplete.");
        }

        var payloadLength = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (payloadLength < 1 || payloadLength > CapabilityProtocol.MaximumMessageBytes)
        {
            throw new InvalidDataException("The capability protocol frame length is outside the allowed range.");
        }

        var payload = new byte[payloadLength];
        if (await ReadUpToAsync(stream, payload, cancellationToken).ConfigureAwait(false) != payload.Length)
        {
            throw new InvalidDataException("The capability protocol frame payload is incomplete.");
        }

        return CapabilityProtocolCodec.Deserialize(payload);
    }

    private static async ValueTask<int> ReadUpToAsync(
        Stream stream,
        Memory<byte> destination,
        CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < destination.Length)
        {
            var read = await stream.ReadAsync(destination[total..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }
}
