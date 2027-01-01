using System.Text.RegularExpressions;

namespace OpenQuant.Symbols;

/// <summary>
/// An immutable, validated representation of a financial instrument's ticker or listing symbol.
///
/// <para>
/// The canonical form normalizes the root to uppercase and carries optional metadata such as
/// currency and exchange MIC. Validation is performed in the constructor and throws
/// <see cref="ArgumentException"/> for invalid input.
/// </para>
/// <para>
/// This type represents ticker/listing symbols only (e.g. <c>"MSFT"</c>, <c>"BRK.B"</c>,
/// <c>"EUR.USD"</c>). Product and contract terms (asset class, expiration, strike, right,
/// multiplier) belong on <see cref="CanonicalInstrument"/>, which composes a
/// <see cref="CanonicalSymbol"/>.
/// </para>
/// </summary>
public sealed record CanonicalSymbol
{
    private static readonly Regex CurrencyPattern = new("^[A-Za-z]{3}$", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    private static readonly Regex MicPattern = new("^[A-Za-z0-9]{4}$", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Initializes a new instance of the <see cref="CanonicalSymbol"/> class.
    /// </summary>
    /// <param name="root">The underlying ticker root (e.g., "AAPL", "BRK.B", "EUR.USD"). Trimmed and uppercased.</param>
    /// <param name="currency">The ISO 4217 currency code (exactly 3 ASCII letters), or <c>null</c>.</param>
    /// <param name="exchangeMic">The ISO 10383 MIC of the primary exchange (exactly 4 letters/digits), or <c>null</c>.</param>
    /// <exception cref="ArgumentException">Thrown when any argument fails validation.</exception>
    public CanonicalSymbol(
        string root,
        string? currency = null,
        string? exchangeMic = null)
    {
        // Validate and normalize root.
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

        Root = normalizedRoot;
        Currency = normalizedCurrency;
        ExchangeMic = normalizedMic;
    }

    /// <summary>Gets the normalized underlying ticker root (trimmed and uppercased).</summary>
    public string Root { get; }

    /// <summary>
    /// Gets the ISO 4217 currency code (exactly 3 uppercase ASCII letters), or <c>null</c>.
    /// </summary>
    public string? Currency { get; }

    /// <summary>
    /// Gets the ISO 10383 MIC of the primary exchange (exactly 4 uppercase ASCII letters or digits),
    /// or <c>null</c> for the home/default listing.
    /// </summary>
    public string? ExchangeMic { get; }
}
