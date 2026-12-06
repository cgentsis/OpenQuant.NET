namespace OpenQuant.Models;

/// <summary>
/// Summary information for an Interactive Brokers account.
/// </summary>
public sealed record AccountSummary
{
    /// <summary>Gets the account identifier.</summary>
    public required string AccountId { get; init; }

    /// <summary>Gets the net liquidation value (total account equity).</summary>
    public required decimal NetLiquidation { get; init; }

    /// <summary>Gets the cash balance available for trading.</summary>
    public required decimal CashBalance { get; init; }

    /// <summary>Gets the buying power (maximum amount that can be used to buy securities).</summary>
    public required decimal BuyingPower { get; init; }

    /// <summary>Gets the total cash value across all currencies.</summary>
    public required decimal TotalCashValue { get; init; }

    /// <summary>Gets the account currency (e.g., "USD").</summary>
    public required string Currency { get; init; }
}
