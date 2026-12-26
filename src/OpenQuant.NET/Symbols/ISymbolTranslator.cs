using OpenQuant.Symbols;

namespace OpenQuant.Symbols;

/// <summary>
/// Combines <see cref="IYahooSymbolTranslator"/> and <see cref="IIbContractTranslator"/>
/// into a single translator interface that covers both Yahoo Finance and Interactive Brokers.
/// </summary>
public interface ISymbolTranslator : IYahooSymbolTranslator, IIbContractTranslator
{
}
