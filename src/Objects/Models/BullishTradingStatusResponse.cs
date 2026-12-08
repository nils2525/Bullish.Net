using System.Text.Json.Serialization;

namespace Bullish.Net.Objects.Models
{
    /// <summary>Exchange trading status response.</summary>
    public class BullishTradingStatusResponse
    {
        /// <summary>[<c>trading</c>] Exchange-wide status.</summary>
        [JsonPropertyName("trading")]
        public required BullishTradingStatus Trading { get; set; }
    }
}
