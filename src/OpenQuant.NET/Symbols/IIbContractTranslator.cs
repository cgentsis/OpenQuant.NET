using IBApi;

namespace OpenQuant.Symbols;

/// <summary>
/// Defines the contract for translating between <see cref="CanonicalInstrument"/> values
/// and Interactive Brokers <see cref="Contract"/> objects.
/// </summary>
public interface IIbContractTranslator
{
    /// <summary>
    /// Converts a <see cref="CanonicalInstrument"/> to an Interactive Brokers <see cref="Contract"/>.
    /// </summary>
    /// <param name="instrument">The canonical instrument to convert.</param>
    /// <returns>An <see cref="Contract"/> configured for the given canonical instrument.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="instrument"/> is <c>null</c>.</exception>
    /// <exception cref="SymbolTranslationException">
    /// Thrown when the instrument cannot be mapped to an Interactive Brokers contract (for example,
    /// an unsupported exchange MIC or an unmapped index/future root).
    /// </exception>
    Contract ToIbContract(CanonicalInstrument instrument);

    /// <summary>
    /// Parses an Interactive Brokers <see cref="Contract"/> and returns the corresponding <see cref="CanonicalInstrument"/>.
    /// </summary>
    /// <param name="contract">The IB contract to parse.</param>
    /// <returns>The parsed canonical instrument; use <see cref="CanonicalInstrument.Symbol"/> to extract the ticker-only <see cref="CanonicalSymbol"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="contract"/> is <c>null</c>.</exception>
    /// <exception cref="SymbolTranslationException">
    /// Thrown when the contract cannot be mapped to a known canonical instrument
    /// (for example, an unknown security type or an unmapped exchange).
    /// </exception>
    CanonicalInstrument FromIbContract(Contract contract);
}
