using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Youling.Gateway.Protocol;

namespace Youling.Infrastructure.Windows.Cloud;

public sealed class DeepSeekSpeechException(string code, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public string Code { get; } = code;
}

/// <summary>
/// DeepSeek 正式语音工具：同一 API Key、同一用量账本。
/// 仅上传用户已授权的一小段音频或待朗读文字，不在本机运行识别/合成模型。
/// </summary>
public sealed class DeepSeekSpeechClient : IDisposable
{
    private const string ApiRoot = "https://api.deepseek.com";
    private readonly HttpClient _client;
    private readonly Func<(CloudPreferences Policy, string Key)> _access;
    private readonly CloudUsageLedger _ledger;
    private readonly Func<ClientWebSocket> _webSocketFactory;

    public DeepSeekSpeechClient(HttpMessageHandler? transport = null,
        Func<(CloudPreferences, string)>? access = null, string? usageFile = null,
        Func<ClientWebSocket>? webSocketFactory = null)
    {
        _client = new(transport ?? new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(ApiRoot)
        };
        _access = access ?? Load;
        _ledger = new(usageFile ?? CloudPreferences.UsageFile);
        _webSocketFactory = webSocketFactory ?? (() => new ClientWebSocket());
    }

    public bool IsConfigured
    {
        get
        {
            try { _ = Ready(); return true; }
            catch (DeepSeekSpeechException) { return false; }
        }
    }

    public Task<string> RecognizeAsync(ReadOnlyMemory<byte> pcm48k, CancellationToken token) =>
        RecognizeAsync(pcm48k, token, reserveUsage: true);

    public async Task<string> RecognizeAsync(ReadOnlyMemory<byte> pcm48k, CancellationToken token, bool reserveUsage)
    {
        if (pcm48k.Length < 9_600 || pcm48k.Length > 16_000_000 || pcm48k.Length % 2 != 0)
            return "";
        using var wav = WrapWave(pcm48k.Span);
        return await RecognizeWaveAsync(wav.ToArray(), token, reserveUsage);
    }

    public Task<string> RecognizeWaveAsync(ReadOnlyMemory<byte> wave, CancellationToken token) =>
        RecognizeWaveAsync(wave, token, reserveUsage: true);

