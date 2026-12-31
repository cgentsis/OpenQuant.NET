namespace OpenQuant.Models;

/// <summary>
/// A single option contract's premium snapshot returned by an <see cref="IOptionsProvider"/>.
/// </summary>
public sealed record OptionQuote
{
    /// <summary>
    /// Initializes a new instance of the <see cref="OptionQuote"/> class.
    /// </summary>
    /// <param name="symbol">The underlying ticker symbol (e.g. "AAPL").</param>
    /// <param name="contractId">The provider-specific contract identifier. For Yahoo Finance this is the
    /// <c>contractSymbol</c> string; for Interactive Brokers this is the <c>conId</c>.</param>
    /// <param name="strike">The option strike price.</param>
    /// <param name="expiry">The option expiration date.</param>
    /// <param name="right">Whether this is a call or put option.</param>
    /// <param name="bid">The current bid price, or <c>null</c> when unavailable.</param>
    /// <param name="ask">The current ask price, or <c>null</c> when unavailable.</param>
    /// <param name="last">The last traded price, or <c>null</c> when unavailable.</param>
    public OptionQuote(
        string symbol,
        string contractId,
        double strike,
        DateTime expiry,
        OptionRight right,
        double? bid,
        double? ask,
        double? last)
    {
        Symbol = symbol;
        ContractId = contractId;
        Strike = strike;
        Expiry = expiry;
        Right = right;
        Bid = bid;
        Ask = ask;
        Last = last;
    }

    /// <summary>
    /// Gets the underlying ticker symbol (e.g. "AAPL").
    /// </summary>
    public string Symbol { get; }

    /// <summary>
    /// Gets the provider-specific contract identifier. For Yahoo Finance this is the
    /// <c>contractSymbol</c> string; for Interactive Brokers this is the <c>conId</c>.
    /// </summary>
    public string ContractId { get; }

    /// <summary>
    /// Gets the option strike price.
    /// </summary>
    public double Strike { get; }

    /// <summary>
    /// Gets the option expiration date.
    /// </summary>
    public DateTime Expiry { get; }

    /// <summary>
    /// Gets the option side (call or put).
    /// </summary>
    public OptionRight Right { get; }

    /// <summary>
    /// Gets the current bid price, or <c>null</c> when unavailable.
    /// A missing tick is <c>null</c>, never a fabricated zero.
    /// </summary>
    public double? Bid { get; }

    /// <summary>
    /// Gets the current ask price, or <c>null</c> when unavailable.
    /// A missing tick is <c>null</c>, never a fabricated zero.
    /// </summary>
    public double? Ask { get; }

    /// <summary>
    /// Gets the last traded price, or <c>null</c> when unavailable.
    /// A missing tick is <c>null</c>, never a fabricated zero.
    /// </summary>
    public double? Last { get; }
}
