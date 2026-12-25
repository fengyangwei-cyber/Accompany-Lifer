using Youling.Contracts.Capabilities;
using Youling.Infrastructure.Windows.Screen;
using Youling.Sense.Capabilities;

namespace Youling.Sense.Screen;

public sealed record GraphicsCaptureSmokeResult(
    WindowsGraphicsCaptureStatus Status,
    int Width,
    int Height,
    bool LeaseRevoked,
    int RemainingActiveLeases,
    string? BlockReason);

public static class GraphicsCaptureSmokeRunner
{
    public static async ValueTask<GraphicsCaptureSmokeResult> RunAsync(
        CapabilityLeaseCoordinator coordinator,
        WindowsGraphicsCaptureGate gate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(gate);
        var now = DateTimeOffset.UtcNow;
        var lease = new SensorLease(
            Guid.NewGuid(),
            CapabilityKind.ScreenUnderstanding,
            now,
            now.AddSeconds(5),
            "b2-controlled-single-frame-smoke");
        var grant = await coordinator.HandleAsync(
            new CapabilityLeaseGrant(
                CapabilityProtocol.CurrentVersion,
                Guid.NewGuid(),
                now,
                lease),
            cancellationToken).ConfigureAwait(false);
        if (grant.Result != CapabilityLeaseResult.Accepted)
        {
            throw new InvalidOperationException(
                $"Could not start WGC smoke: {grant.Result}.");
        }

        try
        {
            var authorization = await gate
                .AuthorizeForegroundAsync(cancellationToken)
                .ConfigureAwait(false);
            WindowsGraphicsCaptureResult capture;
            if (!authorization.IsAllowed)
            {
                capture = new(
                    WindowsGraphicsCaptureStatus.ProtectedOrBlack,
                    Frame: null,
                    ErrorCode: "policy_blocked");
            }
            else
            {
                capture = await WindowsGraphicsCaptureFrameGrabber.CaptureAsync(
                        authorization.WindowHandle,
                        new WindowsGraphicsCaptureLimits(
                            MaximumDimension: 4096,
                            MaximumFrameBytes: 32L * 1024 * 1024),
                        frameTimeout: TimeSpan.FromSeconds(2),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var width = capture.Frame?.Width ?? 0;
            var height = capture.Frame?.Height ?? 0;
            capture.Frame?.Dispose();
            var revoke = await coordinator.HandleAsync(
                new CapabilityLeaseRevoke(
                    CapabilityProtocol.CurrentVersion,
                    Guid.NewGuid(),
                    DateTimeOffset.UtcNow,
                    lease.LeaseId,
                    lease.Capability,
                    "b2-controlled-wgc-smoke-complete"),
                CancellationToken.None).ConfigureAwait(false);
            if (revoke.Result != CapabilityLeaseResult.Revoked)
            {
                throw new InvalidOperationException(
                    $"Could not stop WGC smoke: {revoke.Result}.");
            }

            return new(
                capture.Status,
                width,
                height,
                LeaseRevoked: true,
                coordinator.ActiveLeaseCount,
                authorization.IsAllowed ? null : authorization.SensitivityReason.ToString());
        }
        finally
        {
            await coordinator.HandleAsync(
                new CapabilityLeaseRevoke(
                    CapabilityProtocol.CurrentVersion,
                    Guid.NewGuid(),
                    DateTimeOffset.UtcNow,
                    lease.LeaseId,
                    lease.Capability,
                    "b2-controlled-wgc-smoke-cleanup"),
                CancellationToken.None).ConfigureAwait(false);
        }
    }
}
