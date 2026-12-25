using System.IO.Pipes;
using System.Text;
using System.Text.RegularExpressions;
using Youling.Contracts.Capabilities;
using Youling.Infrastructure.Windows.Cloud;
using Youling.Infrastructure.Windows.Audio;
using Youling.Sense.Capabilities;

namespace Youling.Sense.Voice;

public sealed class DictationServer(CapabilityLeaseCoordinator leases, IAudioProcessingPipeline pipeline,
    LocalVoiceGate gate, string pipeName, Func<ReadOnlyMemory<byte>, string>? recognize = null,
    VoiceGateRuntime? runtime = null,
    Func<ReadOnlyMemory<byte>, CancellationToken, Task<string>>? recognizeAsync = null)
{
    public async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
            try
            {
                await pipe.WaitForConnectionAsync(token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(55));
                await RunOnceAsync(pipe, timeout.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException
                or InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException
                or PlatformNotSupportedException)
            {
                // 不记音频、转写或设备信息。断开后客户端回到文字输入。
            }
        }
    }

    private async Task RunOnceAsync(Stream pipe, CancellationToken token)
    {
        var command = new byte[1];
        if (await pipe.ReadAsync(command, token) != 1 || command[0] is not (1 or 3)) return;
        string? keyword = null;
        if (command[0] == 3)
        {
            await pipe.ReadExactlyAsync(command, token);
            if (command[0] is < 2 or > 60) return;
            byte[] word = new byte[command[0]];
            await pipe.ReadExactlyAsync(word, token);
            keyword = Encoding.UTF8.GetString(word);
            if (keyword.Length is < 2 or > 16 || !keyword.All(char.IsLetterOrDigit)) return;
        }
        var buffer = new byte[48000 * 2 * 10];
        var length = 0;
        var accepting = true;
        var started = false;
        var quietFrames = 0;
        var utteranceEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Detect(object? sender, VoiceGateDecision frame)
        {
            if (frame.UtteranceStarted) started = true;
            // 语音门的短静音用于打断，听写给说话者留 900 毫秒换气。
            quietFrames = frame.SpeechDetected ? 0 : quietFrames + 1;
            if (started && quietFrames >= 90) utteranceEnded.TrySetResult();
        }
        void Receive(object? sender, ProcessedAudioFrameEventArgs frame)
        {
            lock (buffer)
            {
                if (!accepting) return;
                foreach (var sample in frame.Samples.Span)
                {
                    if (length >= buffer.Length) break;
                    var pcm = (short)(Math.Clamp(sample, -1f, 1f) * short.MaxValue);
                    buffer[length++] = (byte)pcm;
                    buffer[length++] = (byte)(pcm >> 8);
                }
            }
        }

        try
        {
            var now = DateTimeOffset.UtcNow;
            var lease = new SensorLease(Guid.NewGuid(), CapabilityKind.Microphone, now, now.AddSeconds(4), "single-dictation");
            var grant = await leases.HandleAsync(new CapabilityLeaseGrant(1, Guid.NewGuid(), now, lease), token);
            if (grant.Result != CapabilityLeaseResult.Accepted) return;
            var activation = gate.OpenPushToTalk();
            if (runtime != null) runtime.DecisionAvailable += Detect;
            pipeline.FrameProcessed += Receive;
            try
            {
                await pipe.WriteAsync("ready\n"u8.ToArray(), token);
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
                var end = pipe.ReadAsync(command, stop.Token).AsTask();
                for (var i = 0; i < 5; i++)
                {
                    var completed = await Task.WhenAny(end, utteranceEnded.Task, Task.Delay(2000, token));
                    if (completed == end)
                    {
                        if (await end != 1 || command[0] != 2) return;
                        break;
                    }
                    token.ThrowIfCancellationRequested();
                    if (i == 4 || completed == utteranceEnded.Task)
                    {
                        stop.Cancel();
                        try { await end; } catch (OperationCanceledException) { }
                        break;
                    }
                    now = DateTimeOffset.UtcNow;
                    var renewal = await leases.HandleAsync(new CapabilityLeaseRenewal(1, Guid.NewGuid(), now,
                        lease.LeaseId, lease.Capability, now.AddSeconds(4)), token);
                    if (renewal.Result != CapabilityLeaseResult.Accepted) return;
                }
            }
            finally
            {
                lock (buffer) accepting = false;
                pipeline.FrameProcessed -= Receive;
                if (runtime != null) runtime.DecisionAvailable -= Detect;
                activation.Dispose();
                var revoke = await leases.HandleAsync(new CapabilityLeaseRevoke(1, Guid.NewGuid(), DateTimeOffset.UtcNow,
                    lease.LeaseId, lease.Capability, "dictation-ended"), CancellationToken.None);
                if (revoke.Result != CapabilityLeaseResult.Revoked) throw new IOException();
            }

            if (leases.IsEmergencyStopped) return;
            var audio = buffer.AsMemory(0, length);
            var text = "";
            if (length >= 9_600)
            {
                try
                {
                    var transcript = recognize != null
                        ? recognize(audio)
                        : recognizeAsync != null
                            ? await recognizeAsync(audio, token)
                            : throw new DeepSeekSpeechException("not_configured", "云端语音尚未配置。");
                    text = keyword == null ? transcript : MatchKeyword(transcript, keyword);
                }
                catch (DeepSeekSpeechException ex)
                {
                    await pipe.WriteAsync(Encoding.UTF8.GetBytes("err " + ex.Code + "\n"), token);
                    return;
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    await pipe.WriteAsync("err timeout\n"u8.ToArray(), token);
                    return;
                }
            }
            text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (text.Length > 500 || leases.IsEmergencyStopped) return;
            await pipe.WriteAsync(Encoding.UTF8.GetBytes("ok " + text + "\n"), token);
        }
        finally { Array.Clear(buffer); }
    }

    public static string MatchKeyword(string transcript, string keyword)
    {
        var compact = Regex.Replace(transcript, @"[^\p{L}\p{N}]", "").Replace(" ", "");
        var expected = Regex.Replace(keyword, @"[^\p{L}\p{N}]", "").Replace(" ", "");
        if (compact.Contains(expected, StringComparison.OrdinalIgnoreCase)) return keyword;
        // “绒”在短唤醒词里常被转写成同音字；只对默认名字做收窄的同音纠正。
        if (expected == "你好小绒" && new[] { "你好小荣", "你好小容", "你好小蓉", "你好小融", "你好小榕", "你好小龙" }
                .Any(alias => compact.Contains(alias, StringComparison.Ordinal)))
            return keyword;
        return "";
    }
}
