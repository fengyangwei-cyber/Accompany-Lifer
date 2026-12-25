using System.Buffers.Binary;
using Youling.Contracts.Capabilities;
using Youling.Infrastructure.Windows.Ipc;

namespace Youling.Sense.Tests;

public sealed class CapabilityProtocolFramingTests
{
    [Fact]
    public async Task ValidFrame_RoundTrips()
    {
        using var stream = new MemoryStream();
        var message = new SenseHealthProbe(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            DateTimeOffset.UtcNow);

        await CapabilityProtocolFraming.WriteAsync(stream, message, CancellationToken.None);
        stream.Position = 0;
        var decoded = await CapabilityProtocolFraming.ReadAsync(stream, CancellationToken.None);

        Assert.Equal(message, Assert.IsType<SenseHealthProbe>(decoded));
    }

    [Fact]
    public async Task OversizedLength_IsRejectedBeforePayloadAllocation()
    {
        using var stream = new MemoryStream();
        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(
            header,
            CapabilityProtocol.MaximumMessageBytes + 1);
        await stream.WriteAsync(header);
        stream.Position = 0;

        await Assert.ThrowsAsync<InvalidDataException>(
            async () => await CapabilityProtocolFraming.ReadAsync(stream, CancellationToken.None));
    }

    [Fact]
    public async Task EmptyAndPartialHeaders_AreDistinguishable()
    {
        using var empty = new MemoryStream();
        Assert.Null(await CapabilityProtocolFraming.ReadAsync(empty, CancellationToken.None));

        using var partial = new MemoryStream([0x01, 0x00]);
        await Assert.ThrowsAsync<InvalidDataException>(
            async () => await CapabilityProtocolFraming.ReadAsync(partial, CancellationToken.None));
    }
}
