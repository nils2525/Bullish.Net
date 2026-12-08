using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Bullish.Net.Clients.MessageHandlers;
using Bullish.Net.ExtensionMethods;
using Bullish.Net.Interfaces.Clients.ExchangeApi;
using Bullish.Net.Objects.Internal;
using Bullish.Net.Objects.Models;
using Bullish.Net.Objects.Options;
using Bullish.Net.Objects.Sockets;
using Bullish.Net.Objects.Sockets.Subscriptions;
using CryptoExchange.Net;
using CryptoExchange.Net.Authentication;
using CryptoExchange.Net.Clients;
using CryptoExchange.Net.Converters.MessageParsing.DynamicConverters;
using CryptoExchange.Net.Converters.SystemTextJson;
using CryptoExchange.Net.Interfaces;
using CryptoExchange.Net.Objects;
using CryptoExchange.Net.Objects.Sockets;
using CryptoExchange.Net.SharedApis;
using CryptoExchange.Net.Sockets;
using CryptoExchange.Net.Sockets.Default;
using CryptoExchange.Net.Sockets.Interfaces;
using Microsoft.Extensions.Logging;

namespace Bullish.Net.Clients.ExchangeApi
{
    /// <summary>
    /// Client providing access to the Bullish Exchange websocket Api
    /// </summary>
    internal partial class BullishSocketClientExchangeApi : SocketApiClient<BullishEnvironment, BullishAuthenticationProvider, HMACCredential>, IBullishSocketClientExchangeApi
    {
        private const string PrivateDataPath = "/trading-api/v1/private-data";
        private readonly ConditionalWeakTable<SocketConnection, ConcurrentDictionary<string, long>> _recentlyUnsubscribedTopics = new();

        public new BullishSocketOptions ClientOptions => (BullishSocketOptions)base.ClientOptions;

        #region constructor/destructor

        /// <summary>
        /// ctor
        /// </summary>
        internal BullishSocketClientExchangeApi(ILoggerFactory? loggerFactory, BullishSocketOptions options) :
            base(loggerFactory, BullishExchange.ExchangeName, options.Environment.SocketClientAddress!, options, options.ExchangeOptions)
        {
            RateLimiter = BullishExchange.RateLimiter.Generic;
            RegisterPeriodicQuery("pong", TimeSpan.FromMinutes(1), (c) => new BullishPingQuery(false), null);
        }
        #endregion

        #region Subscriptions

