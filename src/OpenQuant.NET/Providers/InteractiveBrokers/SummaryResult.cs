using System.Collections.Generic;

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Result of a one‑shot account summary request.
/// </summary>
internal sealed class SummaryResult
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SummaryResult"/> class.
    /// </summary>
    /// <param name="data">The tag values with the currency IB reported for each tag.</param>
    /// <param name="accountId">The real IB account identifier reported by the callback.</param>
    public SummaryResult(Dictionary<string, (string value, string currency)> data, string accountId)
    {
        Data = data;
        AccountId = accountId;
    }

    /// <summary>
    /// Gets the tag values with the currency IB reported for each tag.
    /// </summary>
    public Dictionary<string, (string value, string currency)> Data { get; }

    /// <summary>
    /// Gets the real IB account identifier reported by the callback.
    /// </summary>
    public string AccountId { get; }
}
