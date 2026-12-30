using System.Text.Json.Serialization;

namespace OpenQuant.Providers.YahooFinance.Dto;

/// <summary>
/// Options data for a single expiration date.
/// Mirrors one element of the <c>options</c> array.
/// </summary>
internal sealed record YahooOptionExpiration
{
    /// <summary>
    /// Gets the expiration date as an ISO-8601 string (e.g. <c>"2026-12-30T00:00:00Z"</c>).
    /// Maps to the JSON property <c>"expirationDate"</c>.
    /// </summary>
    [JsonPropertyName("expirationDate")]
    public string? ExpirationDate { get; init; }

    /// <summary>
    /// Gets the call option contracts for this expiration.
    /// Maps to the JSON property <c>"calls"</c>.
    /// </summary>
    [JsonPropertyName("calls")]
    public List<YahooOptionContract>? Calls { get; init; }

    /// <summary>
    /// Gets the put option contracts for this expiration.
    /// Maps to the JSON property <c>"puts"</c>.
    /// </summary>
    [JsonPropertyName("puts")]
    public List<YahooOptionContract>? Puts { get; init; }
}
