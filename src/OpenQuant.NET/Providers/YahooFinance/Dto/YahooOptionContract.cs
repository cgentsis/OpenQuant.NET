using System.Text.Json.Serialization;

namespace OpenQuant.Providers.YahooFinance.Dto;

/// <summary>
/// A single option contract (call or put).
/// Mirrors one element of the <c>calls</c> or <c>puts</c> arrays.
/// </summary>
internal sealed record YahooOptionContract
{
    /// <summary>
    /// Gets the full contract symbol (e.g. <c>"AAPL  261230C00190000"</c>).
    /// Maps to the JSON property <c>"contractSymbol"</c>.
    /// </summary>
    [JsonPropertyName("contractSymbol")]
    public string? ContractSymbol { get; init; }

    /// <summary>
    /// Gets the strike price.
    /// Maps to the JSON property <c>"strike"</c>.
    /// </summary>
    [JsonPropertyName("strike")]
    public double? Strike { get; init; }

    /// <summary>
    /// Gets the currency (e.g. <c>"USD"</c>).
    /// Maps to the JSON property <c>"currency"</c>.
    /// </summary>
    [JsonPropertyName("currency")]
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the last traded price. May be <see langword="null"/> if no trade has occurred.
    /// Maps to the JSON property <c>"lastPrice"</c>.
    /// </summary>
    [JsonPropertyName("lastPrice")]
    public double? LastPrice { get; init; }

    /// <summary>
    /// Gets the bid price.
    /// Maps to the JSON property <c>"bid"</c>.
    /// </summary>
    [JsonPropertyName("bid")]
    public double? Bid { get; init; }

    /// <summary>
    /// Gets the ask price.
    /// Maps to the JSON property <c>"ask"</c>.
    /// </summary>
    [JsonPropertyName("ask")]
    public double? Ask { get; init; }

    /// <summary>
    /// Gets the option expiration date as a Unix seconds timestamp.
    /// Per-contract fallback for the expiry when the expiry entry's
    /// <c>expirationDate</c> is absent. Maps to the JSON property <c>"expiration"</c>.
    /// </summary>
    [JsonPropertyName("expiration")]
    public long? Expiration { get; init; }

    /// <summary>
    /// Gets the last trade date as a Unix seconds timestamp.
    /// Used only as a last-resort fallback for the expiry when <c>expirationDate</c> is absent.
    /// Maps to the JSON property <c>"lastTradeDate"</c>.
    /// </summary>
    [JsonPropertyName("lastTradeDate")]
    public long? LastTradeDate { get; init; }
}
