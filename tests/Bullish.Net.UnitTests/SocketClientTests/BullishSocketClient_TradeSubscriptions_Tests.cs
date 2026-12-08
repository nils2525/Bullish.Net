using System.Text.Json;
using Bullish.Net.Clients;
using Bullish.Net.Clients.ExchangeApi;
using CryptoExchange.Net.Testing;

namespace Bullish.Net.UnitTests.SocketClientTests
{
    [TestClass]
    public class BullishSocketClient_TradeSubscriptions_Tests
    {
        [TestMethod]
        public async Task SubscribeAsync_RejectionForADifferentRequestDoesNotFailThePendingSubscription()
        {
            using var client = new BullishSocketClient();
            var socket = TestHelpers.ConfigureSocketClient(client, "wss://api.exchange.bullish.com/trading-api/v1/market-data/trades");
            socket.OnMessageSend += data =>
            {
                using var document = JsonDocument.Parse(data);
                var request = document.RootElement;
                if (request.GetProperty("method").GetString() != "subscribe")
                    return;

                var id = request.GetProperty("id").GetString();
                var symbol = request.GetProperty("params").GetProperty("symbol").GetString();
                if (symbol == "NONEXISTENT")
                {
                    // This is the rejection observed on the public trades endpoint for an invalid symbol.
                    socket.InvokeMessage($$$"""{"jsonrpc":"2.0","id":"{{{id}}}","error":{"code":"-32602","errorCode":"29013","errorCodeName":"'NONEXISTENT' is not a valid symbol"}}""");
                    return;
                }

                socket.InvokeMessage("""{"jsonrpc":"2.0","id":"90000000","error":{"code":"-32602","errorCode":"29013","errorCodeName":"Invalid unsubscribe"}}""");
                socket.InvokeMessage($$$"""{"jsonrpc":"2.0","id":"{{{id}}}","result":{"responseCode":"200","responseCodeName":"OK","message":"Successfully subscribed"}}""");
            };

            var valid = await client.ExchangeApi.SubscribeToTradeUpdatesAsync("BTCUSDC", _ => { });
            Assert.IsTrue(valid.Success, valid.Error?.ToString());

            var invalid = await client.ExchangeApi.SubscribeToTradeUpdatesAsync("NONEXISTENT", _ => { });
            Assert.IsFalse(invalid.Success);
            StringAssert.Contains(invalid.Error!.ToString(), "'NONEXISTENT' is not a valid symbol");
        }

        [TestMethod]
        public async Task SubscribeToOrderBookUpdatesAsync_LevelOneReturnsBestPricesAndSizes()
        {
            using var client = new BullishSocketClient();
            var socket = TestHelpers.ConfigureSocketClient(client, "wss://api.exchange.bullish.com/trading-api/v1/market-data/orderbook");
            socket.OnMessageSend += data =>
            {
                using var request = JsonDocument.Parse(data);
                var id = request.RootElement.GetProperty("id").GetString();
                socket.InvokeMessage($$$"""{"jsonrpc":"2.0","id":"{{{id}}}","result":{"responseCode":"200","responseCodeName":"OK","message":"Successfully subscribed ( BTCUSDC 1)"}}""");
            };

            Bullish.Net.Objects.Models.BullishOrderBook? book = null;
            var subscription = await client.ExchangeApi.SubscribeToOrderBookUpdatesAsync("BTCUSDC", true, update => book = update.Data);
            Assert.IsTrue(subscription.Success, subscription.Error?.ToString());

            // From the live Bullish level-1 book. The two sides use singular properties and flat tuples.
            socket.InvokeMessage("""{"type":"update","dataType":"V1TALevel1","data":{"sequenceNumber":"42","symbol":"BTCUSDC","timestamp":"1796739340127","bid":["47626.1000","0.00803120"],"ask":["47626.2000","0.00975790"]}}""");
            Assert.IsNotNull(book);
            Assert.AreEqual(47626.1m, book.Bids.Single().Price);
            Assert.AreEqual(0.00803120m, book.Bids.Single().Quantity);
            Assert.AreEqual(47626.2m, book.Asks.Single().Price);
            Assert.AreEqual(0.00975790m, book.Asks.Single().Quantity);
        }

        [TestMethod]
        public async Task TradeSubscriptions_ManyPublicSymbols_ReusesSingleMarketDataConnection_TestAsync()
        {
            // Reproduces the Analyzer startup failure mode where many one-symbol trade subscriptions created excessive Bullish WebSocket handshakes.
            using var client = new BullishSocketClient();
            var socket = TestHelpers.ConfigureSocketClient(client, "wss://api.exchange.bullish.com/trading-api/v1/market-data/trades");
            socket.OnMessageSend += data =>
            {
                using var document = JsonDocument.Parse(data);
                var id = document.RootElement.GetProperty("id").GetString();
                socket.InvokeMessage($"{{\"jsonrpc\":\"2.0\",\"id\":\"{id}\",\"result\":{{\"responseCode\":\"200\",\"responseCodeName\":\"OK\",\"message\":\"Successfully subscribed\"}}}}");
            };

            for (var i = 0; i < 30; i++)
            {
                var result = await client.ExchangeApi.SubscribeToTradeUpdatesAsync($"BTC{i}USDC", _ => { });
                Assert.IsTrue(result.Success, result.Error?.ToString());
            }

            var exchangeApi = (BullishSocketClientExchangeApi)client.ExchangeApi;
            Assert.AreEqual(1, exchangeApi.CurrentConnections, "Bullish public trade subscriptions should fan out on one connection.");
            Assert.AreEqual(TimeSpan.FromSeconds(60), exchangeApi.ClientOptions.ConnectDelayAfterRateLimited, "Bullish 429 handshakes should install a retry-after delay.");
        }
    }
}
