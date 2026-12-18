namespace OpenQuant.Models;

/// <summary>
/// Contract identity and option-specific fields carried from an Interactive Brokers
/// <c>Contract</c> object. The root <see cref="PortfolioHolding.Symbol"/>,
/// <see cref="OpenOrder.Symbol"/>, or <see cref="Trade.Symbol"/> identifies the
/// underlying; this record disambiguates distinct instruments (for example, separate
/// option contracts on the same underlying).
///
/// For options and futures contracts — including covered calls — the following fields
/// are critical:
/// <list type="bullet">
///   <item><description><see cref="Right"/>: "C" for call, "P" for put.</description></item>
///   <item><description><see cref="Strike"/>: The option's strike price.</description></item>
///   <item><description><see cref="LastTradeDateOrContractMonth"/>: Expiration date
///       (e.g., "20270115"). For equity options, this is the last trading day;
///       for index options and futures, it is the contract month.</description></item>
///   <item><description><see cref="Multiplier"/>: Contract multiplier (e.g., "100"
///       for equity options means each point of underlying price movement equals
///       $100 per contract).</description></item>
///   <item><description><see cref="TradingClass"/>: The trading class (e.g., "MINI"
///       for S&amp;P Mini index options). Useful for disambiguating contracts that
///       share the same symbol across different trading classes or contract months.</description></item>
/// </list>
/// </summary>
public sealed record Instrument
{
    /// <summary>Gets the security type (e.g. "STK", "OPT", "FUT").</summary>
    public required string SecurityType { get; init; }

    /// <summary>Gets the Interactive Brokers contract identifier.</summary>
    public required int ConId { get; init; }

    /// <summary>Gets the local symbol assigned by the exchange (e.g. the full option chain string).</summary>
    public required string LocalSymbol { get; init; }

    /// <summary>Gets the exchange or destination for the contract.</summary>
    public required string Exchange { get; init; }

    /// <summary>Gets the option/future last trade date or contract month (e.g. "20270115"), or <c>null</c> when not applicable.</summary>
    public string? LastTradeDateOrContractMonth { get; init; }

    /// <summary>Gets the option strike price, or <c>null</c> when not applicable.</summary>
    public decimal? Strike { get; init; }

    /// <summary>Gets the option right ("C" for call, "P" for put), or <c>null</c> when not applicable.</summary>
    public string? Right { get; init; }

    /// <summary>Gets the contract multiplier (e.g. "100" for equity options), or <c>null</c> when not applicable.</summary>
    public string? Multiplier { get; init; }

    /// <summary>Gets the currency of the instrument (e.g. "USD", "EUR"), or <c>null</c> when not set.</summary>
    public string? Currency { get; init; }

    /// <summary>Gets the trading class for this contract (e.g. "MINI"). Useful for futures and index options that share the same symbol across different contract months.</summary>
    public string? TradingClass { get; init; }

    /// <summary>Gets the primary exchange identifier (e.g. "ARCA", "SMART"). Helps disambiguate underlyings given the API has no underlying-conid property.</summary>
    public string? PrimaryExchange { get; init; }

    /// <summary>
    /// Gets the contract identifier of the underlying security when the broker reports one.
    /// The <c>IBApi.Contract</c> type in OpenTws.IbApi 9.79.1 does not expose this value, so it is
    /// <c>null</c> for data read through this library; <c>0</c> is never used as a placeholder.
    /// </summary>
    public int? UnderlyingConId { get; init; }
}
