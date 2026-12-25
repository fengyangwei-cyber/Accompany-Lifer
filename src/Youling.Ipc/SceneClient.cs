using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using Youling.Contracts.Sensing;

namespace Youling.Infrastructure.Windows.Ipc;

public sealed record SceneSample(SceneKind Scene, bool Blocked, bool Busy, byte[]? Preview = null);

public static class SceneClient
{
    public static string? Pipe => DictationClient.Pipe is { } pipe ? pipe + ".scene" : null;

    public static async Task<SceneSample> ReadAsync(bool preview, CancellationToken token)
    {
        var name = Pipe ?? throw new IOException();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        stop.CancelAfter(6000);
        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        await pipe.ConnectAsync(1000, stop.Token);
        await pipe.WriteAsync(new byte[] { preview ? (byte)2 : (byte)1 }, stop.Token);
        byte[] size = new byte[4];
        await pipe.ReadExactlyAsync(size, stop.Token);
        var length = BitConverter.ToInt32(size);
        if (length < 1 || length > (preview ? 720000 : 512)) throw new InvalidDataException();
        var bytes = new byte[length];
        try
        {
            await pipe.ReadExactlyAsync(bytes, stop.Token);
            return JsonSerializer.Deserialize<SceneSample>(bytes) ?? throw new InvalidDataException();
        }
        finally { Array.Clear(bytes); }
    }
}
