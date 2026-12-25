using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Youling.Gateway.Protocol;
using Youling.Gateway.Security;
using Youling.Gateway.Validation;
using Youling.Sense.Tests.Fakes;

namespace Youling.Sense.Tests;

public sealed class B6GatewaySecurityAndValidationTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 12, 26, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DeviceProof_IssuesShortLivedToken_AndRejectsReplayAndExpiry()
    {
        var security = GatewayTestOptions.Security();
        var clock = new FakeGatewayClock(Start);
        var service = new DeviceTokenService(
            GatewayTestOptions.Options(security),
            clock);
        var request = CreateProofRequest(security, clock, "nonce-1234567890123456");

        var issued = service.Issue(request);

        Assert.Equal(GatewayTokenFailure.None, issued.Failure);
        Assert.NotNull(issued.Token);
        Assert.Equal(clock.UtcNow.AddSeconds(600), issued.Token.ExpiresAt);
        Assert.Contains(GatewayScopes.TaskExecute, issued.Token.Scopes);
        Assert.DoesNotContain(security.TokenSigningKey, issued.Token.AccessToken);
        Assert.DoesNotContain(security.Devices["device-1"].Secret, issued.Token.AccessToken);

        var valid = service.Validate(issued.Token.AccessToken, GatewayScopes.TaskExecute);
        Assert.Equal(GatewayTokenFailure.None, valid.Failure);
        Assert.Equal("device-1", valid.Device?.DeviceId);

        var replay = service.Issue(request);
        Assert.Equal(GatewayTokenFailure.ReplayDetected, replay.Failure);

        clock.Advance(TimeSpan.FromSeconds(601));
        var expired = service.Validate(issued.Token.AccessToken, GatewayScopes.TaskExecute);
        Assert.Equal(GatewayTokenFailure.Expired, expired.Failure);
    }

    [Fact]
    public void DeviceProof_RejectsBadSignatureTimestampAndScope()
    {
        var security = GatewayTestOptions.Security();
        security.Devices["device-1"].Scopes = [GatewayScopes.ManifestRead];
        var clock = new FakeGatewayClock(Start);
        var service = new DeviceTokenService(
            GatewayTestOptions.Options(security),
            clock);
        var validRequest = CreateProofRequest(security, clock, "nonce-abcdefghijklmnop");
        var badProof = validRequest with { Proof = Convert.ToBase64String(new byte[32]) };
        var stale = validRequest with
        {
            UnixTimeSeconds = clock.UtcNow.AddSeconds(-31).ToUnixTimeSeconds(),
            Nonce = "nonce-stale-1234567890"
        };

        Assert.Equal(GatewayTokenFailure.AuthenticationFailed, service.Issue(badProof).Failure);
        Assert.Equal(GatewayTokenFailure.Expired, service.Issue(stale).Failure);

        var issued = service.Issue(validRequest);
        Assert.Equal(GatewayTokenFailure.None, issued.Failure);
        var denied = service.Validate(
            issued.Token!.AccessToken,
            GatewayScopes.TaskExecute);
        Assert.Equal(GatewayTokenFailure.ScopeDenied, denied.Failure);
    }

    [Fact]
    public void StructuredDialogueOutput_RejectsActionsMemoryAndSettingsFields()
    {
        Assert.True(
            StructuredOutputValidator.TryValidateDialogue(
                """{"replyText":"我在听。"}""",
                100,
                "我在听。",
                out var valid,
                out _));
        Assert.Equal("我在听。", valid?.ReplyText);

        var forbidden = new[]
        {
            """{"replyText":"好","capabilityCommand":"enableMicrophone"}""",
            """{"replyText":"好","memoryWrite":{"text":"secret"}}""",
            """{"replyText":"好","settingOverride":{"microphone":true}}""",
            """{"replyText":"好","toolCall":{"name":"sendMessage"}}"""
        };
        Assert.All(forbidden, json =>
            Assert.False(
                StructuredOutputValidator.TryValidateDialogue(
                    json,
                    100,
                    streamedText: null,
                    out _,
                    out var error),
                error?.Message));
    }

    [Fact]
    public void StructuredDialogueOutput_RejectsMalformedMismatchAndOversize()
    {
        Assert.False(
            StructuredOutputValidator.TryValidateDialogue(
                "{not-json",
                100,
                streamedText: null,
                out _,
                out _));
        Assert.False(
            StructuredOutputValidator.TryValidateDialogue(
                """{"replyText":"final"}""",
                100,
                "different",
                out _,
                out _));
        Assert.False(
            StructuredOutputValidator.TryValidateDialogue(
                $$"""{"replyText":"{{new string('x', 101)}}"}""",
                100,
                streamedText: null,
                out _,
                out _));
    }

    [Fact]
    public void RequestJson_DisallowsUnknownCapabilityControlFields()
    {
        const string json = """
            {
              "protocolVersion": 1,
              "requestId": "11111111-1111-1111-1111-111111111111",
              "route": "dialogue.default",
              "task": "Dialogue",
              "outputContract": "dialogue.v1",
              "maxOutputCharacters": 100,
              "input": [{"kind":"text","text":"hello"}],
              "forceEnableMicrophone": true
            }
            """;

        Assert.Throws<JsonException>(
            () => JsonSerializer.Deserialize<GatewayTaskRequest>(
                json,
                GatewayJson.Options));
    }

    private static DeviceTokenRequest CreateProofRequest(
        GatewaySecurityOptions security,
        IGatewayClock clock,
        string nonce)
    {
        var unixTime = clock.UtcNow.ToUnixTimeSeconds();
        var proofPayload = Encoding.UTF8.GetBytes(
            $"1\ndevice-1\n{unixTime}\n{nonce}");
        var proof = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(security.Devices["device-1"].Secret),
            proofPayload);
        return new DeviceTokenRequest(
            1,
            "device-1",
            unixTime,
            nonce,
            Convert.ToBase64String(proof));
    }
}
