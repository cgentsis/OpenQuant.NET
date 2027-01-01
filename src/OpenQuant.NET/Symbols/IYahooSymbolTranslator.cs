namespace OpenQuant.Symbols;

/// <summary>
/// Defines the contract for translating between <see cref="CanonicalInstrument"/> values
/// and Yahoo Finance ticker symbols.
/// </summary>
public interface IYahooSymbolTranslator
{
    /// <summary>
    /// Converts a <see cref="CanonicalInstrument"/> to its Yahoo Finance ticker representation.
    /// </summary>
    /// <param name="instrument">The canonical instrument to convert.</param>
    /// <returns>The Yahoo Finance ticker string.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="instrument"/> is <c>null</c>.</exception>
    /// <exception cref="SymbolTranslationException">
    /// Thrown when the instrument cannot be mapped to a Yahoo Finance ticker (for example,
    /// options, which Yahoo does not support via its chart API).
    /// </exception>
    string ToYahooSymbol(CanonicalInstrument instrument);

    /// <summary>
    /// Parses a Yahoo Finance ticker string and returns the corresponding <see cref="CanonicalInstrument"/>.
    /// </summary>
    /// <param name="symbol">The Yahoo Finance ticker string.</param>
    /// <returns>The parsed canonical instrument; use <see cref="CanonicalInstrument.Symbol"/> to extract the ticker-only <see cref="CanonicalSymbol"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="symbol"/> is <c>null</c>.</exception>
    /// <exception cref="SymbolTranslationException">
    /// Thrown when the ticker string cannot be mapped to a known canonical instrument
    /// (for example, an unmapped index or an unsupported asset class).
    /// </exception>
    CanonicalInstrument FromYahooSymbol(string symbol);
}
