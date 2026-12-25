using System.Text.Json;
using System.Text.Json.Serialization;

namespace Youling.Contracts.Capabilities;

public sealed class CapabilityProtocolFormatException(string message) : Exception(message);

/// <summary>
/// 有界 JSON 编解码。解码成功不代表消息可信；本地 IPC 仍须检查当前用户 ACL、
/// 来源身份、帧长、版本和端点。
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
        catch (JsonException)
        {
            throw new CapabilityProtocolFormatException("Capability protocol message is malformed.");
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
        options.Converters.Add(
            new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        return options;
    }
}
