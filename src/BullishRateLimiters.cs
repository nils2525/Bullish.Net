using CryptoExchange.Net.Objects;
using CryptoExchange.Net.RateLimiting;
using CryptoExchange.Net.RateLimiting.Filters;
using CryptoExchange.Net.RateLimiting.Guards;
using CryptoExchange.Net.RateLimiting.Interfaces;

namespace Bullish.Net
{
    /// <summary>
    /// Rate limiter configuration for the Bullish API
    /// </summary>
    public class BullishRateLimiters
    {
        private readonly ConnectionRetryGuard _connectionRetryGuard = new();

        /// <summary>
        /// Event for when a rate limit is triggered
        /// </summary>
        public event Action<RateLimitEvent> RateLimitTriggered;

#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
        internal BullishRateLimiters()
#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
        {
            Initialize();
        }

        private void Initialize()
        {
            Generic = new RateLimitGate("Generic")
                .AddGuard(_connectionRetryGuard)
                .AddGuard(new RateLimitGuard(RateLimitGuard.PerHost, new LimitItemTypeFilter(RateLimitItemType.Connection), 100, TimeSpan.FromMinutes(1), RateLimitWindowType.Sliding))
                .AddGuard(new RateLimitGuard(RateLimitGuard.PerHost, Array.Empty<IGuardFilter>(), 500, TimeSpan.FromSeconds(10), RateLimitWindowType.Sliding))
                .AddGuard(new RateLimitGuard(RateLimitGuard.PerEndpoint, new LimitItemTypeFilter(RateLimitItemType.Request), 50, TimeSpan.FromSeconds(1), RateLimitWindowType.Sliding));

            Generic.RateLimitTriggered += (x) => RateLimitTriggered?.Invoke(x);
        }

        internal IRateLimitGate Generic { get; private set; }

        /// <summary>Pauses new WebSocket handshakes independently from REST request pauses.</summary>
        internal void DelayConnections(TimeSpan delay) => _connectionRetryGuard.Delay(delay);

        private sealed class ConnectionRetryGuard : IRateLimitGuard
        {
            private long _retryAfterTicks;

            public string Name => "BullishConnectionRetry";
            public string Description => "Bullish WebSocket handshake backoff";

            public void Delay(TimeSpan delay)
            {
                var until = DateTime.UtcNow.Add(delay).Ticks;
                var current = Volatile.Read(ref _retryAfterTicks);
                while (until > current)
                {
                    var observed = Interlocked.CompareExchange(ref _retryAfterTicks, until, current);
                    if (observed == current)
                        break;
                    current = observed;
                }
            }

            public LimitCheck Check(RateLimitItemType type, RequestDefinition definition, string? apiKey, int requestWeight, string? keySuffix, double allowedRateRatio)
            {
                if (type != RateLimitItemType.Connection)
                    return LimitCheck.NotApplicable;

                var remainingTicks = Volatile.Read(ref _retryAfterTicks) - DateTime.UtcNow.Ticks;
                return remainingTicks > 0 ? LimitCheck.Needed(TimeSpan.FromTicks(remainingTicks), default, default, default) : LimitCheck.NotApplicable;
            }

            public RateLimitState ApplyWeight(RateLimitItemType type, RequestDefinition definition, string? apiKey, int requestWeight, string? keySuffix)
                => RateLimitState.NotApplied;

            public void Reset(RateLimitItemType type, RequestDefinition definition, string? apiKey, string? keySuffix, int? amount) { }
        }
    }
}