    public async Task<string> RecognizeWaveAsync(ReadOnlyMemory<byte> wave, CancellationToken token, bool reserveUsage)
    {
        var (policy, key) = Ready();
        var bytes = wave.ToArray();
        if (bytes.Length is < 44 or > 8 * 1024 * 1024 || bytes[0] != 'R' || bytes[1] != 'I' ||
            bytes[2] != 'F' || bytes[3] != 'F' || bytes[8] != 'W' || bytes[9] != 'A' ||
            bytes[10] != 'V' || bytes[11] != 'E')
            throw new DeepSeekSpeechException("bad_request", "录音不是有效的 WAV 文件。");
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await RecognizeRequestAsync(bytes, policy, key, token, reserveUsage);
            }
            catch (DeepSeekSpeechException ex) when (attempt == 0 &&
                ex.Code is "network" or "busy" or "unavailable")
            {
                // 连接被重置或服务暂时过载时，一句短语音重送一次即可恢复。
                // 鉴权、额度、超时和内容错误都不重试，避免等待或重复计费。
                await Task.Delay(320, token);
            }
        }
    }

    private async Task<string> RecognizeRequestAsync(byte[] bytes, CloudPreferences policy, string key,
        CancellationToken token, bool reserveUsage)
    {
        using var form = new MultipartFormDataContent();
        using var audio = new ByteArrayContent(bytes);
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audio, "file", "dictation.wav");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/tools/asr") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await SendAsync(request, policy, TimeSpan.FromSeconds(35), token, reserveUsage);
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            var text = document.RootElement.GetProperty("text").GetString()?.Trim() ?? "";
            if (text.Length > 500) throw new DeepSeekSpeechException("invalid_result", "识别结果过长。");
            return text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        }
        catch (JsonException ex)
        {
            throw new DeepSeekSpeechException("invalid_result", "DeepSeek 返回了无法读取的识别结果。", ex);
        }
        catch (KeyNotFoundException ex)
        {
            throw new DeepSeekSpeechException("invalid_result", "DeepSeek 返回缺少转写文字。", ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new DeepSeekSpeechException("network", "DeepSeek 识别连接中断，请检查网络后重试。", ex);
        }
    }

    public async Task SynthesizeAsync(string text, string voiceId, Stream output, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("没有可朗读的文字。", nameof(text));
        if (voiceId is not ("stella" or "tide")) throw new ArgumentException("不支持的 DeepSeek 音色。", nameof(voiceId));
        var (policy, key) = Ready();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/tools/tts")
        {
            Content = JsonContent.Create(new { text = text.Trim(), voice_id = voiceId, format = "wav", filter_markdown = true })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await SendAsync(request, policy, TimeSpan.FromSeconds(45), token);
        using var audio = new MemoryStream();
        try
        {
            await using var source = await response.Content.ReadAsStreamAsync(token);
            await source.CopyToAsync(audio, token);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new DeepSeekSpeechException("network", "DeepSeek 语音传输中断，请检查网络后重试。", ex);
        }
        var bytes = audio.ToArray();
        if (!ValidateAndNormalizeWave(bytes, response.Content.Headers.ContentLength))
            throw new DeepSeekSpeechException("incomplete_audio", "DeepSeek 语音在播放前中断，请重试。");
        await output.WriteAsync(bytes, token);
    }

    public async Task<DeepSeekPcmSession> OpenPcmStreamAsync(string voiceId, CancellationToken token)
    {
        if (voiceId is not ("stella" or "tide"))
            throw new ArgumentException("不支持的 DeepSeek 音色。", nameof(voiceId));
        var (policy, key) = Ready();
        var socket = _webSocketFactory();
        socket.Options.SetRequestHeader("Authorization", "Bearer " + key);
        try { _ledger.Record(DateTime.Now, policy); }
        catch (InvalidOperationException ex)
        {
            socket.Dispose();
            throw new DeepSeekSpeechException("quota", ex.Message, ex);
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            await socket.ConnectAsync(new Uri(
                $"wss://api.deepseek.com/v1/tools/tts?voice_id={voiceId}&format=pcm&filter_markdown=true"),
                deadline.Token);
            return new DeepSeekPcmSession(socket);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            socket.Dispose();
            throw new DeepSeekSpeechException("timeout", "连接 DeepSeek 流式语音超时。");
        }
        catch (WebSocketException ex)
        {
            socket.Dispose();
            throw new DeepSeekSpeechException("network", "无法连接 DeepSeek 流式语音。", ex);
        }
    }

    public static MemoryStream WrapWave(ReadOnlySpan<byte> pcm)
    {
        var output = new MemoryStream(44 + pcm.Length);
        Span<byte> header = stackalloc byte[44];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], 36 + pcm.Length);
        "WAVEfmt "u8.CopyTo(header[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(header[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(header[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], 48_000);
        BinaryPrimitives.WriteInt32LittleEndian(header[28..], 96_000);
        BinaryPrimitives.WriteInt16LittleEndian(header[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(header[34..], 16);
        "data"u8.CopyTo(header[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[40..], pcm.Length);
        output.Write(header);
        output.Write(pcm);
        output.Position = 0;
        return output;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CloudPreferences policy,
        TimeSpan timeout, CancellationToken token, bool reserveUsage = true)
    {
        token.ThrowIfCancellationRequested();
        try { _ledger.Record(DateTime.Now, policy, reserve: reserveUsage); }
        catch (InvalidOperationException ex) { throw new DeepSeekSpeechException("quota", ex.Message, ex); }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        HttpResponseMessage response;
        try
        {
            response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new DeepSeekSpeechException("timeout", "DeepSeek 语音响应超时，请重试。");
        }
        catch (HttpRequestException ex)
        {
            throw new DeepSeekSpeechException("network", "无法连接 DeepSeek 语音服务，请检查网络。", ex);
        }
        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        response.Dispose();
        throw status switch
        {
            System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden =>
                new DeepSeekSpeechException("auth", "DeepSeek 密钥无效或没有语音接口权限。"),
            System.Net.HttpStatusCode.TooManyRequests =>
                new DeepSeekSpeechException("busy", "DeepSeek 语音请求过多，请稍后重试。"),
            System.Net.HttpStatusCode.BadRequest =>
                new DeepSeekSpeechException("bad_request", "DeepSeek 无法处理这段语音或文字。"),
            (System.Net.HttpStatusCode)413 =>
                new DeepSeekSpeechException("too_large", "录音超过 DeepSeek 的长度上限。"),
            _ => new DeepSeekSpeechException("unavailable", "DeepSeek 语音服务暂时不可用，请稍后重试。")
        };
    }

    private static bool ValidateAndNormalizeWave(byte[] bytes, long? declaredLength)
    {
        if (bytes.Length < 44 || declaredLength is long declared && bytes.Length != declared) return false;
        if (bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F' ||
            bytes[8] != 'W' || bytes[9] != 'A' || bytes[10] != 'V' || bytes[11] != 'E') return false;
        var riffSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4, 4));
        if (riffSize != uint.MaxValue && riffSize + 8L != bytes.Length) return false;
        var offset = 12;
        var dataOffset = -1;
        var dataSize = 0u;
        while (offset + 8 <= bytes.Length)
        {
            var size = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset + 4, 4));
            if (bytes[offset] == 'd' && bytes[offset + 1] == 'a' && bytes[offset + 2] == 't' && bytes[offset + 3] == 'a')
            {
                dataOffset = offset;
                dataSize = size;
                break;
            }
            if (size == uint.MaxValue || offset + 8L + size > bytes.Length) return false;
            offset += 8 + (int)size;
        }
        if (dataOffset < 0 || dataSize == 0 || dataOffset + 8L > bytes.Length) return false;
        var actualBytes = bytes.Length - dataOffset - 8;
        if (dataSize != uint.MaxValue && dataSize != actualBytes) return false;
        // DeepSeek 的流式 WAV 用 0xFFFFFFFF 表示未知总长度。完整收完后再写入真实长度，
        // 这样 Windows 播放器可以可靠地识别文件结尾。
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, 4), (uint)(bytes.Length - 8));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(dataOffset + 4, 4), (uint)actualBytes);
        return true;
    }

    private (CloudPreferences Policy, string Key) Ready()
    {
        CloudPreferences policy;
        string key;
        try { (policy, key) = _access(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new DeepSeekSpeechException("key_store", "无法读取已保存的 DeepSeek 密钥，请重新保存。", ex);
        }
        if (!policy.Enabled || string.IsNullOrWhiteSpace(key))
            throw new DeepSeekSpeechException("not_configured", "请先启用 DeepSeek 并保存 API Key。");
        if (!policy.AllowSpeech)
            throw new DeepSeekSpeechException("permission", "请先在 DeepSeek 设置中允许使用云端语音。");
        return (policy with { AllowSpeech = true }, key);
    }

    private static (CloudPreferences, string) Load()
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
