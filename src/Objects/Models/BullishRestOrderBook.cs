using System.Text.Json.Serialization;
using CryptoExchange.Net.Converters.SystemTextJson;

namespace Bullish.Net.Objects.Models
{
    /// <summary>A Bullish REST market order-book snapshot.</summary>
    public class BullishRestOrderBook
    {
        /// <summary>[<c>symbol</c>] Market symbol.</summary>
        [JsonPropertyName("symbol")]
        public string Symbol { get; set; } = string.Empty;

        /// <summary>[<c>bids</c>] Bid levels, best first.</summary>
        [JsonPropertyName("bids")]
        public BullishRestOrderBookLevel[] Bids { get; set; } = [];

        /// <summary>[<c>asks</c>] Ask levels, best first.</summary>
        [JsonPropertyName("asks")]
        public BullishRestOrderBookLevel[] Asks { get; set; } = [];

        /// <summary>[<c>datetime</c>] Snapshot time.</summary>
        [JsonPropertyName("datetime")]
        public DateTime DateTime { get; set; }

        /// <summary>[<c>timestamp</c>] Snapshot timestamp.</summary>
        [JsonPropertyName("timestamp"), JsonConverter(typeof(DateTimeConverter))]
        public DateTime Timestamp { get; set; }

        /// <summary>[<c>publishedAtTimestamp</c>] Time the snapshot was published.</summary>
        [JsonPropertyName("publishedAtTimestamp"), JsonConverter(typeof(DateTimeConverter))]
        public DateTime? PublishedAtTimestamp { get; set; }

        /// <summary>[<c>sequenceNumber</c>] Snapshot sequence number.</summary>
        [JsonPropertyName("sequenceNumber")]
        public long SequenceNumber { get; set; }
    }
}
