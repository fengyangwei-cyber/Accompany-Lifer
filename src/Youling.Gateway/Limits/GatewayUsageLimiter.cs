using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Youling.Gateway.Routing;
using Youling.Gateway.Security;

namespace Youling.Gateway.Limits;

public sealed class GatewayUsageLimiter(
    IOptions<GatewayRuntimeOptions> options,
    IGatewayClock clock)
{
    private readonly GatewayRuntimeOptions _options = options.Value;
    private readonly IGatewayClock _clock = clock;
    private readonly ConcurrentDictionary<string, DeviceUsage> _usage =
        new(StringComparer.Ordinal);

    public bool TryAcquire(
        string deviceId,
        int maximumOutputCharacters,
        out GatewayUsageLease? lease)
    {
        lease = null;
        if (!_options.IsValid || string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        var now = _clock.UtcNow;
        var outputUnits = Math.Max(
            1,
            (maximumOutputCharacters + 999) / 1000);
        var state = _usage.GetOrAdd(deviceId, _ => new DeviceUsage());
        lock (state.Sync)
        {
            state.RemoveExpired(now.AddMinutes(-1));
            if (state.ConcurrentRequests >= _options.MaximumConcurrentRequestsPerDevice
                || state.Requests.Count >= _options.MaximumRequestsPerMinutePerDevice
                || state.OutputUnits.Sum(entry => entry.Units) + outputUnits
                > _options.MaximumOutputUnitsPerMinutePerDevice)
            {
                return false;
            }

            var request = new UsageEntry(now, 1);
            var output = new UsageEntry(now, outputUnits);
            state.Requests.Add(request);
            state.OutputUnits.Add(output);
            state.ConcurrentRequests++;
            lease = new GatewayUsageLease(state);
            return true;
        }
    }

    internal static void Release(DeviceUsage state)
    {
        lock (state.Sync)
        {
            state.ConcurrentRequests = Math.Max(0, state.ConcurrentRequests - 1);
        }
    }

    internal sealed record UsageEntry(DateTimeOffset At, int Units);

    internal sealed class DeviceUsage
    {
        public object Sync { get; } = new();
        public List<UsageEntry> Requests { get; } = [];
        public List<UsageEntry> OutputUnits { get; } = [];
        public int ConcurrentRequests { get; set; }

        public void RemoveExpired(DateTimeOffset oldestAllowed)
        {
            Requests.RemoveAll(entry => entry.At < oldestAllowed);
            OutputUnits.RemoveAll(entry => entry.At < oldestAllowed);
        }
    }
}

public sealed class GatewayUsageLease : IDisposable
{
    private readonly GatewayUsageLimiter.DeviceUsage _state;
    private int _disposed;

    internal GatewayUsageLease(GatewayUsageLimiter.DeviceUsage state)
    {
        _state = state;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        GatewayUsageLimiter.Release(_state);
    }
}
