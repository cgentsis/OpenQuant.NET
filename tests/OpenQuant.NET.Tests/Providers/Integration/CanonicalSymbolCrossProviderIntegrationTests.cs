using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;
using OpenQuant.Providers.YahooFinance;
using OpenQuant.Symbols;
using OpenQuant.Tests.Providers.InteractiveBrokers.Integration;
using Xunit;

namespace OpenQuant.Tests.Providers.Integration;

/// <summary>
/// Cross-provider parity tests that assert the same <see cref="CanonicalSymbol"/> yields
/// comparable candles from both Yahoo Finance and Interactive Brokers.
///
/// These tests use a fixed past window (January 2025) to ensure deterministic results.
/// Tolerance is intentionally wide (10% relative difference) because:
/// - Yahoo and IB use different dividend-adjustment algorithms.
/// - Timestamps may differ by timezone (Yahoo returns UTC; IB TWS uses local time).
/// - IB may include pre/post-market data that Yahoo excludes.
/// </summary>
[Trait("Category", "Integration")]
[Collection(IbIntegrationFixture.CollectionName)]
public sealed class CanonicalSymbolCrossProviderIntegrationTests
{
    /// <summary>
    /// Fixed past window: January 2025 (full trading month for all tested asset classes).
    /// </summary>
    private static readonly DateTimeOffset From = new(2025, 1, 2, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset To = new(2025, 1, 31, 0, 0, 0, TimeSpan.Zero);

    private readonly IbIntegrationFixture _fixture;

    public CanonicalSymbolCrossProviderIntegrationTests(IbIntegrationFixture fixture)
    {
        _fixture = fixture;
    }

    [IbIntegrationFact]
    public async Task AAPL_YahooVsIB_Parity_ReturnsComparableCandles()
    {
        if (!_fixture.Config.RequireHistoricalData)
        {
            return;
        }

        var canonicalSymbol = new CanonicalInstrument("AAPL", AssetClass.Stock, "USD", "XNYS");

        // Fetch from IB
        using var ibTimeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);
        var ibProvider = new TwsHistoricalDataProvider(_fixture.Client, _fixture.Config.ToConnectionInfo());
        IReadOnlyList<Candle> ibCandles = await ibProvider.GetHistoricalCandlesAsync(
            canonicalSymbol, From, To, ibTimeout.Token);

        // Fetch from Yahoo via a local HttpClient
        using var httpClient = CreateYahooHttpClient();
        var yahooProvider = new YahooFinanceProvider(httpClient);
        IReadOnlyList<Candle> yahooCandles = await yahooProvider.GetHistoricalCandlesAsync(
            canonicalSymbol, From, To);

        // Both must have data
        Assert.NotEmpty(ibCandles);
        Assert.NotEmpty(yahooCandles);

        // Match candles by date
        var ibByDate = ibCandles.ToDictionary(c => c.Timestamp.Date, c => c);
        var yahooByDate = yahooCandles.ToDictionary(c => c.Timestamp.Date, c => c);

        // Find overlapping dates
        var commonDates = ibByDate.Keys.Intersect(yahooByDate.Keys).OrderBy(d => d).ToList();
        Assert.True(commonDates.Count >= 10, $"Expected at least 10 overlapping trading days, got {commonDates.Count}.");

        // Assert tolerance on overlapping dates
        decimal maxRelativeDiff = 0m;
        foreach (var date in commonDates)
        {
            var ibClose = ibByDate[date].Close;
            var yahooClose = yahooByDate[date].Close;
            decimal relativeDiff = Math.Abs(ibClose - yahooClose) / ibClose;
            maxRelativeDiff = Math.Max(maxRelativeDiff, relativeDiff);

            // Tolerant agreement: within 10% relative difference.
            // This accounts for different dividend-adjustment algorithms and timezone differences.
            Assert.True(relativeDiff <= 0.1m, $"Close price mismatch on {date}: IB={ibClose}, Yahoo={yahooClose}, relative diff={relativeDiff:P1}");
        }

        // Log the max relative difference for diagnostics
        Assert.True(maxRelativeDiff < 0.1m, $"Max relative close price difference ({maxRelativeDiff:P1}) exceeded 10% tolerance.");
    }

    [IbIntegrationFact]
    public async Task BRK_B_YahooVsIB_Parity_ReturnsComparableCandles()
    {
        if (!_fixture.Config.RequireHistoricalData)
        {
            return;
        }

        var canonicalSymbol = new CanonicalInstrument("BRK.B", AssetClass.Stock, "USD", "XNYS");

        // Fetch from IB
        using var ibTimeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);
        var ibProvider = new TwsHistoricalDataProvider(_fixture.Client, _fixture.Config.ToConnectionInfo());
        IReadOnlyList<Candle> ibCandles = await ibProvider.GetHistoricalCandlesAsync(
            canonicalSymbol, From, To, ibTimeout.Token);

