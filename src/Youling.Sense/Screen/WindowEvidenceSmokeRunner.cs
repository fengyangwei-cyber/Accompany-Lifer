using Youling.Contracts.Capabilities;
using Youling.Sense.Capabilities;

namespace Youling.Sense.Screen;

public sealed record WindowEvidenceSmokeResult(
    long Observations,
    bool LeasesRevoked,
    int RemainingActiveLeases);

public static class WindowEvidenceSmokeRunner
{
    public static async ValueTask<WindowEvidenceSmokeResult> RunAsync(
        CapabilityLeaseCoordinator coordinator,
        WindowActivityObservationStore store,
        TimeSpan? duration = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(store);
        var captureDuration = duration ?? TimeSpan.FromSeconds(1);
        if (captureDuration <= TimeSpan.Zero || captureDuration > TimeSpan.FromSeconds(3))
        {
            throw new ArgumentOutOfRangeException(nameof(duration));
        }

        var now = DateTimeOffset.UtcNow;
        var lease = new SensorLease(
            Guid.NewGuid(),
            CapabilityKind.ScreenUnderstanding,
            now,
            now.AddSeconds(4),
            "b2-controlled-window-metadata-smoke");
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
                $"Could not start window evidence metadata: {grant.Result}.");
        }

        try
        {
            var before = store.PublishedCount;
            await Task.Delay(captureDuration, cancellationToken).ConfigureAwait(false);
            var observations = Math.Max(0, store.PublishedCount - before);
            var revoke = await coordinator.HandleAsync(
                new CapabilityLeaseRevoke(
                    CapabilityProtocol.CurrentVersion,
                    Guid.NewGuid(),
                    DateTimeOffset.UtcNow,
                    lease.LeaseId,
                    lease.Capability,
                    "b2-controlled-smoke-complete"),
                CancellationToken.None).ConfigureAwait(false);
            if (revoke.Result != CapabilityLeaseResult.Revoked)
            {
                throw new InvalidOperationException(
                    $"Could not stop window evidence metadata: {revoke.Result}.");
            }

            return new(
                observations,
                LeasesRevoked: true,
                coordinator.ActiveLeaseCount);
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
                    "b2-controlled-smoke-cleanup"),
                CancellationToken.None).ConfigureAwait(false);
        }
    }
}
