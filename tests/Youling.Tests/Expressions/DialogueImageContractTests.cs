using System.Net;
using System.Text;
using System.Text.Json;
using Youling.Application.Expressions;
using Youling.Gateway.Protocol;

namespace Youling.Tests.Expressions;

public sealed class DialogueImageContractTests
{
    [Fact]
    public async Task DirectLookRetainsTheImageTurnForVoiceFollowUp()
    {
        var handler = new StreamHandler();
        using var client = new DialogueClient(new Uri("http://127.0.0.1:43123"),
            new string('s', 64), handler);
        var jpeg = Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xD9]);

        await client.AskAsync("看一眼当前窗口", default, jpeg: jpeg,
            modeHint: "这是刚截取的窗口，直接理解", rememberTurn: true);
        Assert.Contains("这是刚截取的窗口", handler.Requests[0][0], StringComparison.Ordinal);

        await client.AskAsync("刚才那个按钮是做什么的", default);
        Assert.Contains(handler.Requests[1], text => text.Contains("看一眼当前窗口", StringComparison.Ordinal));
        Assert.Contains(handler.Requests[1], text => text.Contains("刚才那个按钮是做什么的", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MultimodalJudgmentPromptUsesTheGatewayThousandCharacterLimit()
    {
        var handler = new StreamHandler();
        using var client = new DialogueClient(new Uri("http://127.0.0.1:43123"),
            new string('s', 64), handler);
        var prompt = new string('鲸', 826);

        var answer = await client.AskAsync(prompt, default,
            jpeg: Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xD9]));

        Assert.Equal(prompt, handler.Prompt);
        Assert.Contains("\"speak\":true", answer, StringComparison.Ordinal);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.AskAsync(new string('鲸', 1001), default,
                jpeg: Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xD9])));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.AskAsync(new string('鲸', 501), default));
    }

    [Fact]
    public async Task GatewayErrorEventKeepsItsReasonInsteadOfBecomingMalformedData()
    {
        using var client = new DialogueClient(new Uri("http://127.0.0.1:43123"),
            new string('s', 64), new ErrorStreamHandler());

        var error = await Assert.ThrowsAsync<DialogueGatewayException>(() =>
            client.AskAsync("你好", default));

        Assert.Equal("provider_quota_reached", error.Code);
        Assert.False(error.Retryable);
    }

    private sealed class StreamHandler : HttpMessageHandler
    {
        public string? Prompt { get; private set; }
        public List<string[]> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/v1/auth/device-token")
            {
                var token = new DeviceTokenResponse(1, "test-token",
                    DateTimeOffset.UtcNow.AddMinutes(5), ["tasks.execute"]);
                return Json(token);
            }
            if (request.RequestUri.AbsolutePath != "/v1/tasks/stream")
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var root = body.RootElement;
            Prompt = root.GetProperty("input")[0].GetProperty("text").GetString();
            Requests.Add(root.GetProperty("input").EnumerateArray()
                .Select(part => part.TryGetProperty("text", out var text) ? text.GetString() ?? "" : "")
                .Where(text => text.Length > 0).ToArray());
            var requestId = root.GetProperty("requestId").GetGuid();
            var reply = """{"scene":"conversation","speak":true,"comment":"这句接住你了。"}""";
            var completed = new GatewayStreamEvent(1, requestId, 1,
                GatewayStreamEventType.Completed, null,
                new GatewayStructuredOutput(reply), null);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(completed, GatewayJson.Options) + "\n",
                    Encoding.UTF8, "application/x-ndjson")
            };
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(value, GatewayJson.Options),
                Encoding.UTF8, "application/json")
        };
    }

    private sealed class ErrorStreamHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/v1/auth/device-token")
            {
                var token = new DeviceTokenResponse(1, "test-token",
                    DateTimeOffset.UtcNow.AddMinutes(5), ["tasks.execute"]);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(token, GatewayJson.Options),
                        Encoding.UTF8, "application/json")
                };
            }

            using var body = JsonDocument.Parse(
                await request.Content!.ReadAsStringAsync(cancellationToken));
            var requestId = body.RootElement.GetProperty("requestId").GetGuid();
            var error = new GatewayStreamEvent(1, requestId, 1,
                GatewayStreamEventType.Error, null, null,
                new GatewayStreamError("provider_quota_reached", false));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(error, GatewayJson.Options) + "\n",
                    Encoding.UTF8, "application/x-ndjson")
            };
        }
    }
}
