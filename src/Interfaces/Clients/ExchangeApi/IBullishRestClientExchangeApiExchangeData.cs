using Bullish.Net.Objects.Models;
using CryptoExchange.Net.Objects;

namespace Bullish.Net.Interfaces.Clients.ExchangeApi
{
    /// <summary>
    /// Bullish Exchange data endpoints. Exchange data includes market data and system status.
    /// </summary>
    public interface IBullishRestClientExchangeApiExchangeData
    {
        /// <summary>
        /// Gets the server time
        /// <para><a href="https://docs.exchange.bullish.com/rest/api/get-exchange-time" /></para>
        /// </summary>
        /// <param name="ct">Cancellation token</param>
        /// <returns></returns>
        Task<HttpResult<DateTime>> GetServerTimeAsync(CancellationToken ct = default);

        /// <summary>
        /// Gets the exchange-wide trading status and the actions permitted during a halt.
        /// <para><a href="https://docs.exchange.bullish.com/rest/api/get-trading-status" /></para>
        /// </summary>
        /// <param name="ct">Cancellation token.</param>
        Task<HttpResult<BullishTradingStatusResponse>> GetTradingStatusAsync(CancellationToken ct = default);

        /// <summary>
        /// Get markets
        /// <para><a href="https://docs.exchange.bullish.com/rest/api/get-markets" /></para>
        /// </summary>
        /// <param name="ct">Cancellation token</param>
        Task<HttpResult<BullishSymbol[]>> GetSymbolsAsync(CancellationToken ct = default);

        /// <summary>
        /// Get assets
        /// <para><a href="https://docs.exchange.bullish.com/rest/api/get-assets" /></para>
        /// </summary>
        /// <param name="ct">Cancellation token</param>
        Task<HttpResult<BullishAsset[]>> GetAssetsAsync(CancellationToken ct = default);

        /// <summary>
        /// Get tickers
        /// <para><a href="https://docs.exchange.bullish.com/rest/api/get-market-tick" /></para>
        /// </summary>
        /// <param name="ct">Cancellation token</param>
        Task<HttpResult<BullishTicker[]>> GetTickersAsync(CancellationToken ct = default);

        /// <summary>
        /// Get ticker
        /// <para><a href="https://docs.exchange.bullish.com/rest/api/get-market-tick" /></para>
        /// </summary>
        /// <param name="ct">Cancellation token</param>
        Task<HttpResult<BullishTicker>> GetTickerAsync(string symbol, CancellationToken ct = default);

        /// <summary>
        /// Gets the market order book, including the best bid and ask when present.
        /// <para><a href="https://docs.exchange.bullish.com/rest/api/get-market-order-book" /></para>
        /// </summary>
        /// <param name="symbol">Market symbol.</param>
        /// <param name="ct">Cancellation token.</param>
        Task<HttpResult<BullishRestOrderBook>> GetOrderBookAsync(string symbol, CancellationToken ct = default);

        /// <summary>
        /// Get the index price for an asset.
        /// <para><a href="https://docs.exchange.bullish.com/rest/api/get-index-price-by-symbol/" /></para>
        /// </summary>
        /// <param name="assetSymbol">Asset symbol, for example <c>BTC</c>.</param>
        /// <param name="ct">Cancellation token.</param>
        /// <returns>The current asset index price.</returns>
        Task<HttpResult<BullishIndexPrice>> GetIndexPriceAsync(string assetSymbol, CancellationToken ct = default);
    }
}
