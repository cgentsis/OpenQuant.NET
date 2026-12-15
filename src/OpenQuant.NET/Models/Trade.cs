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

    /// <summary>Gets the ticker symbol for the trade.</summary>
    public required string Symbol { get; init; }

    /// <summary>Gets the quantity filled.</summary>
    public required decimal Quantity { get; init; }

    /// <summary>Gets the execution price.</summary>
    public required decimal Price { get; init; }

    /// <summary>Gets the timestamp of the execution.</summary>
    public required DateTimeOffset ExecutionTime { get; init; }

    /// <summary>Gets the side of the trade ("Buy" or "Sell").</summary>
    public required string Side { get; init; }

    /// <summary>Gets the contract identity and option-specific fields that disambiguate distinct instruments sharing the same root symbol.</summary>
    public required Instrument Instrument { get; init; }
}
