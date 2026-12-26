using IBApi;
using OpenQuant.Symbols;

namespace OpenQuant.Symbols;

/// <summary>
/// Defines the contract for translating between <see cref="CanonicalSymbol"/> values
/// and Interactive Brokers <see cref="Contract"/> objects.
/// </summary>
public interface IIbContractTranslator
{
    /// <summary>
    /// Converts a <see cref="CanonicalSymbol"/> to an Interactive Brokers <see cref="Contract"/>.
    /// </summary>
    /// <param name="symbol">The canonical symbol to convert.</param>
    /// <returns>An <see cref="Contract"/> configured for the given canonical symbol.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="symbol"/> is <c>null</c>.</exception>
    Contract ToIbContract(CanonicalSymbol symbol);

    /// <summary>
    /// Parses an Interactive Brokers <see cref="Contract"/> and returns the corresponding <see cref="CanonicalSymbol"/>.
    /// </summary>
    /// <param name="contract">The IB contract to parse.</param>
    /// <returns>The parsed canonical symbol.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="contract"/> is <c>null</c>.</exception>
    /// <exception cref="SymbolTranslationException">
    /// Thrown when the contract cannot be mapped to a known canonical symbol
    /// (for example, an unknown security type or an unmapped exchange).
    /// </exception>
    CanonicalSymbol FromIbContract(Contract contract);
}
