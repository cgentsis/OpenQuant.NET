using System;
using OpenQuant.Providers.YahooFinance;
using OpenQuant.Symbols;

namespace OpenQuant.Tests.Providers.YahooFinance.Integration;

[CollectionDefinition("YahooFinance")]
public class YahooFinanceCollection : ICollectionFixture<YahooFinanceFixture>
{
}

public sealed class YahooFinanceFixture : IDisposable
{
    private readonly HttpClient _httpClient;

    public YahooFinanceFixture()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
        };
        _httpClient = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(30) };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("OpenQuant.NET/0.1.0");
        Provider = new YahooFinanceProvider(_httpClient);
    }

    public HttpClient HttpClient => _httpClient;

    public YahooFinanceProvider Provider { get; }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}

[Trait("Category", "Integration")]
[Collection("YahooFinance")]
public class YahooFinanceProviderIntegrationTests
{
    // -----------------------------------------------------------------------
    // Multi-asset class canonical symbol tests
    // -----------------------------------------------------------------------

    /// <summary>
    /// Fixed past window used by all multi-asset tests to ensure deterministic results.
    /// January 2025 had full trading-month coverage across all supported asset classes.
    /// </summary>
    private static readonly DateTimeOffset YahooFixedFrom = new(2025, 1, 2, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset YahooFixedTo = new(2025, 1, 31, 0, 0, 0, TimeSpan.Zero);

    private readonly YahooFinanceProvider _provider;

    public YahooFinanceProviderIntegrationTests(YahooFinanceFixture fixture)
    {
        _provider = fixture.Provider;
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_ReturnsValidChronologicalCandles()
    {
        var canonicalSymbol = new CanonicalInstrument("AAPL", AssetClass.Stock, "USD", "XNYS");
        var from = new DateTimeOffset(2025, 1, 2, 0, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2025, 1, 31, 0, 0, 0, TimeSpan.Zero);

        var candles = await _provider.GetHistoricalCandlesAsync(canonicalSymbol, from, to);

        // Should have at least 15 trading days in January 2025
        Assert.True(candles.Count >= 15, $"Expected at least 15 trading days but got {candles.Count}.");

        // Validate OHLCV data integrity
        Assert.All(candles, c =>
        {
            Assert.True(c.Timestamp >= from, "Candle timestamp should be on or after the start date.");
            Assert.True(c.Open > 0, "Open price should be positive.");
            Assert.True(c.High >= c.Low, "High should be >= Low.");
            Assert.True(c.Close > 0, "Close price should be positive.");
            Assert.True(c.Volume >= 0, "Volume should be non-negative.");
        });

        // Validate chronological order
        for (var i = 1; i < candles.Count; i++)
        {
            Assert.True(candles[i].Timestamp > candles[i - 1].Timestamp, "Candles should be in ascending chronological order.");
        }
    }

    [Fact]
    public async Task GetLatestCandleAsync_ReturnsValidCandle()
    {
        var canonicalSymbol = new CanonicalInstrument("AAPL", AssetClass.Stock, "USD", "XNYS");
        var candle = await _provider.GetLatestCandleAsync(canonicalSymbol);

        Assert.NotNull(candle);
        Assert.True(candle.Open > 0, "Open price should be positive.");
        Assert.True(candle.High >= candle.Low, "High should be >= Low.");
        Assert.True(candle.Close > 0, "Close price should be positive.");
        Assert.True(candle.Volume >= 0, "Volume should be non-negative.");
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_ThrowsForInvalidSymbol()
    {
        var canonicalSymbol = new CanonicalInstrument("ZZZNOTREAL123", AssetClass.Stock, "USD", "XNYS");
        var from = new DateTimeOffset(2025, 1, 2, 0, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2025, 1, 31, 0, 0, 0, TimeSpan.Zero);

        await Assert.ThrowsAnyAsync<HttpRequestException>(() =>
            _provider.GetHistoricalCandlesAsync(canonicalSymbol, from, to));
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_BRK_B_ClassShare_ReturnsValidCandles()
    {
        var canonicalSymbol = new CanonicalInstrument("BRK.B", AssetClass.Stock, "USD", "XNYS");

        var candles = await _provider.GetHistoricalCandlesAsync(canonicalSymbol, YahooFixedFrom, YahooFixedTo);

        Assert.NotEmpty(candles);
        Assert.True(candles.Count >= 15, $"Expected at least 15 trading days for BRK.B but got {candles.Count}.");
        Assert.All(candles, c =>
        {
            Assert.True(c.Open > 0, "Open price should be positive.");
            Assert.True(c.Close > 0, "Close price should be positive.");
            Assert.True(c.High >= c.Low, "High should be >= Low.");
            Assert.True(c.Volume >= 0, "Volume should be non-negative.");
        });
        for (var i = 1; i < candles.Count; i++)
        {
            Assert.True(candles[i].Timestamp > candles[i - 1].Timestamp, "Candles should be in ascending order.");
        }
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_SPX_Index_ReturnsValidCandles()
    {
        var canonicalSymbol = new CanonicalInstrument("SPX", AssetClass.Index, "USD", "XNYS");

        var candles = await _provider.GetHistoricalCandlesAsync(canonicalSymbol, YahooFixedFrom, YahooFixedTo);

        Assert.NotEmpty(candles);
        Assert.All(candles, c =>
        {
            Assert.True(c.Open > 0, "Open price should be positive.");
            Assert.True(c.Close > 0, "Close price should be positive.");
            Assert.True(c.High >= c.Low, "High should be >= Low.");
        });
        for (var i = 1; i < candles.Count; i++)
        {
            Assert.True(candles[i].Timestamp > candles[i - 1].Timestamp, "Candles should be in ascending order.");
        }
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_EUR_USD_Forex_ReturnsValidCandles()
    {
        var canonicalSymbol = new CanonicalInstrument("EUR.USD", AssetClass.Forex, "USD", null);

        var candles = await _provider.GetHistoricalCandlesAsync(canonicalSymbol, YahooFixedFrom, YahooFixedTo);

        Assert.NotEmpty(candles);
        Assert.All(candles, c =>
        {
            Assert.True(c.Open > 0, "Open price should be positive.");
            Assert.True(c.Close > 0, "Close price should be positive.");
            Assert.True(c.High >= c.Low, "High should be >= Low.");
        });
        for (var i = 1; i < candles.Count; i++)
        {
            Assert.True(candles[i].Timestamp > candles[i - 1].Timestamp, "Candles should be in ascending order.");
        }
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_BTC_USD_Crypto_ReturnsValidCandles()
    {
        // Crypto data may not exist for January 2025 with the default window, so use a recent
        // window where data is guaranteed. Bitcoin has traded 24/7 since at least 2025.
        var from = new DateTimeOffset(2025, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2025, 12, 15, 0, 0, 0, TimeSpan.Zero);

        var canonicalSymbol = new CanonicalInstrument("BTC.USD", AssetClass.Crypto, "USD", null);

        var candles = await _provider.GetHistoricalCandlesAsync(canonicalSymbol, from, to);

        Assert.NotEmpty(candles);
        Assert.All(candles, c =>
        {
            Assert.True(c.Open > 0, "Open price should be positive.");
            Assert.True(c.Close > 0, "Close price should be positive.");
            Assert.True(c.High >= c.Low, "High should be >= Low.");
        });
        for (var i = 1; i < candles.Count; i++)
        {
            Assert.True(candles[i].Timestamp > candles[i - 1].Timestamp, "Candles should be in ascending order.");
        }
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_ES_Future_ReturnsValidCandles()
    {
        var canonicalSymbol = new CanonicalInstrument("ES", AssetClass.Future, "USD", null);

        var candles = await _provider.GetHistoricalCandlesAsync(canonicalSymbol, YahooFixedFrom, YahooFixedTo);

        Assert.NotEmpty(candles);
        Assert.All(candles, c =>
        {
            Assert.True(c.Open > 0, "Open price should be positive.");
            Assert.True(c.Close > 0, "Close price should be positive.");
            Assert.True(c.High >= c.Low, "High should be >= Low.");
        });
        for (var i = 1; i < candles.Count; i++)
        {
            Assert.True(candles[i].Timestamp > candles[i - 1].Timestamp, "Candles should be in ascending order.");
        }
    }
}
