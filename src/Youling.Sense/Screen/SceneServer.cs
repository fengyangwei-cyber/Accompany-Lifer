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
                deadline.CancelAfter(18000);
                var request = new byte[1];
                if (await pipe.ReadAsync(request, deadline.Token) != 1 || request[0] is not (1 or 2 or 3)) continue;
                long target = 0;
                if (request[0] == 3)
                {
                    var id = new byte[8];
                    await pipe.ReadExactlyAsync(id, deadline.Token);
                    target = BitConverter.ToInt64(id);
                    if (target == 0) continue;
                }
                var sample = await SampleAsync(request[0] != 1, target, deadline.Token);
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

    private async Task<SceneSample> SampleAsync(bool preview, long target, CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow;
        var lease = new SensorLease(Guid.NewGuid(), CapabilityKind.ScreenUnderstanding, now, now.AddSeconds(5),
            preview ? "user-preview" : "scene-hints");
        var grant = await leases.HandleAsync(new CapabilityLeaseGrant(1, Guid.NewGuid(), now, lease), token);
        if (grant.Result != CapabilityLeaseResult.Accepted) return Problem(SceneReadIssue.Permission);
        SceneSample result = Problem(SceneReadIssue.Unavailable);
        CapabilityLeaseAcknowledgement revoked;
        try
        {
            if (preview)
            {
                var authorization = await gate.AuthorizeForegroundAsync(token);
                if (!authorization.IsAllowed)
                    return Problem(IssueForAuthorization(authorization.SensitivityReason));
                if ((target != 0 && target != authorization.WindowHandle)
                    || !leases.GetSnapshot(lease.Capability).IsEnabled)
                    return Problem(SceneReadIssue.WindowChanged);
                var capture = await CaptureWithRetryAsync(authorization.WindowHandle, token);
                using var frame = capture.Frame;
                if (capture.Status != WindowsGraphicsCaptureStatus.Captured || frame == null)
                    return Problem(IssueForCapture(capture.Status));
                var encoded = Encode(frame);
                if (encoded == null) return Problem(SceneReadIssue.EncodeFailed);
                var check = await gate.AuthorizeForegroundAsync(token);
                if (!check.IsAllowed)
                {
                    Array.Clear(encoded);
                    return Problem(IssueForAuthorization(check.SensitivityReason));
                }
                if (authorization.WindowHandle != check.WindowHandle)
                {
                    Array.Clear(encoded);
                    return Problem(SceneReadIssue.WindowChanged);
                }
                result = new(SceneKind.Unknown, false, false, encoded, authorization.WindowHandle);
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
        return Problem(SceneReadIssue.Permission);
    }

    private static SceneSample Problem(SceneReadIssue issue) =>
        new(SceneKind.Unknown, true, true, Issue: issue);

    private static async ValueTask<WindowsGraphicsCaptureResult> CaptureWithRetryAsync(
        nint windowHandle,
        CancellationToken token)
    {
        WindowsGraphicsCaptureResult capture = default!;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            capture = await WindowsGraphicsCaptureFrameGrabber.CaptureAsync(
                windowHandle,
                new WindowsGraphicsCaptureLimits(),
                TimeSpan.FromSeconds(3),
                token);
            if (capture.Status is not (
                    WindowsGraphicsCaptureStatus.Failed
                    or WindowsGraphicsCaptureStatus.DeviceLost
                    or WindowsGraphicsCaptureStatus.TimedOut))
                return capture;
            capture.Frame?.Dispose();
            if (attempt < 2) await Task.Delay(120 * (attempt + 1), token);
        }
        return capture;
    }

    private static SceneReadIssue IssueForAuthorization(WindowSensitivityReason reason) => reason switch
    {
        WindowSensitivityReason.PasswordField
            or WindowSensitivityReason.PasswordManager
            or WindowSensitivityReason.PaymentOrBanking
            or WindowSensitivityReason.MeetingOrScreenSharing
            or WindowSensitivityReason.SensitiveTitleMarker => SceneReadIssue.ProtectedContent,
        WindowSensitivityReason.UiAutomationUnavailable => SceneReadIssue.VerificationUnavailable,
        WindowSensitivityReason.PetSelf
            or WindowSensitivityReason.UserBlacklist
            or WindowSensitivityReason.BlockedApplication
            or WindowSensitivityReason.BlockedWindowClass
            or WindowSensitivityReason.RemoteSession => SceneReadIssue.PolicyBlocked,
        _ => SceneReadIssue.Unavailable
    };

    private static SceneReadIssue IssueForCapture(WindowsGraphicsCaptureStatus status) => status switch
    {
        WindowsGraphicsCaptureStatus.FrameTooLarge => SceneReadIssue.FrameTooLarge,
        WindowsGraphicsCaptureStatus.ProtectedOrBlack => SceneReadIssue.ProtectedContent,
        WindowsGraphicsCaptureStatus.AccessDenied => SceneReadIssue.AccessDenied,
        WindowsGraphicsCaptureStatus.TimedOut => SceneReadIssue.Timeout,
        WindowsGraphicsCaptureStatus.Unsupported => SceneReadIssue.Unsupported,
        WindowsGraphicsCaptureStatus.WindowUnavailable => SceneReadIssue.WindowChanged,
        WindowsGraphicsCaptureStatus.Captured => SceneReadIssue.Unavailable,
        _ => SceneReadIssue.CaptureFailed
    };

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
