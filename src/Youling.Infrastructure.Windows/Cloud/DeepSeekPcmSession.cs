using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace Youling.Infrastructure.Windows.Cloud;

/// <summary>
/// DeepSeek 流式 TTS 会话。文字增量可连续送入，服务端返回 24 kHz、16 位单声道 PCM。
/// </summary>
public sealed class DeepSeekPcmSession : IAsyncDisposable
{
    private readonly ClientWebSocket _socket;
    private readonly Channel<string> _outgoing = Channel.CreateUnbounded<string>();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _sender;
    private int _disposed;

    internal DeepSeekPcmSession(ClientWebSocket socket)
    {
        _socket = socket;
        _sender = SendLoopAsync(_stop.Token);
    }

    public void EnqueueText(string delta)
    {
        if (!string.IsNullOrEmpty(delta)) _outgoing.Writer.TryWrite(delta);
    }

    public void CompleteText() => _outgoing.Writer.TryComplete();

    public async Task<byte[]?> ReceivePcmAsync(CancellationToken token)
    {
        var buffer = new byte[32 * 1024];
        var text = new StringBuilder();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _stop.Token);
        while (!linked.IsCancellationRequested)
        {
            var result = await _socket.ReceiveAsync(buffer, linked.Token);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new DeepSeekSpeechException("stream_error", "流式语音提前关闭。");
            }
            if (result.MessageType == WebSocketMessageType.Binary)
            {
                if (result.Count == 0) continue;
                return buffer.AsSpan(0, result.Count).ToArray();
            }
            if (result.MessageType != WebSocketMessageType.Text) continue;
            text.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            if (!result.EndOfMessage) continue;
            var json = text.ToString();
            text.Clear();
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("event", out var eventName) ||
                eventName.GetString() != "finish") continue;
            var code = document.RootElement.TryGetProperty("code", out var status)
                ? status.GetString() : "unknown";
            if (code == "success") { await _sender.WaitAsync(token); return null; }
            throw new DeepSeekSpeechException("stream_error", "DeepSeek 流式语音中断，请稍后重试。");
        }
        linked.Token.ThrowIfCancellationRequested();
        return null;
    }

    private async Task SendLoopAsync(CancellationToken token)
    {
        try
        {
            await foreach (var delta in _outgoing.Reader.ReadAllAsync(token))
            {
                var payload = JsonSerializer.SerializeToUtf8Bytes(new { @event = "text", text = delta });
                await _socket.SendAsync(payload, WebSocketMessageType.Text, true, token);
            }
            var finish = """{"event":"finish_text"}"""u8.ToArray();
            await _socket.SendAsync(finish, WebSocketMessageType.Text, true, token);
        }
        catch
        {
            _stop.Cancel();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _outgoing.Writer.TryComplete();
        _stop.Cancel();
        try { _socket.Abort(); } catch (ObjectDisposedException) { }
        try { await _sender; } catch (Exception ex) when (ex is OperationCanceledException
            or WebSocketException or ObjectDisposedException) { }
        _socket.Dispose();
        _stop.Dispose();
    }
}
