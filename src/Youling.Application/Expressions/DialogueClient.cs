using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Youling.Gateway.Protocol;

namespace Youling.Application.Expressions;

/// <summary>本机网关已经收到并明确报告的上游错误，不再当作格式错误处理。</summary>
public sealed class DialogueGatewayException(string code, bool retryable)
    : IOException($"Dialogue gateway reported {code}.")
{
    public string Code { get; } = code;
    public bool Retryable { get; } = retryable;
}

public sealed class DialogueClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _secret;
    private readonly ConversationContextManager _context;

    public DialogueClient(Uri endpoint, string secret, HttpMessageHandler? handler = null,
        IConversationContextStore? contextStore = null)
    {
        if (endpoint.Scheme != "http" || endpoint.Host != "127.0.0.1" || secret.Length < 32)
            throw new ArgumentException("A local gateway and device credential are required.");
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
            { BaseAddress = endpoint };
        _secret = secret;
        _context = new ConversationContextManager(contextStore);
    }

    public static DialogueClient? FromEnvironment(IConversationContextStore? contextStore = null) =>
        Uri.TryCreate(Environment.GetEnvironmentVariable("YOULING_LOCAL_GATEWAY"), UriKind.Absolute, out var endpoint)
        && endpoint.Scheme == "http" && endpoint.Host == "127.0.0.1"
        && Environment.GetEnvironmentVariable("YOULING_DEVICE_SECRET") is { Length: >= 32 } key
            ? new DialogueClient(endpoint, key, contextStore: contextStore) : null;

    public async Task<string> AskAsync(string question, CancellationToken token, string? name = null,
        bool reason = false, string? jpeg = null, string? notes = null, Action<string>? progress = null,
        string? modeHint = null, bool rememberTurn = false)
    {
        var maximumQuestionLength = jpeg == null ? 500 : 1000;
        if (string.IsNullOrWhiteSpace(question) || question.Length > maximumQuestionLength ||
            LocalReply.Respond(question).Motion == PetMotionCue.SeriousSit)
            throw new ArgumentException("Message requires local handling.", nameof(question));

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var nonce = Guid.NewGuid().ToString("N");
        var proof = HMACSHA256.HashData(Encoding.UTF8.GetBytes(_secret),
            Encoding.UTF8.GetBytes($"1\ndesktop\n{now}\n{nonce}"));
        using var auth = await _http.PostAsJsonAsync("/v1/auth/device-token",
            new DeviceTokenRequest(1, "desktop", now, nonce, Convert.ToBase64String(proof)), GatewayJson.Options, token);
        auth.EnsureSuccessStatusCode();
        var device = await auth.Content.ReadFromJsonAsync<DeviceTokenResponse>(GatewayJson.Options, token)
            ?? throw new InvalidDataException();

        var routedQuestion = string.IsNullOrWhiteSpace(modeHint)
            ? question
            : $"[本机互动模式提示：{modeHint.Trim()}]\n用户说：{question}";
        var prepared = _context.Prepare(routedQuestion, notes);
        var prompt = prepared.Prompt;
        GatewayInputPart[] input = jpeg == null
            ? prepared.Messages.Select(message => new GatewayInputPart("text", message.Text, null, null)).ToArray()
            : [new("text", routedQuestion, null, null), new("image", null, "image/jpeg", jpeg)];
        var task = new GatewayTaskRequest(1, Guid.NewGuid(), jpeg != null ? "vision" : reason ? "reason" : "companion",
            jpeg == null ? GatewayTaskKind.Dialogue : GatewayTaskKind.Multimodal,
            GatewayProtocol.DialogueOutputContract, 3000, input, name);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/tasks/stream")
        {
            Content = JsonContent.Create(task, options: GatewayJson.Options)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", device.AccessToken);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token));
        var deltas = new StringBuilder();
        long last = -1;
        while (await reader.ReadLineAsync(token) is { } line)
        {
            var item = JsonSerializer.Deserialize<GatewayStreamEvent>(line, GatewayJson.Options)
                ?? throw new InvalidDataException();
            if (item.RequestId != task.RequestId || item.ProtocolVersion != 1 || item.Sequence <= last)
                throw new InvalidDataException();
            last = item.Sequence;
            if (item.Type == GatewayStreamEventType.TextDelta)
            {
                deltas.Append(item.TextDelta);
                if (deltas.Length > task.MaxOutputCharacters) throw new InvalidDataException();
                progress?.Invoke(deltas.ToString());
                continue;
            }
            if (item.Type == GatewayStreamEventType.Error)
                throw new DialogueGatewayException(
                    item.Error?.Code ?? "provider_failed", item.Error?.Retryable == true);
            if (item.Type != GatewayStreamEventType.Completed || item.StructuredOutput?.ReplyText is not { } answer
                || string.IsNullOrWhiteSpace(answer) || answer.Length > task.MaxOutputCharacters
                || (deltas.Length > 0 && answer != deltas.ToString())) throw new InvalidDataException();
            token.ThrowIfCancellationRequested();
            if (jpeg == null || rememberTurn) _context.RecordTurn(question, answer);
            return answer.Trim();
        }
        throw new InvalidDataException();
    }

    public void Clear() => _context.Clear();
    public void Dispose() => _http.Dispose();
}
