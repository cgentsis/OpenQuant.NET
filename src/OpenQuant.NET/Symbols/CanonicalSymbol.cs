using System.Text.RegularExpressions;
using OpenQuant.Models;

namespace OpenQuant.Symbols;

/// <summary>
/// An immutable, validated representation of a financial instrument's canonical symbol.
///
/// <para>
/// The canonical form normalizes the underlying root to uppercase and carries
/// optional metadata such as currency, exchange MIC, and derivative-specific
/// fields (expiration, strike, right, multiplier). Validation is performed
/// in the constructor and throws <see cref="ArgumentException"/> for invalid input.
/// </para>
/// </summary>
public sealed record CanonicalSymbol
{
    private static readonly Regex CurrencyPattern = new("^[A-Za-z]{3}$", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    private static readonly Regex MicPattern = new("^[A-Za-z0-9]{4}$", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Initializes a new instance of the <see cref="CanonicalSymbol"/> class.
    /// </summary>
    /// <param name="root">The underlying ticker root (e.g., "AAPL", "BRK.B", "SPX"). Trimmed and uppercased.</param>
    /// <param name="assetClass">The instrument category. Defaults to <see cref="AssetClass.Stock"/>.</param>
    /// <param name="currency">The ISO 4217 currency code (exactly 3 ASCII letters), or <c>null</c>.</param>
    /// <param name="exchangeMic">The ISO 10383 MIC of the primary exchange (exactly 4 letters/digits), or <c>null</c>.</param>
    /// <param name="expiration">The contract expiration date for options and futures, or <c>null</c>.</param>
    /// <param name="strike">The strike price for options (must be positive), or <c>null</c>.</param>
    /// <param name="right">The option right (call or put), or <c>null</c>.</param>
    /// <param name="multiplier">The contract multiplier (e.g., "100" for equity options), or <c>null</c>.</param>
    /// <exception cref="ArgumentException">Thrown when any argument fails validation.</exception>
    public CanonicalSymbol(
        string root,
        AssetClass assetClass = AssetClass.Stock,
        string? currency = null,
        string? exchangeMic = null,
        DateOnly? expiration = null,
        decimal? strike = null,
        Models.OptionRight? right = null,
        string? multiplier = null)
    {
        // Validate and normalize asset class enum value.
        if (!Enum.IsDefined(typeof(AssetClass), assetClass))
        {
            throw new ArgumentException("Invalid AssetClass value.", nameof(assetClass));
        }

        // Validate and normalize option right enum value.
        if (right is not null && !Enum.IsDefined(typeof(Models.OptionRight), right.Value))
        {
            throw new ArgumentException("Invalid OptionRight value.", nameof(right));
        }

        // Validate root: must not be null, empty, or whitespace.
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        var normalizedRoot = root.Trim().ToUpperInvariant();

        // Reject roots containing internal whitespace (only '.' is allowed for class shares).
        if (normalizedRoot.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException("Root must not contain whitespace.", nameof(root));
        }

        // Validate and normalize currency.
        var normalizedCurrency = currency;
        if (normalizedCurrency is not null)
        {
            normalizedCurrency = normalizedCurrency.Trim().ToUpperInvariant();
            if (!CurrencyPattern.IsMatch(normalizedCurrency))
            {
                throw new ArgumentException("Currency must be exactly 3 ASCII letters.", nameof(currency));
            }
        }

        // Validate and normalize exchange MIC.
        var normalizedMic = exchangeMic;
        if (normalizedMic is not null)
        {
            normalizedMic = normalizedMic.Trim().ToUpperInvariant();
            if (!MicPattern.IsMatch(normalizedMic))
            {
                throw new ArgumentException("Exchange MIC must be exactly 4 ASCII letters or digits.", nameof(exchangeMic));
            }
        }

        // Validate derivative-specific requirements per asset class.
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

                break;

            case AssetClass.Future:
                // Expiration is optional here: Yahoo continuous futures (e.g., "ES=F") do not encode
                // an expiration date. It becomes required when translating to an IB contract, where
                // ToIbFuture will fail fast if Expiration is null.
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

        Root = normalizedRoot;
        AssetClass = assetClass;
        Currency = normalizedCurrency;
        ExchangeMic = normalizedMic;
        Expiration = expiration;
        Strike = strike;
        Right = right;
        Multiplier = multiplier;
    }

    /// <summary>Gets the normalized underlying ticker root (trimmed and uppercased).</summary>
    public string Root { get; }

    /// <summary>Gets the instrument category.</summary>
    public AssetClass AssetClass { get; }

    /// <summary>Gets the ISO 4217 currency code (exactly 3 uppercase ASCII letters), or <c>null</c>.</summary>
    public string? Currency { get; }

    /// <summary>
    /// Gets the ISO 10383 MIC of the primary exchange (exactly 4 uppercase ASCII letters or digits),
    /// or <c>null</c> for the home/default listing.
    /// </summary>
    public string? ExchangeMic { get; }

    /// <summary>Gets the contract expiration date for options and futures, or <c>null</c>.</summary>
    public DateOnly? Expiration { get; }

    /// <summary>Gets the strike price for options (must be positive), or <c>null</c>.</summary>
    public decimal? Strike { get; }

    /// <summary>Gets the option right (call or put), or <c>null</c>.</summary>
    public Models.OptionRight? Right { get; }

    /// <summary>Gets the contract multiplier (e.g., "100" for equity options), or <c>null</c>.</summary>
    public string? Multiplier { get; }
}
