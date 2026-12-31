using System.Text.Json.Serialization;

namespace OpenQuant.Providers.YahooFinance.Dto;

/// <summary>
/// A single result entry for one underlying symbol.
/// Mirrors the first element of the <c>result</c> array in the v7 options response.
/// </summary>
internal sealed record YahooOptionChainResult
{
    /// <summary>
    /// Gets the underlying ticker symbol (e.g. <c>"AAPL"</c>).
    /// Maps to the JSON property <c>"underlyingSymbol"</c>.
    /// </summary>
    [JsonPropertyName("underlyingSymbol")]
    public string? UnderlyingSymbol { get; init; }

    /// <summary>
    /// Gets the list of expiration timestamps as Unix seconds.
    /// Maps to the JSON property <c>"expirationDates"</c>.
    /// </summary>
    [JsonPropertyName("expirationDates")]
    public List<long>? ExpirationDates { get; init; }

    /// <summary>
    /// Gets the list of available strike prices.
    /// Maps to the JSON property <c>"strikes"</c>.
    /// </summary>
    [JsonPropertyName("strikes")]
    public List<double>? Strikes { get; init; }

    /// <summary>
    /// Gets the per-expiration option data, grouped by expiry date.
    /// Maps to the JSON property <c>"options"</c>.
    /// </summary>
    [JsonPropertyName("options")]
    public List<YahooOptionExpiration>? Options { get; init; }
}
