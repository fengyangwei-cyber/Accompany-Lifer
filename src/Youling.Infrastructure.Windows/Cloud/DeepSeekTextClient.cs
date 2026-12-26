using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Youling.Gateway.Protocol;

namespace Youling.Infrastructure.Windows.Cloud;

public sealed class DeepSeekTextException(string code, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public string Code { get; } = code;
}

/// <summary>
/// 桌面写作与推荐任务使用的非流式 DeepSeek 文本调用。与聊天共用密钥和
/// 次数账本，不要求用户另外安装 CLI 或完成第二套登录。
/// </summary>
public sealed class DeepSeekTextClient : IDisposable
{
    private readonly HttpClient _client;
    private readonly Func<(CloudPreferences Policy, string Key)> _access;
    private readonly CloudUsageLedger _ledger;

    public DeepSeekTextClient(HttpMessageHandler? transport = null,
        Func<(CloudPreferences, string)>? access = null, string? usageFile = null)
    {
        _client = new(transport ?? new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri("https://api.deepseek.com")
        };
        _access = access ?? Load;
        _ledger = new CloudUsageLedger(usageFile ?? CloudPreferences.UsageFile);
    }

    public async Task<string> CompleteAsync(string system, string user, CancellationToken token,
        int maxTokens = 3600, TimeSpan? timeout = null)
    {
        if (string.IsNullOrWhiteSpace(user)) throw new ArgumentException("任务内容为空。", nameof(user));
        if (maxTokens is < 16 or > 8000) throw new ArgumentOutOfRangeException(nameof(maxTokens));
        var (policy, key) = Ready();
        if (_ledger.LimitMessage(DateTime.Now, policy) is { } limit)
            throw new DeepSeekTextException("quota", limit);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/chat/completions")
        {
            Content = JsonContent.Create(new
            {
                model = "deepseek-flash",
                messages = new[]
                {
                    new { role = "system", content = system },
                    new { role = "user", content = user }
                },
                stream = false,
                max_tokens = maxTokens,
                thinking = new { type = "disabled" }
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        try { _ledger.Record(DateTime.Now, policy); }
        catch (InvalidOperationException ex) { throw new DeepSeekTextException("quota", ex.Message, ex); }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout ?? TimeSpan.FromSeconds(110));
        HttpResponseMessage response;
        try
        {
            response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new DeepSeekTextException("timeout", "这次生成等待超时。");
        }
        catch (HttpRequestException ex)
        {
            throw new DeepSeekTextException("network", "云端任务连接中断。", ex);
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw response.StatusCode switch
                {
                    System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden =>
                        new DeepSeekTextException("auth", "密钥无效或没有文本模型权限。"),
                    System.Net.HttpStatusCode.TooManyRequests =>
                        new DeepSeekTextException("busy", "云端正忙。"),
                    _ => new DeepSeekTextException("unavailable", "云端任务暂时不可用。")
                };
            }
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
                using var json = await JsonDocument.ParseAsync(stream, cancellationToken: deadline.Token);
                var root = json.RootElement;
                var text = root.GetProperty("choices")[0].GetProperty("message")
                    .GetProperty("content").GetString()?.Trim() ?? "";
                if (text.Length is 0 or > 60_000)
                    throw new DeepSeekTextException("invalid_result", "云端没有返回可用的完整内容。");
                if (root.TryGetProperty("usage", out var usage) &&
                    usage.TryGetProperty("prompt_tokens", out var input) &&
                    usage.TryGetProperty("completion_tokens", out var output) &&
                    input.TryGetInt64(out var inputTokens) && output.TryGetInt64(out var outputTokens))
                    _ledger.Record(DateTime.Now, policy, inputTokens, outputTokens, reserve: false);
                return text;
            }
            catch (JsonException ex)
            {
                throw new DeepSeekTextException("invalid_result", "无法读取云端结果。", ex);
            }
            catch (KeyNotFoundException ex)
            {
                throw new DeepSeekTextException("invalid_result", "云端结果缺少正文。", ex);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new DeepSeekTextException("timeout", "这次生成等待超时。");
            }
            catch (HttpRequestException ex)
            {
                throw new DeepSeekTextException("network", "云端结果传输中断。", ex);
            }
        }
    }

    private (CloudPreferences Policy, string Key) Ready()
    {
        CloudPreferences policy;
        string key;
        try { (policy, key) = _access(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new DeepSeekTextException("key_store", "无法读取已保存的密钥。", ex);
        }
        if (!policy.Enabled || string.IsNullOrWhiteSpace(key))
            throw new DeepSeekTextException("not_configured", "请先启用并保存云端密钥。");
        return (policy, key);
    }

    private static (CloudPreferences Policy, string Key) Load()
    {
        var policy = CloudPreferences.Load();
        if (!OperatingSystem.IsWindows() || !File.Exists(CloudPreferences.KeyFile))
            return (policy, "");
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(CloudPreferences.KeyFile), null,
            DataProtectionScope.CurrentUser);
        try { return (policy, Encoding.UTF8.GetString(bytes)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public void Dispose() => _client.Dispose();
}
