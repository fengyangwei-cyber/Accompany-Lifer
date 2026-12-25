using Youling.Contracts.Capabilities;
using Youling.Infrastructure.Windows.UiAutomation;
using Youling.Sense.Capabilities;

namespace Youling.Sense.UiAutomation;

public sealed record UiAutomationProbeSmokeResult(
    UiAutomationProbeResponse Response,
    bool LeaseRevoked,
    int RemainingActiveLeases);

public static class UiAutomationProbeSmokeRunner
{
    public static async ValueTask<UiAutomationProbeSmokeResult> RunAsync(
        CapabilityLeaseCoordinator coordinator,
        IsolatedUiAutomationProbeClient client,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(client);
        var now = DateTimeOffset.UtcNow;
        var lease = new SensorLease(
            Guid.NewGuid(),
            CapabilityKind.ScreenUnderstanding,
            now,
            now.AddSeconds(4),
            "b2-controlled-isolated-uia-smoke");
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
                $"Could not start isolated UI Automation smoke: {grant.Result}.");
        }

        try
        {
            var handle = WindowsForegroundWindowAccessor.GetForegroundWindowHandle();
            var response = await client
                .ProbeAsync(handle, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            var revoke = await coordinator.HandleAsync(
                new CapabilityLeaseRevoke(
                    CapabilityProtocol.CurrentVersion,
                    Guid.NewGuid(),
                    DateTimeOffset.UtcNow,
                    lease.LeaseId,
                    lease.Capability,
                    "b2-controlled-uia-smoke-complete"),
                CancellationToken.None).ConfigureAwait(false);
            if (revoke.Result != CapabilityLeaseResult.Revoked)
            {
                throw new InvalidOperationException(
                    $"Could not stop isolated UI Automation smoke: {revoke.Result}.");
            }

            return new(response, LeaseRevoked: true, coordinator.ActiveLeaseCount);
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
                    "b2-controlled-uia-smoke-cleanup"),
                CancellationToken.None).ConfigureAwait(false);
        }
    }
}
