using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Youling.Gateway.Protocol;

namespace Youling.Gateway.Providers;

/// <summary>本机推理专用。地址由网关配置，禁止重定向和系统代理。</summary>
public sealed class LocalChatAdapter : IModelProviderAdapter, IDisposable
{
    private readonly HttpClient _http;

    public LocalChatAdapter(Uri endpoint, string? key, HttpMessageHandler? handler = null)
    {
        if (!endpoint.IsLoopback || endpoint.Scheme != "http" || endpoint.Host != "127.0.0.1")
            throw new ArgumentException("Local inference requires IPv4 loopback.", nameof(endpoint));
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        {
            BaseAddress = endpoint
        };
        if (!string.IsNullOrEmpty(key))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
    }

    public ProviderAdapterDescriptor Descriptor { get; } =
        new("local-chat", new HashSet<GatewayTaskKind> { GatewayTaskKind.Dialogue });

    public async IAsyncEnumerable<ProviderStreamChunk> ExecuteAsync(
        ProviderInvocation invocation, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (invocation.Input.Count % 2 != 1)
            throw new ProviderPermanentException("Invalid conversation.");
        var name = invocation.CompanionName ?? "小绒";
        string? partner = null;
        // 只从当前会话用户本人明确说出的称呼补充角色信息，不从助手回答中推断。
        for (var i = 0; i < invocation.Input.Count; i += 2)
        {
            var match = System.Text.RegularExpressions.Regex.Match(invocation.Input[i].Text!,
                @"(?:^|[，。！,\s])(?:我叫|叫我)([\p{L}\d]{1,10})(?:$|[，。！,\s])",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
            if (match.Success && match.Groups[1].Value is not ("什么" or "什么名字" or "啥" or "啥名字"))
                partner = match.Groups[1].Value;
        }
        // 称呼是可核对的会话事实。小模型容易把双方称呼调换，纯称呼查询使用已知值。
        var query = invocation.Input[^1].Text!.Trim().TrimEnd('？', '?', '。', '！');
        var identity = query switch
        {
            "你叫什么" or "你叫什么名字" or "你是谁" or "那你叫什么" or "你的名字是什么"
                => $"我叫{name}，是陪在你桌边的布偶兔。",
            "我叫什么" or "我叫什么名字" or "我刚才说我叫什么名字" or "我是谁" or "你记得我的名字吗" or "我的名字是什么"
                => partner == null ? "这几句里还没听清你的名字。你希望我怎么称呼你？" : $"你叫{partner}。",
            _ => null
        };
        if (identity != null)
        {
            yield return new(ProviderChunkKind.FinalStructuredOutput, null,
                JsonSerializer.Serialize(new GatewayStructuredOutput(identity), GatewayJson.Options));
            yield break;
        }
        var friend = partner == null ? "和你聊天的是你的朋友。" : $"和你聊天的朋友名字叫{partner}。";
        var messages = new List<object>
        {
            new { role = "system", content = $"你是桌面布偶兔，名字叫{name}。{friend}你称呼对方为“你”。根据上下文用一两句口语化的中文回答对方的问题，避免重复，不编造信息。" }
        };
        for (var i = 0; i < invocation.Input.Count; i++)
            messages.Add(new { role = i % 2 == 0 ? "user" : "assistant", content = invocation.Input[i].Text });

        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions")
        {
            Content = JsonContent.Create(new { messages, temperature = 0.0, max_tokens = 160, stream = true })
        };
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));
        var text = new StringBuilder();
        var done = false;
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line[5..].Trim();
            if (data == "[DONE]") { done = true; break; }
            using var json = JsonDocument.Parse(data);
            var choice = json.RootElement.GetProperty("choices")[0];
            if (choice.TryGetProperty("finish_reason", out var reason) && reason.GetString() == "length")
                throw new ProviderPermanentException("Incomplete answer.");
            if (!choice.GetProperty("delta").TryGetProperty("content", out var part)
                || part.GetString() is not { Length: > 0 } delta) continue;
            text.Append(delta);
            if (text.Length > invocation.MaxOutputCharacters)
                throw new ProviderPermanentException("Output limit.");
            yield return new(ProviderChunkKind.TextDelta, delta, null);
        }
        if (!done) throw new ProviderPermanentException("Stream interrupted.");
        yield return new(ProviderChunkKind.FinalStructuredOutput, null,
            JsonSerializer.Serialize(new GatewayStructuredOutput(text.ToString()), GatewayJson.Options));
    }

    public void Dispose() => _http.Dispose();
}
