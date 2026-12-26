using OpenQuant.Models;
using OpenQuant.Symbols;

namespace OpenQuant;

/// <summary>
/// Extends <see cref="IMarketDataProvider"/> with overloads that accept a <see cref="CanonicalSymbol"/>,
/// enabling provider-neutral symbol resolution via an injected <see cref="ISymbolTranslator"/>.
/// </summary>
public interface ICanonicalMarketDataProvider : IMarketDataProvider
{
    /// <summary>
    /// Retrieves historical candles for the given <paramref name="symbol"/> within the specified date range.
    /// </summary>
    /// <param name="symbol">The canonical symbol representing the instrument.</param>
    /// <param name="from">Start of the date range (inclusive).</param>
    /// <param name="to">End of the date range (inclusive).</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>A read-only list of <see cref="Candle"/> objects ordered by timestamp.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="symbol"/> is <c>null</c>.</exception>
    /// <exception cref="SymbolTranslationException">Thrown when <paramref name="symbol"/> cannot be translated to the provider's native format.</exception>
    Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(
        CanonicalSymbol symbol,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the most recent <paramref name="count"/> trading-day candles up to and including
    /// the specified <paramref name="asOf"/> date for the given <paramref name="symbol"/>.
    /// </summary>
    /// <param name="symbol">The canonical symbol representing the instrument.</param>
    /// <param name="asOf">The reference date (inclusive upper bound).</param>
    /// <param name="count">The number of trading-day candles to retrieve.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>A read-only list of up to <paramref name="count"/> candles ordered by timestamp.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="symbol"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="count"/> is less than 1.</exception>
    /// <exception cref="SymbolTranslationException">Thrown when <paramref name="symbol"/> cannot be translated to the provider's native format.</exception>
    Task<IReadOnlyList<Candle>> GetCandlesAsync(
        CanonicalSymbol symbol,
        DateTimeOffset asOf,
        int count,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the latest candle for the given <paramref name="symbol"/>.
    /// </summary>
    /// <param name="symbol">The canonical symbol representing the instrument.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>The latest <see cref="Candle"/>, or <c>null</c> if no data is available.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="symbol"/> is <c>null</c>.</exception>
    /// <exception cref="SymbolTranslationException">Thrown when <paramref name="symbol"/> cannot be translated to the provider's native format.</exception>
    Task<Candle?> GetLatestCandleAsync(
        CanonicalSymbol symbol,
        CancellationToken cancellationToken = default);
}
