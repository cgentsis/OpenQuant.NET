namespace OpenQuant.Models;

/// <summary>
/// Represents a single position holding in a portfolio.
/// </summary>
public sealed record PortfolioHolding
{
    /// <summary>Gets the ticker symbol for the holding.</summary>
    public required string Symbol { get; init; }

    /// <summary>Gets the quantity (number of shares/contracts) held.</summary>
    public required decimal Quantity { get; init; }

    /// <summary>Gets the average price at which the position was acquired.</summary>
    public required decimal AveragePrice { get; init; }

    /// <summary>Gets the current market price of the instrument.</summary>
    public required decimal MarketPrice { get; init; }

    /// <summary>Gets the unrealized profit or loss for the position.</summary>
    public required decimal UnrealizedPnL { get; init; }

    /// <summary>Gets the realized profit or loss for the position.</summary>
    public required decimal RealizedPnL { get; init; }

    /// <summary>Gets the currency of the holding (e.g., "USD").</summary>
    public required string Currency { get; init; }

    /// <summary>Gets the Interactive Brokers account identifier for this holding.</summary>
    public required string AccountId { get; init; }

    /// <summary>Gets the contract identity and option-specific fields that disambiguate distinct instruments sharing the same root symbol.</summary>
    public required Instrument Instrument { get; init; }
}
