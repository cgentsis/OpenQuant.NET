namespace OpenQuant.Models;

/// <summary>
/// Represents an executed trade (filled order) from Interactive Brokers.
/// </summary>
public sealed record Trade
{
    /// <summary>Gets the trade identifier assigned by IB.</summary>
    public required int TradeId { get; init; }

    /// <summary>Gets the raw execution ID from Interactive Brokers (e.g., "ABC123456").</summary>
    public required string ExecId { get; init; }

    /// <summary>Gets the Interactive Brokers account identifier for this execution, or an empty string when IB did not report one.</summary>
    public required string AccountId { get; init; }

    /// <summary>Gets the ticker symbol for the trade.</summary>
    public required string Symbol { get; init; }

    /// <summary>Gets the quantity filled.</summary>
    public required decimal Quantity { get; init; }

    /// <summary>Gets the execution price.</summary>
    public required decimal Price { get; init; }

    /// <summary>
    /// Gets the TWS-local execution timestamp, or <c>null</c> when IB sent an unrecognised value.
    /// IB does not send an offset; the value assumes TWS and the host share the same local timezone.
    /// </summary>
    public DateTimeOffset? ExecutionTime { get; init; }

    /// <summary>Gets the raw IB execution side: <c>BOT</c> for buys, <c>SLD</c> for sells, or <c>Unknown</c>.</summary>
    public required string Side { get; init; }

    /// <summary>Gets the contract identity and option-specific fields that disambiguate distinct instruments sharing the same root symbol.</summary>
    public required Instrument Instrument { get; init; }
}
