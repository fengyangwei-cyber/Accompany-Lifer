using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Youling.Gateway.Routing;
using Youling.Gateway.Security;

namespace Youling.Gateway.Limits;

public sealed class ProviderCircuitBreaker(
    IOptions<GatewayRuntimeOptions> options,
    IGatewayClock clock)
{
    private readonly GatewayRuntimeOptions _options = options.Value;
    private readonly IGatewayClock _clock = clock;
    private readonly ConcurrentDictionary<string, CircuitState> _states =
        new(StringComparer.Ordinal);

    public ProviderCircuitTicket? TryAcquire(string route)
    {
        if (!_options.IsValid)
        {
            return null;
        }

        var now = _clock.UtcNow;
        var state = _states.GetOrAdd(route, _ => new CircuitState());
        lock (state.Sync)
        {
            if (state.OpenedUntil is { } openedUntil)
            {
                if (now < openedUntil || state.HalfOpenTrialActive)
                {
                    return null;
                }

                state.HalfOpenTrialActive = true;
                return new ProviderCircuitTicket(this, state);
            }

            return new ProviderCircuitTicket(this, state);
        }
    }

    private void RecordSuccess(CircuitState state)
    {
        lock (state.Sync)
        {
            state.ConsecutiveFailures = 0;
            state.OpenedUntil = null;
            state.HalfOpenTrialActive = false;
        }
    }

    private void RecordFailure(CircuitState state)
    {
        lock (state.Sync)
        {
            state.HalfOpenTrialActive = false;
            state.ConsecutiveFailures++;
            if (state.OpenedUntil is not null
                || state.ConsecutiveFailures >= _options.CircuitFailureThreshold)
            {
                state.OpenedUntil = _clock.UtcNow.AddSeconds(
                    _options.CircuitOpenSeconds);
            }
        }
    }

    private static void Abandon(CircuitState state)
    {
        lock (state.Sync)
        {
            state.HalfOpenTrialActive = false;
        }
    }

    internal sealed class CircuitState
    {
        public object Sync { get; } = new();
        public int ConsecutiveFailures { get; set; }
        public DateTimeOffset? OpenedUntil { get; set; }
        public bool HalfOpenTrialActive { get; set; }
    }

    public sealed class ProviderCircuitTicket
    {
        private ProviderCircuitBreaker? _breaker;
        private readonly CircuitState _state;
        private int _completed;

        internal ProviderCircuitTicket(
            ProviderCircuitBreaker breaker,
            CircuitState state)
        {
            _breaker = breaker;
            _state = state;
        }

        public void Succeed()
        {
            if (Interlocked.Exchange(ref _completed, 1) != 0)
            {
                return;
            }

            Interlocked.Exchange(ref _breaker, null)!.RecordSuccess(_state);
        }

        public void Fail()
        {
            if (Interlocked.Exchange(ref _completed, 1) != 0)
            {
                return;
            }

            Interlocked.Exchange(ref _breaker, null)!.RecordFailure(_state);
        }

        public void Abandon()
        {
            if (Interlocked.Exchange(ref _completed, 1) != 0)
            {
                return;
            }

            Interlocked.Exchange(ref _breaker, null);
            ProviderCircuitBreaker.Abandon(_state);
        }
    }
}