        // Fetch from Yahoo via a local HttpClient
        using var httpClient = CreateYahooHttpClient();
        var yahooProvider = new YahooFinanceProvider(httpClient);
        IReadOnlyList<Candle> yahooCandles = await yahooProvider.GetHistoricalCandlesAsync(
            canonicalSymbol, From, To);

        // Both must have data
        Assert.NotEmpty(ibCandles);
        Assert.NotEmpty(yahooCandles);

        // Match candles by date
        var ibByDate = ibCandles.ToDictionary(c => c.Timestamp.Date, c => c);
        var yahooByDate = yahooCandles.ToDictionary(c => c.Timestamp.Date, c => c);

        // Find overlapping dates
        var commonDates = ibByDate.Keys.Intersect(yahooByDate.Keys).OrderBy(d => d).ToList();
        Assert.True(commonDates.Count >= 10, $"Expected at least 10 overlapping trading days, got {commonDates.Count}.");

        // Assert tolerance on overlapping dates
        decimal maxRelativeDiff = 0m;
        foreach (var date in commonDates)
        {
            var ibClose = ibByDate[date].Close;
            var yahooClose = yahooByDate[date].Close;
            decimal relativeDiff = Math.Abs(ibClose - yahooClose) / ibClose;
            maxRelativeDiff = Math.Max(maxRelativeDiff, relativeDiff);

            // Tolerant agreement: within 10% relative difference.
            // This accounts for different dividend-adjustment algorithms and timezone differences.
            Assert.True(relativeDiff <= 0.1m, $"Close price mismatch on {date}: IB={ibClose}, Yahoo={yahooClose}, relative diff={relativeDiff:P1}");
        }

        Assert.True(maxRelativeDiff < 0.1m, $"Max relative close price difference ({maxRelativeDiff:P1}) exceeded 10% tolerance.");
    }

    [IbIntegrationFact]
    public async Task SPX_YahooVsIB_Parity_ReturnsComparableCandles()
    {
        if (!_fixture.Config.RequireHistoricalData)
        {
            return;
        }

        var canonicalSymbol = new CanonicalInstrument("SPX", AssetClass.Index, "USD");

        // Fetch from IB
        using var ibTimeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);
        var ibProvider = new TwsHistoricalDataProvider(_fixture.Client, _fixture.Config.ToConnectionInfo());
        IReadOnlyList<Candle> ibCandles = await ibProvider.GetHistoricalCandlesAsync(
            canonicalSymbol, From, To, ibTimeout.Token);

        // Fetch from Yahoo via a local HttpClient
        using var httpClient = CreateYahooHttpClient();
        var yahooProvider = new YahooFinanceProvider(httpClient);
        IReadOnlyList<Candle> yahooCandles = await yahooProvider.GetHistoricalCandlesAsync(
            canonicalSymbol, From, To);

        // Both must have data
        Assert.NotEmpty(ibCandles);
        Assert.NotEmpty(yahooCandles);

        // Match candles by date
        var ibByDate = ibCandles.ToDictionary(c => c.Timestamp.Date, c => c);
        var yahooByDate = yahooCandles.ToDictionary(c => c.Timestamp.Date, c => c);

        // Find overlapping dates
        var commonDates = ibByDate.Keys.Intersect(yahooByDate.Keys).OrderBy(d => d).ToList();
        Assert.True(commonDates.Count >= 10, $"Expected at least 10 overlapping trading days, got {commonDates.Count}.");

        // Assert tolerance on overlapping dates
        decimal maxRelativeDiff = 0m;
        foreach (var date in commonDates)
        {
            var ibClose = ibByDate[date].Close;
            var yahooClose = yahooByDate[date].Close;
            decimal relativeDiff = Math.Abs(ibClose - yahooClose) / ibClose;
            maxRelativeDiff = Math.Max(maxRelativeDiff, relativeDiff);

            // Tolerant agreement: within 10% relative difference.
            // This accounts for different dividend-adjustment algorithms and timezone differences.
            Assert.True(relativeDiff <= 0.1m, $"Close price mismatch on {date}: IB={ibClose}, Yahoo={yahooClose}, relative diff={relativeDiff:P1}");
        }

        Assert.True(maxRelativeDiff < 0.1m, $"Max relative close price difference ({maxRelativeDiff:P1}) exceeded 10% tolerance.");
    }

    /// <summary>
    /// Creates an <see cref="HttpClient"/> configured for Yahoo Finance with proper
    /// <c>User-Agent</c> header and timeout.
    /// </summary>
    private static HttpClient CreateYahooHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
        };
        var client = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("OpenQuant.NET/0.1.0");
        return client;
    }
}
