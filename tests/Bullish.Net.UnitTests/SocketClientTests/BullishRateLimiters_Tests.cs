using CryptoExchange.Net.Objects;
using CryptoExchange.Net.RateLimiting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bullish.Net.UnitTests.SocketClientTests;

[TestClass]
public class BullishRateLimiters_Tests
{
    [TestMethod]
    public async Task HandshakeRateLimitAfterRestRateLimit_BlocksNewConnections()
    {
        var limiter = new BullishRateLimiters();
        var request = new RequestDefinition("https://api.exchange.bullish.com", "/trading-api/v1/markets", HttpMethod.Get);
        var socket = new RequestDefinition("wss://api.exchange.bullish.com", "/trading-api/v1/market-data/tick", HttpMethod.Get);

        await limiter.Generic.SetRetryAfterGuardAsync(DateTime.UtcNow.AddMinutes(1), RateLimitItemType.Request);
        var connectionBeforeHandshakeLimit = await limiter.Generic.ProcessAsync(NullLogger.Instance, 1, RateLimitItemType.Connection, socket,
            null, 1, RateLimitingBehaviour.Fail, null, 1, CancellationToken.None);
        Assert.IsTrue(connectionBeforeHandshakeLimit.Success, connectionBeforeHandshakeLimit.Error?.ToString());

        limiter.DelayConnections(TimeSpan.FromMinutes(1));

        var connectionAfterHandshakeLimit = await limiter.Generic.ProcessAsync(NullLogger.Instance, 2, RateLimitItemType.Connection, socket,
            null, 1, RateLimitingBehaviour.Fail, null, 1, CancellationToken.None);
        var requestAfterHandshakeLimit = await limiter.Generic.ProcessAsync(NullLogger.Instance, 3, RateLimitItemType.Request, request,
            null, 1, RateLimitingBehaviour.Fail, null, 1, CancellationToken.None);
        Assert.IsInstanceOfType<ClientRateLimitError>(connectionAfterHandshakeLimit.Error);
        Assert.IsInstanceOfType<ClientRateLimitError>(requestAfterHandshakeLimit.Error);
    }
}