        private bool IsLateUpdateForReleasedTopic(SocketConnection connection, string typeIdentifier, ReadOnlySpan<byte> data)
        {
            if (!_recentlyUnsubscribedTopics.TryGetValue(connection, out var topics))
                return false;

            try
            {
                // A market update can already be in flight when the unsubscribe request is sent.
                using var document = JsonDocument.Parse(data.ToArray());
                return document.RootElement.TryGetProperty("data", out var payload)
                    && payload.ValueKind == JsonValueKind.Object
                    && payload.TryGetProperty("symbol", out var symbol)
                    && symbol.ValueKind == JsonValueKind.String
                    && topics.TryGetValue($"{typeIdentifier}#{symbol.GetString()}", out var deadline)
                    && System.Environment.TickCount64 <= deadline;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        /// <inheritdoc />
        protected override IMessageSerializer CreateSerializer()
            => new SystemTextJsonMessageSerializer(SerializerOptions.WithConverters(BullishExchange.SerializerContext));

        /// <inheritdoc />
        protected override BullishAuthenticationProvider CreateAuthenticationProvider(HMACCredential credentials)
            => new BullishAuthenticationProvider(credentials, ClientOptions.Proxy);

        /// <inheritdoc />
        protected override Task HandleConnectRateLimitedAsync()
        {
            // CEN reuses one RetryAfterGuard per gate, including its original request type.
            // A separate connection guard preserves handshake backoff after a REST rate limit.
            if (ClientOptions.RateLimiterEnabled && ClientOptions.ConnectDelayAfterRateLimited is { } delay)
                BullishExchange.RateLimiter.DelayConnections(delay);

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public override ISocketMessageHandler CreateMessageConverter(WebSocketMessageType messageType)
            => new BullishSocketSpotMessageHandler();

        /// <inheritdoc />
        protected override bool HandleUnhandledMessage(SocketConnection connection, string typeIdentifier, ReadOnlySpan<byte> data)
        {
            if (!long.TryParse(typeIdentifier, out _))
                return IsLateUpdateForReleasedTopic(connection, typeIdentifier, data);

            try
            {
                // Unsubscribe is sent without waiting, so its acknowledgement can arrive after the query is gone.
                var response = JsonSerializer.Deserialize<BullishSocketResponse>(data, SerializerOptions.WithConverters(BullishExchange.SerializerContext));
                return response is { Error: null, Result: { ResponseCode: 200, ResponseCodeName: "OK", Message: { } message } }
                    && response.Id == typeIdentifier
                    && (message == "Successfully unsubscribed" || message.StartsWith("Successfully unsubscribed (", StringComparison.Ordinal) && message.EndsWith(')'));
            }
            catch (JsonException)
            {
                return false;
            }
        }

        /// <inheritdoc />
        protected override WebSocketParameters GetWebSocketParameters(string address)
        {
            var parameters = base.GetWebSocketParameters(address);

            if (parameters.Uri.AbsolutePath.EndsWith(PrivateDataPath, StringComparison.Ordinal) && AuthenticationProvider is { } authenticationProvider)
            {
                // Refresh or logout may update the cookie while the transport builds the handshake.
                parameters.Headers = new ConcurrentDictionary<string, string>(parameters.Headers, StringComparer.OrdinalIgnoreCase);
                authenticationProvider.SetSocketAuthHeaders(parameters.Headers);
            }

            return parameters;
        }

        /// <inheritdoc />
        protected override async Task<CallResult<SocketConnection>> GetSocketConnection(string address, bool authenticated, bool dedicatedRequestConnection, CancellationToken ct, IMessageProcessor? processor, string? topic = null, int individualSubscriptionCount = 1)
        {
            if (authenticated && AuthenticationProvider is { } authenticationProvider)
                await authenticationProvider.EnsureAuthorizedAsync(ClientOptions.Environment, cancellationToken: ct).ConfigureAwait(false);

            return await base.GetSocketConnection(address, authenticated, dedicatedRequestConnection, ct, processor, topic, individualSubscriptionCount).ConfigureAwait(false);
        }

        /// <inheritdoc />
        protected override bool SubscriptionsAreCompatible(Subscription existingSubscription, Subscription newSubscription)
        {
            // Private events route by data type. An empty snapshot has no account ID to route by.
            if (existingSubscription is IBullishAccountSubscription existing && newSubscription is IBullishAccountSubscription next
                && existing.TradingAccountId != next.TradingAccountId)
                return false;

            return base.SubscriptionsAreCompatible(existingSubscription, newSubscription);
        }

        /// <inheritdoc />
        protected override async Task<Uri?> GetReconnectUriAsync(ISocketConnection connection)
        {
            if (connection.HasAuthenticatedSubscription && AuthenticationProvider is { } authenticationProvider)
                await authenticationProvider.EnsureAuthorizedAsync(ClientOptions.Environment).ConfigureAwait(false);

            return await base.GetReconnectUriAsync(connection).ConfigureAwait(false);
        }

        /// <summary>
        /// Logs out the JWT cached by this socket API authentication provider.
        /// </summary>
        internal Task<HttpResult> LogoutAsync(CancellationToken ct = default)
            => AuthenticationProvider == null
                ? Task.FromResult(new HttpResult { Exchange = BullishExchange.ExchangeName })
                : AuthenticationProvider.LogoutAsync(ClientOptions.Environment, ct);

        /// <summary>Allows a final in-flight update for a topic just released on this socket.</summary>
        internal void TrackReleasedTopic(SocketConnection connection, string topic)
        {
            var now = System.Environment.TickCount64;
            var topics = _recentlyUnsubscribedTopics.GetOrCreateValue(connection);
            if (topics.Count >= 256)
                foreach (var entry in topics)
                    if (entry.Value < now)
                        topics.TryRemove(entry);

            topics[topic] = now + 5_000;
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToTickerUpdatesAsync(string symbol, Action<DataEvent<BullishTicker>> onMessage, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, BullishSubscriptionEvent<BullishTicker>>((receiveTime, originalData, data) =>
            {
                var timestamp = data.Data.PublishedAtTimestamp;
                UpdateTimeOffset(timestamp);

                onMessage(
                    new DataEvent<BullishTicker>(BullishExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(data.Action.ToSocketUpdateType())
                        .WithSymbol(data.Data.Symbol)
                        .WithStreamId(data.Channel)
                        .WithDataTimestamp(timestamp, GetTimeOffset())
                    );
            });

            // Stop released tickers on the server while other symbols still share this connection.
            var subscription = new BullishSubscription<BullishTicker>(_logger, "tick", symbol, internalHandler, false, "V1TATickerResponse", serverSideUnsubscribe: true);
            return await SubscribeAsync(BaseAddress.AppendPath($"/trading-api/v1/market-data/tick"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToTradeUpdatesAsync(string symbol, Action<DataEvent<BullishTrade[]>> onMessage, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, BullishSubscriptionEvent<BullishTradeSocketData>>((receiveTime, originalData, data) =>
            {
                DateTime? timestamp = data.Data.Trades.Any() ? data.Data.Trades.Max(c => c.PublishedAtTimestamp) : null;
                if (timestamp != null)
                    UpdateTimeOffset(timestamp.Value);

                onMessage(
                    new DataEvent<BullishTrade[]>(BullishExchange.ExchangeName, data.Data.Trades, receiveTime, originalData)
                        .WithUpdateType(data.Action.ToSocketUpdateType())
                        .WithSymbol(data.Data.Symbol)
                        .WithStreamId(data.Channel)
                        .WithDataTimestamp(timestamp, GetTimeOffset())
                    );
            });
            var subscription = new BullishSubscription<BullishTradeSocketData>(_logger, "anonymousTrades", symbol, internalHandler, false, "V1TAAnonymousTradeUpdate", serverSideUnsubscribe: true);
            return await SubscribeAsync(BaseAddress.AppendPath("/trading-api/v1/market-data/trades"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public Task<WebSocketResult<UpdateSubscription>> SubscribeToOrderBookUpdatesAsync(string symbol, bool bboOnly, Action<DataEvent<BullishOrderBook>> onMessage, CancellationToken ct = default)
        {
            var topic = bboOnly ? "l1Orderbook" : "l2Orderbook";
            var listenChannel = bboOnly ? "V1TALevel1" : "V1TALevel2";

            var internalHandler = new Action<DateTime, string?, BullishSubscriptionEvent<BullishOrderBook>>((receiveTime, originalData, data) =>
            {
                if (bboOnly)
                {
                    data.Data.Bids = data.Data.Level1Bid ?? [];
                    data.Data.Asks = data.Data.Level1Ask ?? [];
                }

                var timestamp = data.Data.Timestamp;
                UpdateTimeOffset(timestamp);

                onMessage(
                    new DataEvent<BullishOrderBook>(BullishExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(data.Action.ToSocketUpdateType())
                        .WithSymbol(data.Data.Symbol)
                        .WithStreamId(data.Channel)
                        .WithDataTimestamp(timestamp, GetTimeOffset())
                    );
            });

            var subscription = new BullishSubscription<BullishOrderBook>(_logger, topic, symbol, internalHandler, false, listenChannel, serverSideUnsubscribe: true);
            return SubscribeAsync(BaseAddress.AppendPath("/trading-api/v1/market-data/orderbook"), subscription, ct);
        }

        /// <inheritdoc />
        public Task<WebSocketResult<UpdateSubscription>> SubscribeToAssetAccountUpdatesAsync(string tradingAccountId, Action<DataEvent<BullishAccountAsset[]>> onMessage, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, BullishSubscriptionEvent<BullishAccountAsset[]>>((receiveTime, originalData, data) =>
            {
                var timestamp = data.Data.Length == 0 ? (DateTime?)null : data.Data.Max(c => c.PublishedAtTimestamp ?? c.UpdatedAtTimestamp);
                if (timestamp != null)
                    UpdateTimeOffset(timestamp.Value);

                var dataEvent = new DataEvent<BullishAccountAsset[]>(BullishExchange.ExchangeName, data.Data, receiveTime, originalData)
                    .WithUpdateType(data.Action.ToSocketUpdateType())
                    .WithStreamId(data.Channel);

                if (timestamp != null)
                    dataEvent = dataEvent.WithDataTimestamp(timestamp.Value, GetTimeOffset());

                onMessage(dataEvent);
            });

            var subscription = new BullishSubscription<BullishAccountAsset[]>(_logger, "assetAccounts", null, internalHandler, true, "V1TAAssetAccount", tradingAccountId, serverSideUnsubscribe: true);
            return SubscribeAsync(ClientOptions.Environment.SocketClientPrivateAddress.AppendPath(PrivateDataPath), subscription, ct);
        }

        /// <inheritdoc />
        public Task<WebSocketResult<UpdateSubscription>> SubscribeToOrderUpdatesAsync(string tradingAccountId, Action<DataEvent<BullishOrder[]>> onMessage, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, BullishSubscriptionEvent<BullishOrder[]>>((receiveTime, originalData, data) =>
            {
                var timestamp = data.Data.Length == 0 ? (DateTime?)null : data.Data.Max(c => c.PublishedAtTimestamp ?? c.CreatedAtTimestamp);
                if (timestamp != null)
                    UpdateTimeOffset(timestamp.Value);

                var dataEvent = new DataEvent<BullishOrder[]>(BullishExchange.ExchangeName, data.Data, receiveTime, originalData)
                    .WithUpdateType(data.Action.ToSocketUpdateType())
                    .WithStreamId(data.Channel);

                if (timestamp != null)
                    dataEvent = dataEvent.WithDataTimestamp(timestamp.Value, GetTimeOffset());

                onMessage(dataEvent);
            });

            var subscription = new BullishSubscription<BullishOrder[]>(_logger, "orders", null, internalHandler, true, "V1TAOrder", tradingAccountId, serverSideUnsubscribe: true);
            return SubscribeAsync(ClientOptions.Environment.SocketClientPrivateAddress.AppendPath(PrivateDataPath), subscription, ct);
        }

        /// <inheritdoc />
        public Task<WebSocketResult<UpdateSubscription>> SubscribeToUserTradeUpdatesAsync(string tradingAccountId, Action<DataEvent<BullishUserTrade[]>> onMessage, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, BullishSubscriptionEvent<BullishUserTrade[]>>((receiveTime, originalData, data) =>
            {
                var timestamp = data.Data.Length == 0 ? (DateTime?)null : data.Data.Max(c => c.PublishedAtTimestamp ?? c.CreatedAtTimestamp);
                if (timestamp != null)
                    UpdateTimeOffset(timestamp.Value);

                var dataEvent = new DataEvent<BullishUserTrade[]>(BullishExchange.ExchangeName, data.Data, receiveTime, originalData)
                    .WithUpdateType(data.Action.ToSocketUpdateType())
                    .WithStreamId(data.Channel);

                if (timestamp != null)
                    dataEvent = dataEvent.WithDataTimestamp(timestamp.Value, GetTimeOffset());

                onMessage(dataEvent);
            });

            var subscription = new BullishSubscription<BullishUserTrade[]>(_logger, "trades", null, internalHandler, true, "V1TATrade", tradingAccountId, serverSideUnsubscribe: true);
            return SubscribeAsync(ClientOptions.Environment.SocketClientPrivateAddress.AppendPath(PrivateDataPath), subscription, ct);
        }
        /// <inheritdoc />
        public Task<WebSocketResult<UpdateSubscription>> SubscribeToDerivativePositionUpdatesAsync(string tradingAccountId, Action<DataEvent<BullishDerivativePosition[]>> onMessage, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, BullishSubscriptionEvent<BullishDerivativePosition[]>>((receiveTime, originalData, data) =>
            {
                var timestamp = data.Data.Max(c => c.PublishedAtTimestamp ?? c.UpdatedAtTimestamp);
                if (timestamp != null)
                    UpdateTimeOffset(timestamp.Value);

                var dataEvent = new DataEvent<BullishDerivativePosition[]>(BullishExchange.ExchangeName, data.Data, receiveTime, originalData)
                    .WithUpdateType(data.Action.ToSocketUpdateType())
                    .WithStreamId(data.Channel);

                if (timestamp != null)
                    dataEvent = dataEvent.WithDataTimestamp(timestamp.Value, GetTimeOffset());

                onMessage(dataEvent);
            });

            var subscription = new BullishSubscription<BullishDerivativePosition[]>(_logger, "derivativesPositionsV2", null, internalHandler, true,
                "V1TADerivativesPosition", tradingAccountId, serverSideUnsubscribe: true);
            return SubscribeAsync(ClientOptions.Environment.SocketClientPrivateAddress.AppendPath(PrivateDataPath), subscription, ct);
        }
        #endregion

        #region Queries
        #endregion

        /// <inheritdoc />
        protected override Task<Query?> GetAuthenticationRequestAsync(SocketConnection connection)
            => Task.FromResult<Query?>(null);

        /// <inheritdoc />
        public override string FormatSymbol(string baseAsset, string quoteAsset, TradingMode tradingMode, DateTime? deliverTime = null)
                => BullishExchange.FormatSymbol(baseAsset, quoteAsset, tradingMode, deliverTime);
    }
}
