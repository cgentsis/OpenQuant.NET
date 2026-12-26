using OpenQuant.Symbols;

namespace OpenQuant.Symbols;

/// <summary>
/// Defines the contract for translating between <see cref="CanonicalSymbol"/> values
/// and Yahoo Finance ticker symbols.
/// </summary>
public interface IYahooSymbolTranslator
{
    /// <summary>
    /// Converts a <see cref="CanonicalSymbol"/> to its Yahoo Finance ticker representation.
    /// </summary>
    /// <param name="symbol">The canonical symbol to convert.</param>
    /// <returns>The Yahoo Finance ticker string.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="symbol"/> is <c>null</c>.</exception>
    /// <exception cref="SymbolTranslationException">
    /// Thrown when the symbol cannot be mapped to a Yahoo Finance ticker (for example,
    /// options, which Yahoo does not support via its chart API).
    /// </exception>
    string ToYahooSymbol(CanonicalSymbol symbol);

    /// <summary>
    /// Parses a Yahoo Finance ticker string and returns the corresponding <see cref="CanonicalSymbol"/>.
    /// </summary>
    /// <param name="symbol">The Yahoo Finance ticker string.</param>
    /// <returns>The parsed canonical symbol.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="symbol"/> is <c>null</c>.</exception>
    /// <exception cref="SymbolTranslationException">
    /// Thrown when the ticker string cannot be mapped to a known canonical symbol
    /// (for example, an unmapped index or an unsupported asset class).
    /// </exception>
    CanonicalSymbol FromYahooSymbol(string symbol);
}
