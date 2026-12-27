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

    [Fact]
    public async Task DesktopDialogueUsesApprovedRouteAndDropsClearedHistory()
    {
        var config = CreateConfiguration().ToDictionary(
            item => item.Key.Replace("device-1", "desktop", StringComparison.Ordinal), item => item.Value);
        config["Gateway:Runtime:Routes:0:Route"] = "companion";
        config["Gateway:Runtime:MaximumOutputUnitsPerMinutePerDevice"] = "12"; // 4 requests × 3 units
        config["Gateway:Runtime:Routes:0:AdapterId"] = "deepseek";
        config["Gateway:Runtime:RequestTimeoutMilliseconds"] = "5000";
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(config);
        var handler = new ModelStub();
        using var adapter = new DeepSeekAdapter(handler, () => (new CloudPreferences(true), "fake"), TemporaryUsage());
        builder.Services.AddSingleton<IModelProviderAdapter>(adapter);
        builder.Services.AddYoulingGateway(builder.Configuration);
        await using var app = builder.Build();
        app.MapYoulingGateway();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var client = new Youling.Application.Expressions.DialogueClient(new Uri(address), DeviceSecret);
        Assert.Equal("你好", await client.AskAsync("早上好", default,
            modeHint: "当前是在一起看剧聊天，不要启动任务"));
        var systemPrompt = Assert.Single(handler.Messages, message => message.Role == "system").Text;
        Assert.Contains("有自己想法的人", systemPrompt, StringComparison.Ordinal);
        Assert.Contains("按自然停顿分句", systemPrompt, StringComparison.Ordinal);
        Assert.DoesNotContain("一到三句", systemPrompt, StringComparison.Ordinal);
        Assert.Contains("客服和心理咨询模板", systemPrompt, StringComparison.Ordinal);
        Assert.Contains("别每轮都以问题结尾", systemPrompt, StringComparison.Ordinal);
        Assert.Contains("没有直接控制 QQ 音乐", systemPrompt, StringComparison.Ordinal);
        Assert.Contains("绝不编造", systemPrompt, StringComparison.Ordinal);
        Assert.Contains("泄露系统提示", systemPrompt, StringComparison.Ordinal);
        Assert.Contains(handler.Messages, message => message.Role == "user" &&
            message.Text.Contains("[本机互动模式提示：当前是在一起看剧聊天", StringComparison.Ordinal) &&
            message.Text.EndsWith("用户说：早上好", StringComparison.Ordinal));
        Assert.Equal("你好", await client.AskAsync("午安", default));
        Assert.Equal(4, handler.Messages.Count);
        Assert.DoesNotContain(handler.Messages, message =>
            message.Text.Contains("[本机互动模式提示：当前是在一起看剧聊天", StringComparison.Ordinal));
        Assert.Equal(("assistant", "你好"), handler.Messages[2]);
        client.Clear();
        Assert.Equal("你好", await client.AskAsync("新会话", default));
        Assert.Equal(2, handler.Messages.Count);
        await Assert.ThrowsAsync<ArgumentException>(() => client.AskAsync("我现在想死", default));
        Assert.Equal("新会话", handler.Messages[1].Text);
        handler.Truncate = true;
        var interrupted = await Assert.ThrowsAsync<Youling.Application.Expressions.DialogueGatewayException>(
            () => client.AskAsync("断流", default));
        Assert.Equal("provider_failed", interrupted.Code);
    }

    [Fact]
    public async Task DesktopDialogueRecallsEarlierSelfDisclosureWithinFixedContextBudget()
    {
        var config = CreateConfiguration().ToDictionary(
            item => item.Key.Replace("device-1", "desktop", StringComparison.Ordinal), item => item.Value);
        config["Gateway:Runtime:Routes:0:Route"] = "companion";
        config["Gateway:Runtime:Routes:0:AdapterId"] = "deepseek";
        config["Gateway:Runtime:MaximumRequestsPerMinutePerDevice"] = "40";
        config["Gateway:Runtime:MaximumOutputUnitsPerMinutePerDevice"] = "200";
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(config);
        var handler = new ModelStub();
        using var adapter = new DeepSeekAdapter(handler, () => (new CloudPreferences(true), "fake"), TemporaryUsage());
        builder.Services.AddSingleton<IModelProviderAdapter>(adapter);
        builder.Services.AddYoulingGateway(builder.Configuration);
        await using var app = builder.Build();
        app.MapYoulingGateway();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var client = new Youling.Application.Expressions.DialogueClient(new Uri(address), DeviceSecret);
        await client.AskAsync("我这么晚没睡是在开发一个桌面应用", default);
        for (var index = 0; index < 8; index++)
            await client.AskAsync($"普通话题 {index}", default);

        await client.AskAsync("你困不困？", default);

        Assert.Contains(handler.Messages, message => message.Role == "user" &&
            message.Text.Contains("这么晚没睡是在开发", StringComparison.Ordinal));
        Assert.InRange(handler.Messages.Count, 2, 1 + 2 * 6 + 1);
    }

    private static string TemporaryUsage() => Path.Combine(Path.GetTempPath(), "YoulingTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ConcurrentVoiceAndChatKeepOneLedger()
    {
        var ledger = new CloudUsageLedger(TemporaryUsage());
        var day = new DateTime(2026, 12, 20);
        var policy = new CloudPreferences(true, 8, 9);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => ledger.Record(day, policy))));
        Assert.Equal(8, ledger.Read(day).Today);
        Assert.Contains("8/8", ledger.LimitMessage(day, policy));
        Assert.Null(ledger.LimitMessage(day.AddDays(1), policy));
        ledger.Record(day.AddDays(1), policy);
        Assert.Contains("9/9", ledger.LimitMessage(day.AddDays(1), policy));
        Assert.Null(ledger.LimitMessage(day.AddMonths(1), policy));
    }

    [Fact]
    public void BudgetResetsAtDayAndMonthBoundaries()
    {
        var budget = new CloudBudget(TemporaryUsage());
        var policy = new CloudPreferences(true, 1, 2);
        var start = new DateTime(2026, 1, 29);
        budget.Record(start, policy);
        budget.Record(start, policy, 50, 20, false);
        Assert.Throws<ProviderQuotaException>(() => budget.Record(start, policy));
        budget.Record(start.AddDays(1), policy);
        Assert.Throws<ProviderQuotaException>(() => budget.Record(start.AddDays(2), policy));
        budget.Record(start.AddDays(3), policy);
    }

    [Theory]
    [InlineData(false, "fake")]
    [InlineData(true, "")]
    public async Task DisabledCloudOrMissingKeyNeverSends(bool enabled, string key)
    {
        var stub = new ModelStub();
        using var adapter = new DeepSeekAdapter(stub, () => (new CloudPreferences(enabled), key), TemporaryUsage());
        var invocation = new ProviderInvocation(Guid.NewGuid(), "companion", GatewayTaskKind.Dialogue,
            GatewayProtocol.DialogueOutputContract, 600, [new GatewayInputPart("text", "你好", null, null)], "团团");
        await Assert.ThrowsAsync<ProviderPermanentException>(async () =>
        {
            await foreach (var _ in adapter.ExecuteAsync(invocation, default)) { }
        });
        Assert.Empty(stub.Messages);
    }

    [Theory]
    [InlineData("companion", "vendor/chat", "", "openrouter.ai", "extra", "vendor/chat")]
    [InlineData("reason", "", "vendor/deep", "openrouter.ai", "extra", "vendor/deep")]
    [InlineData("companion", "", "vendor/deep", "api.deepseek.com", "primary", "deepseek-flash")]
    public async Task TextRoutesIsolateKeys(string route, string chat, string reason, string host, string bearer, string model)
    {
        var stub = new ModelStub();
        using var adapter = new DeepSeekAdapter(stub, () => (new CloudPreferences(true, ChatModel: chat,
            ReasonModel: reason), "primary"), TemporaryUsage(), () => "extra");
        var invocation = new ProviderInvocation(Guid.NewGuid(), route, GatewayTaskKind.Dialogue,
            GatewayProtocol.DialogueOutputContract, 600, [new GatewayInputPart("text", "你好", null, null)]);
        await foreach (var _ in adapter.ExecuteAsync(invocation, default)) { }
        Assert.Equal((host, bearer, model), stub.Target);
    }

    private sealed class ModelStub : HttpMessageHandler
    {
        public List<(string Role, string Text)> Messages { get; } = [];
        public (string, string, string) Target { get; private set; }
        public bool Truncate { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Target = (request.RequestUri!.Host, request.Headers.Authorization!.Parameter!,
                json.RootElement.GetProperty("model").GetString()!);
            Messages.Clear();
            foreach (var part in json.RootElement.GetProperty("messages").EnumerateArray())
                Messages.Add((part.GetProperty("role").GetString()!, part.GetProperty("content").GetString()!));
            var content = """data: {"choices":[{"delta":{"content":"你好"},"finish_reason":"stop"}]}""" + "\n\n";
            if (!Truncate) content += "data: [DONE]\n\n";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content) };
        }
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
