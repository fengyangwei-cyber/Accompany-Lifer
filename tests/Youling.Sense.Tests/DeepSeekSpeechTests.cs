using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Youling.Gateway.Protocol;
using Youling.Infrastructure.Windows.Cloud;
using Youling.Sense.Voice;

namespace Youling.Sense.Tests;

public class DeepSeekSpeechTests
{
    private static readonly CloudPreferences Allowed = new(true, 20, 200, AllowSpeech: true);
    private int _attempts;

    [Fact]
    public async Task AsrUsesOfficialRoute_Authentication_AndWaveUpload()
    {
        var handler = new Stub(async request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("api.deepseek.com", request.RequestUri!.Host);
            Assert.Equal("/v1/tools/asr", request.RequestUri.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("test-key", request.Headers.Authorization.Parameter);
            Assert.Equal("multipart/form-data", request.Content!.Headers.ContentType!.MediaType);
            var body = Encoding.Latin1.GetString(await request.Content.ReadAsByteArrayAsync());
            Assert.Contains("name=file", body);
            Assert.Contains("RIFF", body);
            Assert.Contains("WAVE", body);
            return Json(HttpStatusCode.OK, """{"request_id":"r","text":"你好小绒","duration_ms":1200}""");
        });
        using var client = new DeepSeekSpeechClient(handler, () => (Allowed, "test-key"), Usage());
        var pcm = Enumerable.Repeat((byte)0x21, 9_600).ToArray();
        Assert.Equal("你好小绒", await client.RecognizeAsync(pcm, default));
    }

    [Fact]
    public async Task TtsUsesSelectedDeepSeekVoice_AndReturnsCompleteWave()
    {
        byte[] expected;
        using (var wave = DeepSeekSpeechClient.WrapWave(new byte[4_800])) expected = wave.ToArray();
        var streamed = (byte[])expected.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(streamed.AsSpan(4), uint.MaxValue);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(streamed.AsSpan(40), uint.MaxValue);
        var handler = new Stub(async request =>
        {
            Assert.Equal("/v1/tools/tts", request.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("你好", json.RootElement.GetProperty("text").GetString());
            Assert.Equal("tide", json.RootElement.GetProperty("voice_id").GetString());
            Assert.Equal("wav", json.RootElement.GetProperty("format").GetString());
            Assert.True(json.RootElement.GetProperty("filter_markdown").GetBoolean());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(streamed) };
        });
        using var client = new DeepSeekSpeechClient(handler, () => (Allowed, "test-key"), Usage());
        using var output = new MemoryStream();
        await client.SynthesizeAsync("你好", "tide", output, default);
        Assert.Equal(expected, output.ToArray());
    }

    [Fact]
    public async Task SpeechRequiresExplicitPermission_AndNeverSendsWithoutIt()
    {
        var handler = new Stub(_ => throw new InvalidOperationException("不应发送网络请求"));
        using var client = new DeepSeekSpeechClient(handler, () => (new CloudPreferences(true), "key"), Usage());
        var ex = await Assert.ThrowsAsync<DeepSeekSpeechException>(() =>
            client.RecognizeAsync(new byte[9_600], default));
        Assert.Equal("permission", ex.Code);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task SharedDailyLimitStopsSpeechBeforeAnotherRequest()
    {
        var handler = new Stub(_ => Task.FromResult(Json(HttpStatusCode.OK, """{"text":"收到"}""")));
        using var client = new DeepSeekSpeechClient(handler,
            () => (new CloudPreferences(true, 1, 10, AllowSpeech: true), "key"), Usage());
        Assert.Equal("收到", await client.RecognizeAsync(new byte[9_600], default));
        var ex = await Assert.ThrowsAsync<DeepSeekSpeechException>(() =>
            client.RecognizeAsync(new byte[9_600], default));
        Assert.Equal("quota", ex.Code);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task PartialCaptionsDoNotConsumeTheFinalRequestReservation()
    {
        var handler = new Stub(_ => Task.FromResult(Json(HttpStatusCode.OK, """{"text":"收到"}""")));
        var usage = Usage();
        using var client = new DeepSeekSpeechClient(handler,
            () => (new CloudPreferences(true, 1, 10, AllowSpeech: true), "key"), usage);
        Assert.Equal("收到", await client.RecognizeAsync(new byte[9_600], default, reserveUsage: false));
        Assert.Equal(0, new CloudUsageLedger(usage).Read(DateTime.Now).Today);
        Assert.Equal("收到", await client.RecognizeAsync(new byte[9_600], default));
        Assert.Equal(1, new CloudUsageLedger(usage).Read(DateTime.Now).Today);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task TruncatedWave_IsRejectedBeforePlayback()
    {
        var handler = new Stub(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.ASCII.GetBytes("RIFF1234WAVEfmt "))
        }));
        using var client = new DeepSeekSpeechClient(handler, () => (Allowed, "key"), Usage());
        var ex = await Assert.ThrowsAsync<DeepSeekSpeechException>(() =>
            client.SynthesizeAsync("测试", "stella", new MemoryStream(), default));
        Assert.Equal("incomplete_audio", ex.Code);
    }

    [Fact]
    public async Task UnauthorizedSpeech_ReturnsActionableAuthError()
    {
        var handler = new Stub(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        using var client = new DeepSeekSpeechClient(handler, () => (Allowed, "bad"), Usage());
        var ex = await Assert.ThrowsAsync<DeepSeekSpeechException>(() =>
            client.RecognizeAsync(new byte[9_600], default));
        Assert.Equal("auth", ex.Code);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task TransientAsrOverload_RetriesOneRecordedPhrase()
    {
        var handler = new Stub(_ => Task.FromResult(++_attempts == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Json(HttpStatusCode.OK, """{"text":"这次听清了"}""")));
        using var client = new DeepSeekSpeechClient(handler, () => (Allowed, "key"), Usage());

        Assert.Equal("这次听清了", await client.RecognizeAsync(new byte[9_600], default));
        Assert.Equal(2, handler.Calls);
    }

    [Theory]
    [InlineData("你好，小绒！", "你好小绒", "你好小绒")]
    [InlineData("你好，小荣。", "你好小绒", "你好小绒")]
    [InlineData("今天天气很好", "你好小绒", "")]
    [InlineData("请停一下。", "停一下", "停一下")]
    public void WakeAndStopCommandsIgnorePunctuation(string text, string keyword, string expected) =>
        Assert.Equal(expected, DictationServer.MatchKeyword(text, keyword));

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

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
