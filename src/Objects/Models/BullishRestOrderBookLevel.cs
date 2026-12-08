using System.Text.Json.Serialization;

namespace Bullish.Net.Objects.Models
{
    /// <summary>A price level in a Bullish REST market order book.</summary>
    public class BullishRestOrderBookLevel
    {
        /// <summary>[<c>price</c>] Price of this level.</summary>
        [JsonPropertyName("price")]
        public decimal Price { get; set; }

        /// <summary>[<c>priceLevelQuantity</c>] Quantity at this price level.</summary>
        [JsonPropertyName("priceLevelQuantity")]
        public decimal Quantity { get; set; }

        /// <summary>[<c>type</c>] Side of the book.</summary>
        [JsonPropertyName("type")]
        public string? Side { get; set; }
    }
}
