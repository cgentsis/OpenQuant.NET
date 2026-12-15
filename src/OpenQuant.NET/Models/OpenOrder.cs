namespace OpenQuant.Models;

/// <summary>
/// Represents an open order placed through Interactive Brokers.
/// </summary>
public sealed record OpenOrder
{
    /// <summary>Gets the order identifier assigned by IB.</summary>
    public required int OrderId { get; init; }

    /// <summary>Gets the ticker symbol for the order.</summary>
    public required string Symbol { get; init; }

    /// <summary>Gets the total quantity requested.</summary>
    public required decimal Quantity { get; init; }

    /// <summary>Gets the limit price if the order is a limit order; otherwise null.</summary>
    public decimal? LimitPrice { get; init; }

    /// <summary>Gets the order status (e.g., "Submitted", "Filled").</summary>
    public required string Status { get; init; }

    /// <summary>Gets the timestamp when the order was submitted.</summary>
    public required DateTimeOffset SubmittedAt { get; init; }

    /// <summary>Gets the contract identity and option-specific fields that disambiguate distinct instruments sharing the same root symbol.</summary>
    public required Instrument Instrument { get; init; }
}
