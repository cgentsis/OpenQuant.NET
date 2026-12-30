using System.Text.Json.Serialization;

namespace OpenQuant.Providers.YahooFinance.Dto;

/// <summary>
/// Root DTO for the Yahoo Finance v7 options endpoint response.
/// Mirrors the top-level <c>{"optionChain": { ... }}</c> wrapper.
/// </summary>
internal sealed record YahooOptionChainResponse
{
    /// <summary>
    /// Gets the inner option chain payload.
    /// Maps to the JSON property <c>"optionChain"</c>.
    /// </summary>
    [JsonPropertyName("optionChain")]
    public YahooOptionChain? OptionChain { get; init; }
}
