using System.IO.Pipes;
using System.Text;
using System.Text.RegularExpressions;
using Youling.Contracts.Capabilities;
using Youling.Infrastructure.Windows.Cloud;
using Youling.Infrastructure.Windows.Audio;
using Youling.Infrastructure.Windows.Ipc;
using Youling.Sense.Capabilities;

namespace Youling.Sense.Voice;

public sealed class DictationServer(CapabilityLeaseCoordinator leases, IAudioProcessingPipeline pipeline,
    LocalVoiceGate gate, string pipeName, Func<ReadOnlyMemory<byte>, string>? recognize = null,
    Func<ReadOnlyMemory<byte>, CancellationToken, Task<string>>? recognizeAsync = null,
    Func<ReadOnlyMemory<byte>, CancellationToken, Task<string>>? recognizePartialAsync = null,
    TimeSpan? partialInitialDelay = null, TimeSpan? partialInterval = null,
    Func<byte[], int, bool>? offlineMatch = null)
{
    public async Task RunAsync(CancellationToken token)
    {
        var recognizer = new Lazy<OfflineWakeRecognizer>();
        try { await ServeAsync(recognizer, token); }
        finally { if (recognizer.IsValueCreated) recognizer.Value.Dispose(); }
    }

    private async Task ServeAsync(Lazy<OfflineWakeRecognizer> recognizer, CancellationToken token)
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
                await RunOnceAsync(pipe, recognizer, timeout.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException
                or InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException
                or PlatformNotSupportedException)
            {
                // 不记音频、转写或设备信息。断开后客户端回到文字输入。
            }
        }
    }

    private async Task RunOnceAsync(Stream pipe, Lazy<OfflineWakeRecognizer> recognizer, CancellationToken token)
    {
        var command = new byte[1];
        if (await pipe.ReadAsync(command, token) != 1 || command[0] is not (1 or 4)) return;
        var standby = command[0] == 4;
        Func<byte[], int, bool>? detect = null;
        if (standby)
        {
            try { detect = offlineMatch ?? recognizer.Value.Matches; }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or
                System.Runtime.InteropServices.COMException or NotSupportedException or IOException)
            {
                await pipe.WriteAsync("err offline_unavailable\n"u8.ToArray(), token);
                return;
            }
        }
        var buffer = new byte[48000 * 2 * 10];
        var length = 0;
        var accepting = true;
        var overlong = false;
        var capture = new DictationCapturePolicy();
        var utteranceEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Receive(object? sender, ProcessedAudioFrameEventArgs frame)
        {
            lock (buffer)
            {
                if (!accepting) return;
                capture.Observe(frame.Samples.Span);
                // 安静待命时保留约 250ms 前音，避免每 3.5 秒重开麦克风截断首字。
                if (standby && !capture.SpeechStarted && length >= 48_000)
                {
                    Buffer.BlockCopy(buffer, length - 24_000, buffer, 0, 24_000);
                    Array.Clear(buffer, 24_000, length - 24_000);
                    length = 24_000;
                }
                foreach (var sample in frame.Samples.Span)
                {
                    if (length >= buffer.Length) break;
                    var pcm = (short)(Math.Clamp(sample, -1f, 1f) * short.MaxValue);
                    buffer[length++] = (byte)pcm;
                    buffer[length++] = (byte)(pcm >> 8);
                }
                overlong = standby && length >= 48000 * 2 * 5;
                if (capture.SpeechEnded || overlong || (!standby && capture.InitialSilenceExpired))
                    utteranceEnded.TrySetResult();
            }
        }
        CancellationTokenSource? partialStop = null;
        var partialTask = Task.CompletedTask;
        async Task EmitPartialsAsync(CancellationToken partialToken)
        {
            var next = Environment.TickCount64 + Math.Max(20, (partialInitialDelay ?? TimeSpan.FromMilliseconds(550)).TotalMilliseconds);
            var interval = Math.Max(30, (partialInterval ?? TimeSpan.FromMilliseconds(650)).TotalMilliseconds);
            var previous = "";
            while (!partialToken.IsCancellationRequested)
            {
                await Task.Delay(45, partialToken);
                if (Environment.TickCount64 < next) continue;
                byte[]? snapshot = null;
                lock (buffer)
                {
                    if (accepting && capture.HasUsableSpeech && length >= 19_200)
                    {
                        snapshot = new byte[length];
                        Buffer.BlockCopy(buffer, 0, snapshot, 0, length);
                    }
                }
                if (snapshot == null) continue;
                try
                {
                    var text = await recognizePartialAsync!(snapshot, partialToken);
                    text = (text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
                    if (text.Length > 0 && text.Length <= 500 && text != previous)
                    {
                        previous = text;
                        await pipe.WriteAsync(Encoding.UTF8.GetBytes("partial " + text + "\n"), partialToken);
                    }
                    next = Environment.TickCount64 + interval;
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex) when (ex is DeepSeekSpeechException or IOException or InvalidOperationException)
                {
                    // Partial captions are best-effort. The authoritative full
                    // pass below still reports quota/auth/network errors normally.
                    return;
                }
                finally { Array.Clear(snapshot); }
            }
        }

        try
        {
            var now = DateTimeOffset.UtcNow;
            var lease = new SensorLease(Guid.NewGuid(), CapabilityKind.Microphone, now, now.AddSeconds(4),
                standby ? "offline-wake" : "single-dictation");
            var grant = await leases.HandleAsync(new CapabilityLeaseGrant(1, Guid.NewGuid(), now, lease), token);
            if (grant.Result != CapabilityLeaseResult.Accepted) return;
            var activation = gate.OpenPushToTalk();
            pipeline.FrameProcessed += Receive;
            try
            {
                await pipe.WriteAsync("ready\n"u8.ToArray(), token);
                if (!standby && recognizePartialAsync != null)
                {
                    partialStop = CancellationTokenSource.CreateLinkedTokenSource(token);
                    partialTask = EmitPartialsAsync(partialStop.Token);
                }
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
                var end = pipe.ReadAsync(command, stop.Token).AsTask();
                var periods = standby ? 20 : 5;
                for (var i = 0; i < periods; i++)
                {
                    var completed = await Task.WhenAny(end, utteranceEnded.Task, Task.Delay(2000, token));
                    if (completed == end)
                    {
                        if (await end != 1 || command[0] != 2) return;
                        break;
                    }
                    token.ThrowIfCancellationRequested();
                    if (i == periods - 1 || completed == utteranceEnded.Task)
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
                activation.Dispose();
                if (partialStop != null)
                {
                    partialStop.Cancel();
                    try { await partialTask; }
                    catch (OperationCanceledException) { }
                    partialStop.Dispose();
                }
                var revoke = await leases.HandleAsync(new CapabilityLeaseRevoke(1, Guid.NewGuid(), DateTimeOffset.UtcNow,
                    lease.LeaseId, lease.Capability, "dictation-ended"), CancellationToken.None);
                if (revoke.Result != CapabilityLeaseResult.Revoked) throw new IOException();
            }

            if (leases.IsEmergencyStopped) return;
            bool usableSpeech;
            lock (buffer) usableSpeech = capture.HasUsableSpeech;
            var audio = buffer.AsMemory(0, length);
            var text = "";
            if (standby)
            {
                if (usableSpeech && !overlong && detect!(buffer, length)) text = DictationClient.OfflinePhrase;
            }
            else if (length >= 9_600 && (usableSpeech || recognize != null))
            {
                try
                {
                    var transcript = recognize != null
                        ? recognize(audio)
                        : recognizeAsync != null
                            ? await recognizeAsync(audio, token)
                            : throw new DeepSeekSpeechException("not_configured", "云端语音尚未配置。");
                    text = transcript;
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
