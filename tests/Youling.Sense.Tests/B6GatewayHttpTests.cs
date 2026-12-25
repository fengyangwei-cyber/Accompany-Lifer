using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Youling.Gateway.Host;
using Youling.Gateway.Protocol;
using Youling.Gateway.Providers;
using Youling.Gateway.Security;
using Youling.Sense.Tests.Fakes;

namespace Youling.Sense.Tests;

public sealed class B6GatewayHttpTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 12, 26, 8, 0, 0, TimeSpan.Zero);
    private const string DeviceSecret =
        "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd";

    [Fact]
    public async Task Gateway_IssuesToken_StreamsNdjson_AndRejectsUnknownControls()
    {
        var clock = new FakeGatewayClock(Start);
        var adapter = new FakeModelProviderAdapter(
            "fake-adapter",
            GatewayTaskKind.Dialogue);
        adapter.Handler = (invocation, cancellationToken) =>
            invocation.Input[0].Text == "malformed"
                ? GatewayTestResponses.FinalOnly(
                    """{"replyText":"不要","capabilityCommand":"enableMicrophone"}""",
                    cancellationToken)
                : GatewayTestResponses.Successful(
                    invocation,
                    "来自网关的回复",
                    cancellationToken: cancellationToken);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(CreateConfiguration());
        builder.Services.AddSingleton<IModelProviderAdapter>(adapter);
        builder.Services.AddYoulingGateway(builder.Configuration);
        builder.Services.AddSingleton<IGatewayClock>(clock);
        await using var app = builder.Build();
        app.MapYoulingGateway();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!
            .Addresses
            .Single();
        using var http = new HttpClient { BaseAddress = new Uri(address) };

        var healthResponse = await http.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);
        var health = JsonSerializer.Deserialize<GatewayHealthResponse>(
            await healthResponse.Content.ReadAsStringAsync(),
            GatewayJson.Options);
        Assert.Equal("ready", health?.Status);
        Assert.Equal(1, health?.RouteCount);

        var token = await IssueTokenAsync(http, clock);
       http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token.AccessToken);
        var manifestResponse = await http.GetAsync("/v1/manifest");
        Assert.Equal(HttpStatusCode.OK, manifestResponse.StatusCode);
        var manifest = JsonSerializer.Deserialize<GatewayManifest>(
            await manifestResponse.Content.ReadAsStringAsync(),
            GatewayJson.Options);
        Assert.Equal("manifest.test-1", manifest?.ManifestVersion);
        Assert.Equal("neutral-model", Assert.Single(manifest!.Routes).ModelId);

        var request = CreateTaskRequest("hello");
        var response = await PostJsonAsync(http, "/v1/tasks/stream", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/x-ndjson", response.Content.Headers.ContentType?.MediaType);
        var events = ParseNdjson(await response.Content.ReadAsStringAsync());

        Assert.Collection(
            events,
            first =>
            {
                Assert.Equal(GatewayStreamEventType.TextDelta, first.Type);
                Assert.Equal("来自网关的回复", first.TextDelta);
            },
            second =>
            {
                Assert.Equal(GatewayStreamEventType.Completed, second.Type);
                Assert.Equal("来自网关的回复", second.StructuredOutput?.ReplyText);
            });
        var tokenJson = JsonSerializer.Serialize(token, GatewayJson.Options);
        Assert.DoesNotContain(DeviceSecret, tokenJson);

        const string unknownField = """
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
        var unknownResponse = await PostRawJsonAsync(
            http,
            "/v1/tasks/stream",
            unknownField);
        Assert.Equal(HttpStatusCode.BadRequest, unknownResponse.StatusCode);

        var malformedResponse = await PostJsonAsync(
            http,
            "/v1/tasks/stream",
            CreateTaskRequest("malformed"));
        Assert.Equal(HttpStatusCode.OK, malformedResponse.StatusCode);
        var malformedEvents = ParseNdjson(
            await malformedResponse.Content.ReadAsStringAsync());
        var error = Assert.Single(malformedEvents);
        Assert.Equal(GatewayStreamEventType.Error, error.Type);
        Assert.Equal("provider_output_invalid", error.Error?.Code);
    }

    private static Dictionary<string, string?> CreateConfiguration() =>
        new()
        {
            ["Gateway:Security:TokenSigningKey"] = new string('s', 64),
            ["Gateway:Security:TokenLifetimeSeconds"] = "600",
            ["Gateway:Security:RequestClockSkewSeconds"] = "30",
            ["Gateway:Security:Devices:device-1:Secret"] = DeviceSecret,
            ["Gateway:Security:Devices:device-1:Scopes:0"] = "tasks.execute",
            ["Gateway:Security:Devices:device-1:Scopes:1"] = "manifest.read",
            ["Gateway:Runtime:ManifestVersion"] = "manifest.test-1",
            ["Gateway:Runtime:RequestTimeoutMilliseconds"] = "500",
            ["Gateway:Runtime:MaximumAttempts"] = "2",
            ["Gateway:Runtime:CircuitFailureThreshold"] = "2",
            ["Gateway:Runtime:CircuitOpenSeconds"] = "10",
            ["Gateway:Runtime:MaximumConcurrentRequestsPerDevice"] = "2",
            ["Gateway:Runtime:MaximumRequestsPerMinutePerDevice"] = "5",
            ["Gateway:Runtime:MaximumOutputUnitsPerMinutePerDevice"] = "10",
            ["Gateway:Runtime:Routes:0:Route"] = "dialogue.default",
            ["Gateway:Runtime:Routes:0:AdapterId"] = "fake-adapter",
            ["Gateway:Runtime:Routes:0:ModelId"] = "neutral-model",
            ["Gateway:Runtime:Routes:0:ModelVersion"] = "v1",
            ["Gateway:Runtime:Routes:0:PromptId"] = "youling-dialogue",
            ["Gateway:Runtime:Routes:0:PromptVersion"] = "p1",
            ["Gateway:Runtime:Routes:0:OutputContract"] = "dialogue.v1",
            ["Gateway:Runtime:Routes:0:Tasks:0"] = "Dialogue",
            ["Gateway:Runtime:Routes:0:Enabled"] = "true"
        };

    private static async Task<DeviceTokenResponse> IssueTokenAsync(
        HttpClient http,
        IGatewayClock clock)
    {
        var nonce = "nonce-http-1234567890123456";
        var unixTime = clock.UtcNow.ToUnixTimeSeconds();
        var payload = Encoding.UTF8.GetBytes($"1\ndevice-1\n{unixTime}\n{nonce}");
        var proof = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(DeviceSecret),
            payload);
        var request = new DeviceTokenRequest(
            1,
            "device-1",
            unixTime,
            nonce,
            Convert.ToBase64String(proof));
        var response = await PostJsonAsync(
            http,
            "/v1/auth/device-token",
            request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonSerializer.Deserialize<DeviceTokenResponse>(
                await response.Content.ReadAsStringAsync(),
                GatewayJson.Options)
            ?? throw new InvalidOperationException("Gateway did not return a token.");
    }

    private static GatewayTaskRequest CreateTaskRequest(string text) =>
        new(
            GatewayProtocol.CurrentVersion,
            Guid.NewGuid(),
            "dialogue.default",
            GatewayTaskKind.Dialogue,
            GatewayProtocol.DialogueOutputContract,
            MaxOutputCharacters: 1000,
            [new GatewayInputPart("text", text, MediaType: null, Base64Data: null)]);

    private static async Task<HttpResponseMessage> PostJsonAsync<T>(
        HttpClient http,
        string path,
        T value)
    {
        var json = JsonSerializer.Serialize(value, GatewayJson.Options);
        return await PostRawJsonAsync(http, path, json);
    }

    private static async Task<HttpResponseMessage> PostRawJsonAsync(
        HttpClient http,
        string path,
        string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        return await http.PostAsync(path, content);
    }

    private static GatewayStreamEvent[] ParseNdjson(string body) =>
        body.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<GatewayStreamEvent>(
                line,
                GatewayJson.Options)!)
            .ToArray();
}
