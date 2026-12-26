using System.Net;
using System.Text;
using System.Text.Json;
using Youling.Gateway.Protocol;
using Youling.Infrastructure.Windows.Cloud;

namespace Youling.Sense.Tests;

public class DeepSeekTextTests
{
    private static readonly CloudPreferences Allowed = new(true, 20, 200);

    [Fact]
    public async Task TaskTextUsesCloudWithoutCliLogin_AndSharesUsageLedger()
    {
        var handler = new Stub(async request =>
        {
            Assert.Equal("/chat/completions", request.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("deepseek-flash", body.RootElement.GetProperty("model").GetString());
            Assert.False(body.RootElement.GetProperty("stream").GetBoolean());
            Assert.Equal("写一段测试", body.RootElement.GetProperty("messages")[1].GetProperty("content").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"choices":[{"message":{"content":"测试正文"}}],"usage":{"prompt_tokens":10,"completion_tokens":4}}""",
                    Encoding.UTF8, "application/json")
            };
        });
        var usage = Path.Combine(Path.GetTempPath(), "YoulingTests", Guid.NewGuid().ToString("N"), "usage.json");
        using var client = new DeepSeekTextClient(handler, () => (Allowed, "key"), usage);

        Assert.Equal("测试正文", await client.CompleteAsync("系统", "写一段测试", default));
        var totals = new CloudUsageLedger(usage).Read(DateTime.Now);
        Assert.Equal(1, totals.Today);
        Assert.Equal(10, totals.Input);
        Assert.Equal(4, totals.Output);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task MissingOrDisabledCloud_DoesNotSendTask()
    {
        var handler = new Stub(_ => throw new InvalidOperationException("不应发送"));
        using var client = new DeepSeekTextClient(handler, () => (new CloudPreferences(), ""), Usage());
        var error = await Assert.ThrowsAsync<DeepSeekTextException>(() =>
            client.CompleteAsync("系统", "帮我写", default));
        Assert.Equal("not_configured", error.Code);
        Assert.Equal(0, handler.Calls);
    }

    private static string Usage() => Path.Combine(Path.GetTempPath(), "YoulingTests",
        Guid.NewGuid().ToString("N"), "usage.json");

    private sealed class Stub(Func<HttpRequestMessage, Task<HttpResponseMessage>> response) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return response(request);
        }
    }
}
