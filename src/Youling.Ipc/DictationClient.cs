using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

namespace Youling.Infrastructure.Windows.Ipc;

public sealed class DictationCloudException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

// 一次连接只能转写一个短句。断开连接表示丢弃，明确结束才返回文本。
public static class DictationClient
{
    public static string? Pipe => Guid.TryParseExact(Environment.GetEnvironmentVariable("YOULING_VOICE_SESSION"),
        "N", out var id) ? CapabilityPipeNames.CreateCurrentUserCapabilityPipe("voice-" + id.ToString("N")) : null;

    public static async Task<string> ListenAsync(string name, Task finish, Action listening, CancellationToken token, string? wakeWord = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(55));
        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        await pipe.ConnectAsync(1000, deadline.Token);
        if (wakeWord == null) await pipe.WriteAsync(new byte[] { 1 }, deadline.Token);
        else
        {
            var keyword = Encoding.UTF8.GetBytes(wakeWord);
            if (keyword.Length is < 2 or > 60) throw new ArgumentException("Invalid wake word.");
            await pipe.WriteAsync(new byte[] { 3, (byte)keyword.Length }, deadline.Token);
            await pipe.WriteAsync(keyword, deadline.Token);
        }
        using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
        if (await reader.ReadLineAsync(deadline.Token) != "ready") throw new IOException();
        listening();
        var response = reader.ReadLineAsync(deadline.Token).AsTask();
        if (await Task.WhenAny(response, finish) == finish && !response.IsCompleted)
            await pipe.WriteAsync(new byte[] { 2 }, deadline.Token);
        var line = await response;
        if (line is not null && line.StartsWith("err ", StringComparison.Ordinal))
            throw new DictationCloudException(line[4..]);
        if (line is null || !line.StartsWith("ok ", StringComparison.Ordinal) || line.Length > 503)
            throw new IOException();
        return line[3..];
    }
}
