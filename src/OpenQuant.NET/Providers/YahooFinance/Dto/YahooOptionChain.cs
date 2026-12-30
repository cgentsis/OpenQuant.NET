using System.Text.Json.Serialization;

namespace OpenQuant.Providers.YahooFinance.Dto;

/// <summary>
/// Inner container for the Yahoo Finance v7 options response.
/// Mirrors the <c>optionChain</c> object containing <c>result</c> and <c>response</c>.
/// </summary>
internal sealed record YahooOptionChain
{
    /// <summary>
    /// Gets the array of result entries. Each entry describes options for one underlying.
    /// Maps to the JSON property <c>"result"</c>.
    /// </summary>
    [JsonPropertyName("result")]
    public List<YahooOptionChainResult>? Result { get; init; }
}
