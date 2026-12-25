using System.IO.Pipes;
using System.Text.Json;
using SkiaSharp;
using Youling.Contracts.Capabilities;
using Youling.Contracts.Sensing;
using Youling.Infrastructure.Windows.Ipc;
using Youling.Infrastructure.Windows.Screen;
using Youling.Sense.Capabilities;
using Youling.Sense.Scene;

namespace Youling.Sense.Screen;

public sealed class SceneServer(CapabilityLeaseCoordinator leases, WindowActivityObservationStore store,
    SceneEvidenceEngine engine, WindowsGraphicsCaptureGate gate, string pipeName)
{
    private static readonly SceneSample Unavailable = new(SceneKind.Unknown, true, true);

    public async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance);
            try
            {
                await pipe.WaitForConnectionAsync(token);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(5000);
                var request = new byte[1];
                if (await pipe.ReadAsync(request, deadline.Token) != 1 || request[0] is not (1 or 2)) continue;
                var sample = await SampleAsync(request[0] == 2, deadline.Token);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(sample);
                try
                {
                    await pipe.WriteAsync(BitConverter.GetBytes(bytes.Length), deadline.Token);
                    await pipe.WriteAsync(bytes, deadline.Token);
                }
                finally
                {
                    Array.Clear(bytes);
                    if (sample.Preview != null) Array.Clear(sample.Preview);
                }
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or OperationCanceledException
                or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                // 单次失败不回传窗口信息。
            }
        }
    }

    private async Task<SceneSample> SampleAsync(bool preview, CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow;
        var lease = new SensorLease(Guid.NewGuid(), CapabilityKind.ScreenUnderstanding, now, now.AddSeconds(5),
            preview ? "user-preview" : "scene-hints");
        var grant = await leases.HandleAsync(new CapabilityLeaseGrant(1, Guid.NewGuid(), now, lease), token);
        if (grant.Result != CapabilityLeaseResult.Accepted) return Unavailable;
        SceneSample result = Unavailable;
        CapabilityLeaseAcknowledgement revoked;
        try
        {
            if (preview)
            {
                var authorization = await gate.AuthorizeForegroundAsync(token);
                if (!authorization.IsAllowed || !leases.GetSnapshot(lease.Capability).IsEnabled) return Unavailable;
                var capture = await WindowsGraphicsCaptureFrameGrabber.CaptureAsync(authorization.WindowHandle,
                    new WindowsGraphicsCaptureLimits(4096, 32L * 1024 * 1024), TimeSpan.FromSeconds(2), token);
                using var frame = capture.Frame;
                if (capture.Status != WindowsGraphicsCaptureStatus.Captured || frame == null) return Unavailable;
                var check = await gate.AuthorizeForegroundAsync(token);
                if (!check.IsAllowed || authorization.WindowHandle != check.WindowHandle) return Unavailable;
                result = new(SceneKind.Unknown, false, false, Encode(frame));
            }
            else
            {
                for (int i = 0; i < 24; i++)
                {
                    await Task.Delay(80, token);
                    if (!store.TryGetLatest(DateTimeOffset.UtcNow, out var observation) ||
                        observation == null || observation.ObservedAt < now) continue;
                    if (observation.CaptureDisposition == WindowCaptureDisposition.Blocked ||
                        observation.SensitivityReason != WindowSensitivityReason.None ||
                        observation.ProcessName.StartsWith("Youling.", StringComparison.OrdinalIgnoreCase)) break;
                    var claim = await engine.EvaluateAsync(new SceneEvidenceContext(observation), DateTimeOffset.UtcNow, token);
                    result = new(claim.Kind, false, observation.IdleDuration < TimeSpan.FromSeconds(2)
                        || observation.InputBurstsPerSecond > 1);
                    break;
                }
            }
        }
        finally
        {
            revoked = await leases.HandleAsync(new CapabilityLeaseRevoke(1, Guid.NewGuid(), DateTimeOffset.UtcNow,
                lease.LeaseId, lease.Capability, "sample-complete"), CancellationToken.None);
        }
        if (revoked.Result == CapabilityLeaseResult.Revoked && !leases.IsEmergencyStopped) return result;
        if (result.Preview != null) Array.Clear(result.Preview);
        return Unavailable;
    }

    private static byte[]? Encode(CapturedScreenFrame frame)
    {
        using var source = new SKBitmap(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        for (var row = 0; row < frame.Height; row++)
            frame.Pixels.Span.Slice(row * frame.RowPitch, frame.Width * 4)
                .CopyTo(source.GetPixelSpan().Slice(row * source.RowBytes, frame.Width * 4));
        var scale = Math.Min(1d, 1400d / Math.Max(frame.Width, frame.Height));
        using var small = source.Resize(new SKImageInfo(Math.Max(1, (int)(frame.Width * scale)),
            Math.Max(1, (int)(frame.Height * scale))), new SKSamplingOptions(SKFilterMode.Linear));
        if (small == null) return null;
        using var data = small.Encode(SKEncodedImageFormat.Jpeg, 80);
        return data is { Size: <= 524288 } ? data.ToArray() : null;
    }
}
