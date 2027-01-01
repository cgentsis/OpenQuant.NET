using System.Globalization;
using System.Text.RegularExpressions;
using OpenQuant.Models;

namespace OpenQuant.Symbols;

/// <summary>
/// An immutable, validated representation of a financial instrument composed of a ticker
/// <see cref="CanonicalSymbol"/> and product/contract terms (asset class, expiration, strike,
/// right, multiplier).
///
/// <para>
/// The convenience constructor accepts a root ticker string along with optional asset class,
/// currency, exchange MIC, and contract terms. The composition constructor accepts a
/// <see cref="CanonicalSymbol"/> alongside asset class and contract terms, enabling shared
/// symbol instances across multiple instruments.
/// </para>
/// <para>
/// <strong>Pass-through properties:</strong> <see cref="Root"/>, <see cref="Currency"/>, and
/// <see cref="ExchangeMic"/> mirror <see cref="Symbol"/> and are excluded from value equality
/// (record equality compares <see cref="Symbol"/>, <see cref="AssetClass"/>, <see cref="Expiration"/>,
/// <see cref="Strike"/>, <see cref="Right"/>, and <see cref="Multiplier"/>).
/// </para>
/// <para>
/// Properties are get-only — construct a new <see cref="CanonicalInstrument"/> to change a value.
/// </para>
/// </summary>
public sealed record CanonicalInstrument
{
    private static readonly Regex ForexRootPattern = new("^[A-Z]{3}\\.[A-Z]{3}$", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    private static readonly Regex CryptoRootPattern = new("^[A-Z0-9]{2,6}\\.[A-Z]{3}$", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Initializes a new instance of the <see cref="CanonicalInstrument"/> class from a root ticker,
    /// currency, and exchange MIC qualifiers along with asset class and contract terms.
    /// </summary>
    /// <param name="root">The underlying ticker root (e.g., "AAPL", "BRK.B", "ES").</param>
    /// <param name="assetClass">The instrument category. Defaults to <see cref="AssetClass.Stock"/>.</param>
    /// <param name="currency">The ISO 4217 currency code (exactly 3 ASCII letters), or <c>null</c>.</param>
    /// <param name="exchangeMic">The ISO 10383 MIC of the primary exchange (exactly 4 letters/digits), or <c>null</c>.</param>
    /// <param name="expiration">The contract expiration date for options and futures, or <c>null</c>.</param>
    /// <param name="strike">The strike price for options (must be positive), or <c>null</c>.</param>
    /// <param name="right">The option right (call or put), or <c>null</c>.</param>
    /// <param name="multiplier">The contract multiplier (e.g., "100" for equity options).
    /// Only allowed for <see cref="AssetClass.Option"/>; must be a positive numeric string when provided.
    /// Defaults to <c>"100"</c> when translating to an IB contract.</param>
    /// <exception cref="ArgumentException">Thrown when any argument fails validation.</exception>
    public CanonicalInstrument(
        string root,
        AssetClass assetClass = AssetClass.Stock,
        string? currency = null,
        string? exchangeMic = null,
        DateOnly? expiration = null,
        decimal? strike = null,
        OptionRight? right = null,
        string? multiplier = null)
        : this(new CanonicalSymbol(root, currency, exchangeMic), assetClass, expiration, strike, right, multiplier)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CanonicalInstrument"/> class by composing
    /// a <see cref="CanonicalSymbol"/> (ticker, currency, exchange MIC) with an <see cref="AssetClass"/>
    /// and contract terms.
    /// </summary>
    /// <param name="symbol">The ticker symbol (e.g., "AAPL", "BRK.B", "EUR.USD").</param>
    /// <param name="assetClass">The instrument category. Defaults to <see cref="AssetClass.Stock"/>.</param>
    /// <param name="expiration">The contract expiration date for options and futures, or <c>null</c>.</param>
    /// <param name="strike">The strike price for options (must be positive), or <c>null</c>.</param>
    /// <param name="right">The option right (call or put), or <c>null</c>.</param>
    /// <param name="multiplier">The contract multiplier (e.g., "100" for equity options).
    /// Only allowed for <see cref="AssetClass.Option"/>; must be a positive numeric string when provided.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="symbol"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when any argument fails validation.</exception>
    public CanonicalInstrument(
        CanonicalSymbol symbol,
        AssetClass assetClass = AssetClass.Stock,
        DateOnly? expiration = null,
        decimal? strike = null,
        OptionRight? right = null,
        string? multiplier = null)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        // Validate asset class enum value.
        if (!Enum.IsDefined(typeof(AssetClass), assetClass))
        {
            throw new ArgumentException("Invalid AssetClass value.", nameof(assetClass));
        }

        // Validate option right enum value.
        if (right is not null && !Enum.IsDefined(typeof(OptionRight), right.Value))
        {
            throw new ArgumentException("Invalid OptionRight value.", nameof(right));
        }

        // symbol.Root is already validated/normalized by CanonicalSymbol.
        var root = symbol.Root;
        var currency = symbol.Currency;

        // Normalize multiplier before the switch.
        var normalizedMultiplier = multiplier;
        if (normalizedMultiplier is not null)
        {
            normalizedMultiplier = normalizedMultiplier.Trim();
        }

        // Build effective symbol (Forex/Crypto may default Currency from root).
        var effectiveSymbol = symbol;

        switch (assetClass)
        {
            case AssetClass.Option:
                if (expiration is null)
                {
                    throw new ArgumentException("Expiration is required for Option contracts.", nameof(expiration));
                }

                if (strike is null)
                {
                    throw new ArgumentException("Strike is required for Option contracts.", nameof(strike));
                }

                if (strike <= 0m)
                {
                    throw new ArgumentException("Strike must be greater than 0 for Option contracts.", nameof(strike));
                }

                if (right is null)
                {
                    throw new ArgumentException("Right is required for Option contracts.", nameof(right));
                }

                // Multiplier is optional for options; when provided, must be positive numeric.
                if (normalizedMultiplier is not null
                    && (!decimal.TryParse(normalizedMultiplier, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var m) || m <= 0m))
                {
                    throw new ArgumentException(
                        "Multiplier must be a positive numeric value for Option contracts.",
                        nameof(multiplier));
                }

                break;

            case AssetClass.Future:
                // Expiration is optional: continuous futures (e.g., ES) do not encode an expiration.
                // Strike, right, and multiplier are not allowed for futures.
                if (strike is not null)
                {
                    throw new ArgumentException("Strike is not allowed for Future contracts.", nameof(strike));
                }

                if (right is not null)
                {
                    throw new ArgumentException("Right is not allowed for Future contracts.", nameof(right));
                }

                if (multiplier is not null)
                {
                    throw new ArgumentException("Multiplier is not allowed for Future contracts.", nameof(multiplier));
                }

                break;

            case AssetClass.Forex:
                // Forex: root must match BASE.QUOTE currency codes; currency defaults to quote if null.
                if (!ForexRootPattern.IsMatch(root))
                {
                    ThrowRootPatternMismatch("Forex", root, "in the format BASE.QUOTE with 3-letter currency codes (e.g., \"EUR.USD\")");
                }

                var forexQuote = root.Split('.')[1];
                if (currency is null)
                {
                    effectiveSymbol = new CanonicalSymbol(root, forexQuote, symbol.ExchangeMic);
                }
                else if (!string.Equals(currency, forexQuote, StringComparison.Ordinal))
                {
                    ThrowCurrencyMismatch("Forex", forexQuote, currency);
                }

                // Forex must not have derivative fields.
                if (expiration is not null)
                {
                    throw new ArgumentException("Expiration is not allowed for Forex contracts.", nameof(expiration));
                }

                if (strike is not null)
                {
                    throw new ArgumentException("Strike is not allowed for Forex contracts.", nameof(strike));
                }

                if (right is not null)
                {
                    throw new ArgumentException("Right is not allowed for Forex contracts.", nameof(right));
                }

                if (multiplier is not null)
                {
                    throw new ArgumentException("Multiplier is not allowed for Forex contracts.", nameof(multiplier));
                }

                break;

            case AssetClass.Crypto:
                // Crypto: root must be BASE.QUOTE with alphanumeric base and 3-letter currency quote; currency defaults to quote if null.
                if (!CryptoRootPattern.IsMatch(root))
                {
                    ThrowRootPatternMismatch("Crypto", root, "in the format BASE.QUOTE with a 2-6 character alphanumeric base and 3-letter currency quote (e.g., \"BTC.USD\", \"DOGE.USD\")");
                }

                var cryptoQuote = root.Split('.')[1];
                if (currency is null)
                {
                    effectiveSymbol = new CanonicalSymbol(root, cryptoQuote, symbol.ExchangeMic);
                }
                else if (!string.Equals(currency, cryptoQuote, StringComparison.Ordinal))
                {
                    ThrowCurrencyMismatch("Crypto", cryptoQuote, currency);
                }

                // Crypto must not have derivative fields.
                if (expiration is not null)
                {
                    throw new ArgumentException("Expiration is not allowed for Crypto contracts.", nameof(expiration));
                }

                if (strike is not null)
                {
                    throw new ArgumentException("Strike is not allowed for Crypto contracts.", nameof(strike));
                }

                if (right is not null)
                {
                    throw new ArgumentException("Right is not allowed for Crypto contracts.", nameof(right));
                }

                if (multiplier is not null)
                {
                    throw new ArgumentException("Multiplier is not allowed for Crypto contracts.", nameof(multiplier));
                }

                break;

            default:
                // Non-derivative asset classes must not have derivative fields set.
                if (expiration is not null)
                {
                    throw new ArgumentException($"Expiration is not allowed for {assetClass} contracts.", nameof(expiration));
                }

                if (strike is not null)
                {
                    throw new ArgumentException($"Strike is not allowed for {assetClass} contracts.", nameof(strike));
                }

                if (right is not null)
                {
                    throw new ArgumentException($"Right is not allowed for {assetClass} contracts.", nameof(right));
                }

                if (multiplier is not null)
                {
                    throw new ArgumentException($"Multiplier is not allowed for {assetClass} contracts.", nameof(multiplier));
                }

                break;
        }

        Symbol = effectiveSymbol;
        AssetClass = assetClass;
        Expiration = expiration;
        Strike = strike;
        Right = right;
        Multiplier = normalizedMultiplier;
    }

    /// <summary>Gets the ticker symbol (root, optional currency, optional exchange MIC).</summary>
    public CanonicalSymbol Symbol { get; }

    /// <summary>Gets the instrument category.</summary>
    public AssetClass AssetClass { get; }

    /// <summary>Gets the contract expiration date for options and futures, or <c>null</c>.</summary>
    public DateOnly? Expiration { get; }

    /// <summary>Gets the strike price for options (must be positive), or <c>null</c>.</summary>
    public decimal? Strike { get; }

    /// <summary>Gets the option right (call or put), or <c>null</c>.</summary>
    public OptionRight? Right { get; }

    /// <summary>
    /// Gets the contract multiplier (e.g., "100" for equity options).
    /// Only allowed for <see cref="AssetClass.Option"/>; positive numeric string when set.
    /// </summary>
    public string? Multiplier { get; }

    /// <summary>
    /// Gets the normalized underlying ticker root (mirrors <see cref="Symbol.Root"/> and is
    /// excluded from value equality).
    /// </summary>
    public string Root => Symbol.Root;

    /// <summary>
    /// Gets the currency (mirrors <see cref="Symbol.Currency"/> and is excluded from value equality).
    /// </summary>
    public string? Currency => Symbol.Currency;

    /// <summary>
    /// Gets the exchange MIC (mirrors <see cref="Symbol.ExchangeMic"/> and is excluded from value equality).
    /// </summary>
    public string? ExchangeMic => Symbol.ExchangeMic;

    private static void ThrowRootPatternMismatch(string assetClass, string root, string expectedDescription)
    {
        throw new ArgumentException(
            $"{assetClass} root must be {expectedDescription}, got '{root}'.",
            nameof(root));
    }

    private static void ThrowCurrencyMismatch(string assetClass, string expectedQuote, string currency)
    {
        throw new ArgumentException(
            $"Currency must equal the quote part of the root for {assetClass} ('{expectedQuote}'), got '{currency}'.",
            nameof(currency));
    }
}
