using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;
using OpenQuant.Symbols;

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// An <see cref="IMarketDataProvider"/> that retrieves OHLCV candle data from Interactive Brokers.
/// It forwards calls to an injected <see cref="IInteractiveBrokersClient"/>.
/// </summary>
public sealed class TwsHistoricalDataProvider : ICanonicalMarketDataProvider
{
    private readonly IInteractiveBrokersClient _client;
    private readonly IbConnectionInfo _connectionInfo;
    private readonly ISymbolTranslator _translator;
    private readonly IIbContractResolver? _contractResolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="TwsHistoricalDataProvider"/> class.
    /// </summary>
    /// <param name="client">Low‑level IB client used to request data.</param>
    /// <param name="connectionInfo">Connection configuration for the IB client.</param>
    /// <param name="translator">Optional translator for canonical symbol resolution. Defaults to <see cref="DefaultSymbolTranslator"/> when <c>null</c>.</param>
    /// <param name="contractResolver">Optional resolver for authoritative contract resolution with <see cref="IBApi.Contract.ConId"/>. When <c>null</c>, the provider uses the translator's contract directly.</param>
    public TwsHistoricalDataProvider(
        IInteractiveBrokersClient client,
        IbConnectionInfo connectionInfo,
        ISymbolTranslator? translator = null,
        IIbContractResolver? contractResolver = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _connectionInfo = connectionInfo ?? throw new ArgumentNullException(nameof(connectionInfo));
        _translator = translator ?? DefaultSymbolTranslator.Instance;
        _contractResolver = contractResolver;
    }

    /// <summary>
    /// Gets the display name of this provider.
    /// </summary>
    /// <inheritdoc/>
    public string Name => "Interactive Brokers";

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(
        string symbol,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        var contract = BuildContract(symbol);
        return await _client.GetHistoricalCandlesAsync(_connectionInfo, contract, from, to, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Candle>> GetCandlesAsync(
        string symbol,
        DateTimeOffset asOf,
        int count,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        return await FetchTruncatedAsync(
            (from, to, ct) => GetHistoricalCandlesAsync(symbol, from, to, ct),
            asOf,
            count,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<Candle?> GetLatestCandleAsync(
        string symbol,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);

        return await FetchLatestAsync(
            (from, to, ct) => GetHistoricalCandlesAsync(symbol, from, to, ct),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(
        CanonicalSymbol symbol,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        var contract = _translator.ToIbContract(symbol);
        Contract resolvedContract = contract;

        if (_contractResolver is not null)
        {
            resolvedContract = await _contractResolver.ResolveContractAsync(_connectionInfo, contract, cancellationToken).ConfigureAwait(false);
        }

        return await _client.GetHistoricalCandlesAsync(_connectionInfo, resolvedContract, from, to, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Candle>> GetCandlesAsync(
        CanonicalSymbol symbol,
        DateTimeOffset asOf,
        int count,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        return await FetchTruncatedAsync(
            (from, to, ct) => GetHistoricalCandlesAsync(symbol, from, to, ct),
            asOf,
            count,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Candle?> GetLatestCandleAsync(
        CanonicalSymbol symbol,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        return await FetchLatestAsync(
            (from, to, ct) => GetHistoricalCandlesAsync(symbol, from, to, ct),
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<Candle>> FetchTruncatedAsync(
        Func<DateTimeOffset, DateTimeOffset, CancellationToken, Task<IReadOnlyList<Candle>>> fetchCandles,
        DateTimeOffset asOf,
        int count,
        CancellationToken cancellationToken)
    {
        // Fetch extra calendar days to account for weekends/holidays (≈1.3× trading days
        // plus a fixed buffer for market closures).
        var calendarDays = (int)Math.Ceiling(count * 1.3) + 5;
        var from = asOf.AddDays(-calendarDays);

        var allCandles = await fetchCandles(from, asOf, cancellationToken).ConfigureAwait(false);
        if (allCandles.Count <= count)
        {
            return allCandles;
        }

        return allCandles.Skip(allCandles.Count - count).ToList().AsReadOnly();
    }

    private static async Task<Candle?> FetchLatestAsync(
        Func<DateTimeOffset, DateTimeOffset, CancellationToken, Task<IReadOnlyList<Candle>>> fetchCandles,
        CancellationToken cancellationToken)
    {
        var to = DateTimeOffset.UtcNow;

        // Use a 2-hour lookback window to fetch the most recent bar without pulling an
        // excessive range. The last candle in the returned list is the latest available.
        var from = to.AddHours(-2);

        var candles = await fetchCandles(from, to, cancellationToken).ConfigureAwait(false);
        return candles.Count > 0 ? candles[^1] : null;
    }

    private static Contract BuildContract(string symbol)
    {
        // Default to a US stock contract. Exchange = "SMART" is required for
        // historical data requests; without it TWS may silently discard the request.
        return new Contract
        {
            Symbol = symbol,
            SecType = "STK",
            Currency = "USD",
            Exchange = "SMART",
        };
    }
}
