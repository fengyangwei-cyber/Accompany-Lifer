using System.Text.Json;
using System.Text.Json.Serialization;
using Youling.Contracts.Capabilities;

namespace Youling.Sense.Capabilities;

public sealed class CapabilityProtocolFormatException(string message) : Exception(message);

/// <summary>
/// B0 的有界 JSON 编解码。B1 接入本地 IPC 时仍必须先限制帧大小和当前用户访问，
/// 解码成功不代表消息可信。
/// </summary>
public static class CapabilityProtocolCodec
{
    private static readonly JsonSerializerOptions SerializerOptions = CreateOptions();

    public static byte[] Serialize(CapabilityProtocolMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, SerializerOptions);
        if (bytes.Length > CapabilityProtocol.MaximumMessageBytes)
        {
            throw new CapabilityProtocolFormatException(
                $"Capability protocol messages cannot exceed {CapabilityProtocol.MaximumMessageBytes} bytes.");
        }

        return bytes;
    }

    public static CapabilityProtocolMessage Deserialize(ReadOnlyMemory<byte> frame)
    {
        if (frame.IsEmpty || frame.Length > CapabilityProtocol.MaximumMessageBytes)
        {
            throw new CapabilityProtocolFormatException(
                $"Capability protocol frames must be 1..{CapabilityProtocol.MaximumMessageBytes} bytes.");
        }

        try
        {
            return JsonSerializer.Deserialize<CapabilityProtocolMessage>(frame.Span, SerializerOptions)
                ?? throw new CapabilityProtocolFormatException("Capability protocol message is empty.");
        }
        catch (JsonException exception)
        {
            throw new CapabilityProtocolFormatException("Capability protocol message is malformed.") { Source = exception.Source };
        }
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            MaxDepth = 16,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
