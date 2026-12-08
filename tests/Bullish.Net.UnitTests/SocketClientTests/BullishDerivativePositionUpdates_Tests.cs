using System.Text.Json;
using Bullish.Net.Clients.MessageHandlers;
using Bullish.Net.Enums;
using Bullish.Net.Objects.Internal;
using Bullish.Net.Objects.Models;

namespace Bullish.Net.UnitTests.SocketClientTests;

[TestClass]
public sealed class BullishDerivativePositionUpdates_Tests
{
    [TestMethod]
    public void EmptySnapshot_DeserializesAsEmptyPositions()
    {
        const string message = """
            {"type":"snapshot","dataType":"V1TADerivativesPosition","data":[]}
            """;

        var snapshot = JsonSerializer.Deserialize<BullishSubscriptionEvent<BullishDerivativePosition[]>>(
            message, new BullishSocketSpotMessageHandler().Options);

        Assert.IsNotNull(snapshot);
        Assert.AreEqual(BullishSocketAction.Snapshot, snapshot.Action);
        Assert.AreEqual(0, snapshot.Data.Length);
    }

    [TestMethod]
    public void SinglePositionUpdate_DeserializesIntoAnArray()
    {
        const string message = """
            {
                "type":"update","dataType":"V1TADerivativesPosition",
                "data":{"symbol":"BTC-USDC-PERP","side":"SELL","quantity":"0.00100000",
                        "eventType":"settlementUpdate","publishedAtTimestamp":"1577923300000"}
            }
            """;

        var update = JsonSerializer.Deserialize<BullishSubscriptionEvent<BullishDerivativePosition[]>>(
            message, new BullishSocketSpotMessageHandler().Options);

        Assert.IsNotNull(update);
        Assert.AreEqual(BullishSocketAction.Update, update.Action);
        var position = update.Data.Single();
        Assert.AreEqual("BTC-USDC-PERP", position.Symbol);
        Assert.AreEqual(BullishTradeSide.Sell, position.Side);
        Assert.AreEqual(0.001m, position.Quantity);
        Assert.AreEqual("settlementUpdate", position.EventType);
        Assert.AreEqual(DateTimeOffset.FromUnixTimeMilliseconds(1577923300000).UtcDateTime, position.PublishedAtTimestamp);
    }
}
