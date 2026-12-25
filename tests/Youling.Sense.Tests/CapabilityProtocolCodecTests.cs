using Youling.Contracts.Capabilities;

namespace Youling.Sense.Tests;

public sealed class CapabilityProtocolCodecTests
{
    [Fact]
    public void Grant_RoundTripsThroughVersionedJson()
    {
        var now = new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);
        var lease = new SensorLease(
            Guid.NewGuid(),
            CapabilityKind.Microphone,
            now,
            now.AddSeconds(2),
            "microphone-conversation");
        var grant = new CapabilityLeaseGrant(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            now,
            lease);

        var bytes = CapabilityProtocolCodec.Serialize(grant);
        var decoded = CapabilityProtocolCodec.Deserialize(bytes);

        Assert.Contains("\"messageType\":\"capabilityLeaseGrant\"", System.Text.Encoding.UTF8.GetString(bytes));
        Assert.Equal(grant, Assert.IsType<CapabilityLeaseGrant>(decoded));
        Assert.DoesNotContain("Lease", lease.Scope, StringComparison.OrdinalIgnoreCase);
        Assert.True(bytes.Length < CapabilityProtocol.MaximumMessageBytes);
    }

    [Fact]
    public void SystemAudioGrant_RoundTripsStructuredScope()
    {
        var now = new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);
        var lease = new SensorLease(
            Guid.NewGuid(),
            CapabilityKind.SystemAudio,
            now,
            now.AddSeconds(2),
            "system-audio-scope");
        var grant = new CapabilityLeaseGrant(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            now,
            lease)
        {
            SystemAudioScope = new SystemAudioCaptureScope(
                SystemAudioCaptureMode.TargetProcessTree,
                TargetProcessId: 4321,
                AllowDeviceLoopbackFallback: true)
        };

        var bytes = CapabilityProtocolCodec.Serialize(grant);
        var decoded = Assert.IsType<CapabilityLeaseGrant>(
            CapabilityProtocolCodec.Deserialize(bytes));

        Assert.Equal(grant.SystemAudioScope, decoded.SystemAudioScope);
        Assert.Contains("\"systemAudioScope\"", System.Text.Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void Deserialize_RejectsEmptyOversizedAndMalformedFrames()
    {
        Assert.Throws<CapabilityProtocolFormatException>(
            () => CapabilityProtocolCodec.Deserialize(ReadOnlyMemory<byte>.Empty));
        Assert.Throws<CapabilityProtocolFormatException>(
            () => CapabilityProtocolCodec.Deserialize(
                new byte[CapabilityProtocol.MaximumMessageBytes + 1]));
        Assert.Throws<CapabilityProtocolFormatException>(
            () => CapabilityProtocolCodec.Deserialize(
                System.Text.Encoding.UTF8.GetBytes("{not-json")));
    }
}
