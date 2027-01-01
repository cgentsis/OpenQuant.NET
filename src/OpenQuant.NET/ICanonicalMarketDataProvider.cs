using OpenQuant.Models;
using OpenQuant.Symbols;

namespace OpenQuant;

/// <summary>
/// Extends <see cref="IMarketDataProvider"/> with overloads that accept a <see cref="CanonicalInstrument"/>,
/// enabling provider-neutral symbol resolution via an injected <see cref="ISymbolTranslator"/>.
/// A <see cref="CanonicalInstrument"/> composes a ticker <see cref="CanonicalSymbol"/> (root, currency, MIC)
/// with asset class and optional contract terms (expiration, strike, right, multiplier).
/// </summary>
public interface ICanonicalMarketDataProvider : IMarketDataProvider
{
    /// <summary>
    /// Retrieves historical candles for the given <paramref name="instrument"/> within the specified date range.
    /// </summary>
    /// <param name="instrument">The canonical instrument representing the instrument.</param>
    /// <param name="from">Start of the date range (inclusive).</param>
    /// <param name="to">End of the date range (inclusive).</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>A read-only list of <see cref="Candle"/> objects ordered by timestamp.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="instrument"/> is <c>null</c>.</exception>
    /// <exception cref="SymbolTranslationException">Thrown when <paramref name="instrument"/> cannot be translated to the provider's native format.</exception>
    Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(
        CanonicalInstrument instrument,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the most recent <paramref name="count"/> trading-day candles up to and including
    /// the specified <paramref name="asOf"/> date for the given <paramref name="instrument"/>.
    /// </summary>
    /// <param name="instrument">The canonical instrument representing the instrument.</param>
    /// <param name="asOf">The reference date (inclusive upper bound).</param>
    /// <param name="count">The number of trading-day candles to retrieve.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>A read-only list of up to <paramref name="count"/> candles ordered by timestamp.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="instrument"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="count"/> is less than 1.</exception>
    /// <exception cref="SymbolTranslationException">Thrown when <paramref name="instrument"/> cannot be translated to the provider's native format.</exception>
    Task<IReadOnlyList<Candle>> GetCandlesAsync(
        CanonicalInstrument instrument,
        DateTimeOffset asOf,
        int count,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the latest candle for the given <paramref name="instrument"/>.
    /// </summary>
    /// <param name="instrument">The canonical instrument representing the instrument.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>The latest <see cref="Candle"/>, or <c>null</c> if no data is available.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="instrument"/> is <c>null</c>.</exception>
    /// <exception cref="SymbolTranslationException">Thrown when <paramref name="instrument"/> cannot be translated to the provider's native format.</exception>
    Task<Candle?> GetLatestCandleAsync(
        CanonicalInstrument instrument,
        CancellationToken cancellationToken = default);
}
