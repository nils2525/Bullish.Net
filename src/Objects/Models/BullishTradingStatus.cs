using System.Text.Json.Serialization;

namespace Bullish.Net.Objects.Models
{
    /// <summary>Exchange-wide trading status and permitted actions during a halt.</summary>
    public class BullishTradingStatus
    {
        /// <summary>[<c>status</c>] The current trading status.</summary>
        [JsonPropertyName("status")]
        public required string Status { get; set; }

        /// <summary>[<c>allow</c>] Actions permitted during a halt, omitted while active.</summary>
        [JsonPropertyName("allow")]
        public string[]? Allow { get; set; }
    }
}
