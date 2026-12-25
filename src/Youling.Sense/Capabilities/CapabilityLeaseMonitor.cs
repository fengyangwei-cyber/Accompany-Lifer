namespace Youling.Sense.Capabilities;

/// <summary>
/// 周期性扫描短时租约。即使调用方停止发消息，Sense 也会在租约到期后自行停采。
/// </summary>
public sealed class CapabilityLeaseMonitor(
    CapabilityLeaseCoordinator coordinator,
    TimeSpan? scanInterval = null)
{
    private readonly TimeSpan _scanInterval =
        scanInterval ?? TimeSpan.FromMilliseconds(100);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        if (_scanInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(scanInterval));
        }

        await coordinator.ExpireLeasesAsync(cancellationToken).ConfigureAwait(false);
        using var timer = new PeriodicTimer(_scanInterval);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            await coordinator.ExpireLeasesAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
