namespace OpenQuant.Models;

/// <summary>
/// Represents a single execution fill (lot) reported by Interactive Brokers.
///
/// Unlike <see cref="PortfolioHolding"/>, which aggregates positions per contract,
/// and <see cref="Trade"/>, which presents a simplified view of a fill,
/// <see cref="ExecutionFill"/> exposes the complete per-fill detail from the IB API:
/// every partial fill, correction, or leg of a combo order appears as its own record.
///
/// Each execution may also carry a <see cref="Commission"/> and <see cref="RealizedPnL"/>
/// from the associated commission report. The <see cref="ExecId"/> is the unique key
/// for a single fill; multiple fills on the same order share the same <see cref="OrderId"/>
/// but have distinct <see cref="ExecId"/> values.
///
/// Commission reports are correlated by <see cref="ExecId"/>. A report that arrives before its
/// fill is buffered and applied when the fill is received; an unmatched report is retained for a
/// later response with the same <see cref="ExecId"/> and is discarded when the client is disposed.
///
/// <para>
/// Note: These are <em>execution fills</em>, not tax lots. IB's TaxLotHistory API (available
/// via <c>reqTaxLots</c> in API v9.73+) is a separate mechanism for retrieving tax-lot-level
/// cost basis data. Execution fills represent what actually traded; tax lots represent how the
/// broker has allocated cost basis for tax reporting purposes. They may diverge.
/// </para>
/// </summary>
public sealed record ExecutionFill
{
    /// <summary>Gets the API client's order identifier assigned by IB.</summary>
    public required int OrderId { get; init; }

    /// <summary>Gets the TWS order identifier (unique per order instance).</summary>
    public required int PermId { get; init; }

    /// <summary>Gets the API client identifier that placed the originating order.</summary>
    public required int ClientId { get; init; }

    /// <summary>Gets the unique execution identifier. Each partial fill or correction has its own ExecId.</summary>
    public required string ExecId { get; init; }

    /// <summary>
    /// Gets the TWS-local time when the execution occurred, or <c>null</c> when IB sent an
    /// unrecognised timestamp. IB does not send an offset; the value assumes TWS and the host
    /// share the same local timezone.
    /// </summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary>Gets the account to which the order was allocated.</summary>
    public required string Account { get; init; }

    /// <summary>Gets the exchange or destination where the execution took place.</summary>
    public required string Exchange { get; init; }

    /// <summary>Gets the side of the execution ("BOT" for buy, "SLD" for sell).</summary>
    public required string Side { get; init; }

    /// <summary>Gets the number of shares or contracts filled in this execution.</summary>
    public required decimal Quantity { get; init; }

    /// <summary>Gets the execution price, excluding commissions.</summary>
    public required decimal Price { get; init; }

    /// <summary>Gets the cumulative quantity across all fills for this order.</summary>
    public required decimal CumulativeQuantity { get; init; }

    /// <summary>Gets the average price across all fills for this order (excludes commissions).</summary>
    public required decimal AveragePrice { get; init; }

    /// <summary>Gets the ticker symbol for the executed contract.</summary>
    public required string Symbol { get; init; }

    /// <summary>Gets the contract identity and option-specific fields that disambiguate distinct instruments sharing the same root symbol.</summary>
    public required Instrument Instrument { get; init; }

    /// <summary>Gets the commission cost charged for this execution, or zero when no report was received.</summary>
    public decimal Commission { get; init; }

    /// <summary>Gets the currency in which the commission is reported.</summary>
    public string CommissionCurrency { get; init; } = string.Empty;

    /// <summary>Gets the realized profit or loss associated with this execution's commission report.</summary>
    public decimal RealizedPnL { get; init; }

    /// <summary>Gets the income return (yield) from the commission report, or 0 when not available.</summary>
    public decimal Yield { get; init; }

    /// <summary>Gets the yield redemption date in yyyymmdd format, or 0 when not available.</summary>
    public int YieldRedemptionDate { get; init; }

    /// <summary>Gets the model code associated with the order, or an empty string when not set.</summary>
    public required string ModelCode { get; init; }

    /// <summary>Gets the user-customizable order reference, or an empty string when not set.</summary>
    public required string OrderReference { get; init; }

    /// <summary>Gets the economic value rule name and optional argument (e.g. "aussieBond:YearsToExpiration=3"), or null when not set.</summary>
    public string? EconomicValueRule { get; init; }

    /// <summary>Gets the approximate market-value sensitivity per 1-point price move, or 0 when not set.</summary>
    public required double EconomicValueMultiplier { get; init; }

    /// <summary>Gets the liquidity type of the execution (e.g. "A" for aggressor, "P" for passive), or an empty string when not set.</summary>
    public required string LastLiquidity { get; init; }
}
