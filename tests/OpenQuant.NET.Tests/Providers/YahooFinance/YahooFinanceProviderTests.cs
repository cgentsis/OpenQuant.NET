using System.Globalization;
using System.Net;
using System.Text;
using System.Globalization;
using System.Net;
using System.Text;
using IBApi;
using OpenQuant.Infrastructure;
using OpenQuant.Models;
using OpenQuant.Providers.YahooFinance;
using OpenQuant.Providers.YahooFinance.Dto;
using OpenQuant.Symbols;

namespace OpenQuant.Tests.Providers.YahooFinance;

[Collection("RetryDelaySeam")]
public class YahooFinanceProviderTests
{
    private const string ValidChartJson = """
        {
          "chart": {
            "result": [{
              "timestamp": [1704067200, 1704153600],
              "indicators": {
                "quote": [{
                  "open":   [100.0, 102.0],
                  "high":   [105.0, 107.0],
                  "low":    [99.0,  101.0],
                  "close":  [104.0, 106.0],
                  "volume": [1000,  2000]
                }]
              }
            }],
            "error": null
          }
        }
        """;

    private const string SampleOptionsJson = """
        {
          "optionChain": {
            "result": [{
              "options": [{
                "expirationDate": 1768521600,
                "calls": [{
                  "contractSymbol": "TEST  260116C00150000",
                  "strike": 150.0,
                  "lastPrice": 2.5,
                  "bid": 2.4,
                  "ask": 2.6
                }],
                "puts": []
              }]
            }],
            "error": null
          }
        }
        """;

    private const string EmptyResultJson = """
        {
          "chart": {
            "result": [{
              "timestamp": null,
              "indicators": { "quote": [{}] }
            }],
            "error": null
          }
        }
        """;

    private const string ErrorJson = """
        {
          "chart": {
            "result": null,
            "error": { "code": "Not Found", "description": "No data found" }
          }
        }
        """;

    /// <summary>
    /// Canned options chain JSON with ≥2 expiries, each with calls and puts at different strikes.
    /// Includes at least one contract with a null lastPrice.
    /// </summary>
    private const string ValidOptionsJson = """
        {
          "optionChain": {
            "result": [{
              "underlyingSymbol": "AAPL",
              "expirationDates": [1767043200, 1769635200],
              "strikes": [150, 170, 190, 200],
              "options": [
                {
                  "expirationDate": 1767312000,
                  "calls": [
                    {
                      "contractSymbol": "AAPL  260102C00170000",
                      "strike": 170.0,
                      "bid": 5.20,
                      "ask": 5.40,
                      "lastPrice": 5.30,
                      "lastTradeDate": 1735689600
                    },
                    {
                      "contractSymbol": "AAPL  260102C00190000",
                      "strike": 190.0,
                      "bid": 1.10,
                      "ask": 1.30,
                      "lastPrice": null,
                      "lastTradeDate": 1735689600
                    }
                  ],
                  "puts": [
                    {
                      "contractSymbol": "AAPL  260102P00170000",
                      "strike": 170.0,
                      "bid": 0.10,
                      "ask": 0.30,
                      "lastPrice": 0.20,
                      "lastTradeDate": 1735689600
                    },
                    {
                      "contractSymbol": "AAPL  260102P00190000",
                      "strike": 190.0,
                      "bid": 20.10,
                      "ask": 20.50,
                      "lastPrice": 20.30,
                      "lastTradeDate": 1735689600
                    }
                  ]
                },
                {
                  "expirationDate": 1769731200,
                  "calls": [
                    {
                      "contractSymbol": "AAPL  260130C00170000",
                      "strike": 170.0,
                      "bid": 7.20,
                      "ask": 7.50,
                      "lastPrice": 7.35,
                      "lastTradeDate": 1735689600
                    }
                  ],
                  "puts": [
                    {
                      "contractSymbol": "AAPL  260130P00170000",
                      "strike": 170.0,
                      "bid": 1.50,
                      "ask": 1.70,
                      "lastPrice": 1.60,
                      "lastTradeDate": 1735689600
                    }
                  ]
                }
              ]
            }]
          }
        }
        """;

    private const string EmptyOptionsJson = """
        {
          "optionChain": {
            "result": null
          }
        }
        """;

    /// <summary>
    /// Options chain where the expiry entry has no <c>expirationDate</c>; the contract's
    /// <c>lastTradeDate</c> (unix seconds) must be used as the expiry fallback.
    /// </summary>
    private const string FallbackExpiryOptionsJson = """
        {
          "optionChain": {
            "result": [{
              "underlyingSymbol": "AAPL",
              "options": [
                {
                  "calls": [
                    {
                      "contractSymbol": "AAPL  260102C00170000",
                      "strike": 170.0,
                      "bid": 5.20,
                      "ask": 5.40,
                      "lastPrice": 5.30,
                      "lastTradeDate": 1767225600
                    }
                  ]
                }
              ]
            }]
          }
        }
        """;

    [Fact]
    public async Task GetHistoricalCandlesAsync_ParsesValidResponse()
    {
        using var client = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetHistoricalCandlesAsync(
            "AAPL",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.Equal(2, candles.Count);
        Assert.Equal(104.0m, candles[0].Close);
        Assert.Equal(106.0m, candles[1].Close);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_EmptyResult_ReturnsEmptyList()
    {
        using var client = CreateMockClient(EmptyResultJson);
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetHistoricalCandlesAsync(
            "AAPL",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.Empty(candles);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_Error_ReturnsEmptyList()
    {
        using var client = CreateMockClient(ErrorJson);
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetHistoricalCandlesAsync(
            "AAPL",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.Empty(candles);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_WithCanonicalSymbol_ReturnsParsedCandlesAndCapturesRequestUri()
    {
        (var client, var handler) = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        var canonicalSymbol = new CanonicalSymbol("BRK.B", AssetClass.Stock, "USD", "XNYS");
        var candles = await provider.GetHistoricalCandlesAsync(
            canonicalSymbol,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.Equal(2, candles.Count);
        Assert.Equal(104.0m, candles[0].Close);
        Assert.Equal(106.0m, candles[1].Close);
        Assert.Equal(1000L, candles[0].Volume);
        Assert.Equal(2000L, candles[1].Volume);
        Assert.NotNull(handler.CapturedRequestUri);
        Assert.Contains("BRK-B", handler.CapturedRequestUri);
    }

    [Fact]
    public async Task GetCandlesAsync_WithCanonicalSymbol_UsesTranslatedTicker()
    {
        (var client, var handler) = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        var canonicalSymbol = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
        await provider.GetCandlesAsync(
            canonicalSymbol,
            DateTimeOffset.UtcNow,
            10);

        Assert.NotNull(handler.CapturedRequestUri);
        Assert.Contains("AAPL", handler.CapturedRequestUri);
    }

    [Fact]
    public async Task GetLatestCandleAsync_WithCanonicalSymbol_UsesTranslatedTicker()
    {
        (var client, var handler) = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        var canonicalSymbol = new CanonicalSymbol("MSFT", AssetClass.Stock, "USD", "XNYS");
        await provider.GetLatestCandleAsync(canonicalSymbol);

        Assert.NotNull(handler.CapturedRequestUri);
        Assert.Contains("MSFT", handler.CapturedRequestUri);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_WithCanonicalSymbol_NullSymbol_ThrowsArgumentNullException()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            provider.GetHistoricalCandlesAsync((CanonicalSymbol)null!, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task GetCandlesAsync_WithCanonicalSymbol_NullSymbol_ThrowsArgumentNullException()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            provider.GetCandlesAsync((CanonicalSymbol)null!, DateTimeOffset.UtcNow, 10));
    }

    [Fact]
    public async Task GetLatestCandleAsync_WithCanonicalSymbol_NullSymbol_ThrowsArgumentNullException()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            provider.GetLatestCandleAsync((CanonicalSymbol)null!));
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_WithCustomTranslator_UsesCustomTranslation()
    {
        (var client, var handler) = CreateMockClient(ValidChartJson);

        var customTranslator = new FakeCustomSymbolTranslator();
        var provider = new YahooFinanceProvider(client, translator: customTranslator);

        var canonicalSymbol = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
        await provider.GetHistoricalCandlesAsync(
            canonicalSymbol,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.NotNull(handler.CapturedRequestUri);
        Assert.Contains("AAPL-FOR-TEST", handler.CapturedRequestUri);
    }

    [Fact]
    public async Task GetCandlesAsync_WithCanonicalSymbol_CountLessThanOne_ThrowsArgumentOutOfRangeException()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        var canonicalSymbol = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            provider.GetCandlesAsync(canonicalSymbol, DateTimeOffset.UtcNow, 0));
    }

    [Fact]
    public void Name_ReturnsYahooFinance()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        Assert.Equal("Yahoo Finance", provider.Name);
    }

    [Fact]
    public async Task GetOptionPricesAsync_HappyPath_ReturnsMappedQuotes()
    {
        var handler = new RoutingHttpMessageHandler(ValidOptionsJson);
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified); // pinned clock

        var quotes = await provider.GetOptionPricesAsync("AAPL");

        Assert.NotEmpty(quotes);

        // Total: 2 expiries × (first: 2 calls + 2 puts, second: 1 call + 1 put) = 6
        Assert.Equal(6, quotes.Count);

        // Verify first quote (first expiry, first call)
        var first = quotes[0];
        Assert.Equal("AAPL", first.Symbol);
        Assert.Equal("AAPL  260102C00170000", first.ContractId);
        Assert.Equal(170.0, first.Strike);
        Assert.Equal(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Unspecified), first.Expiry);
        Assert.Equal(OptionRight.Call, first.Right);
        Assert.Equal(5.20, first.Bid);
        Assert.Equal(5.40, first.Ask);
        Assert.Equal(5.30, first.Last);

        // Verify ordering: by expiry, then strike, then right (Call before Put)
        for (var i = 1; i < quotes.Count; i++)
        {
            var prev = quotes[i - 1];
            var curr = quotes[i];
            if (prev.Expiry == curr.Expiry && Math.Abs(prev.Strike - curr.Strike) < 1e-9)
            {
                // Same expiry+strike: call should come before put
                Assert.Equal(OptionRight.Call, prev.Right);
                Assert.Equal(OptionRight.Put, curr.Right);
            }
            else if (prev.Expiry == curr.Expiry)
            {
                Assert.True(prev.Strike <= curr.Strike);
            }
            else
            {
                Assert.True(prev.Expiry <= curr.Expiry);
            }
        }
    }

    [Fact]
    public async Task GetOptionPricesAsync_HappyPath_NullLastPrice_BecomesNullQuote()
    {
        var handler = new RoutingHttpMessageHandler(ValidOptionsJson);
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var quotes = await provider.GetOptionPricesAsync("AAPL");

        var nullLast = quotes.FirstOrDefault(q => q.ContractId == "AAPL  260102C00190000");
        Assert.NotNull(nullLast);
        Assert.Null(nullLast.Last);
        Assert.NotNull(nullLast.Bid);
        Assert.NotNull(nullLast.Ask);
    }

    [Fact]
    public async Task GetOptionPricesAsync_AuthSequence_OrdersCorrectly()
    {
        var handler = new RoutingHttpMessageHandler(ValidOptionsJson);
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        await provider.GetOptionPricesAsync("AAPL");

        var urls = handler.RequestedUrls;

        // Cookie request to fc.yahoo.com
        Assert.Contains(urls, u => u.Contains("fc.yahoo.com"));

        // Crumb request
        Assert.Contains(urls, u => u.Contains("/v1/test/getcrumb"));

        // Options request with crumb parameter
        Assert.Contains(urls, u => u.Contains("/v7/finance/options/") && u.Contains("crumb="));
    }

    [Fact]
    public async Task GetOptionPricesAsync_401Once_RefreshesAndSucceeds()
    {
        var handler = new RoutingHttpMessageHandler(ValidOptionsJson);
        handler.SetFirstOptionsResponse(HttpStatusCode.Unauthorized);
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var quotes = await provider.GetOptionPricesAsync("AAPL");

        Assert.NotEmpty(quotes);

        // Should have cookie→crumb→options(401)→cookie→crumb→options(200)
        var urls = handler.RequestedUrls;
        var cookieCount = urls.Count(u => u.Contains("fc.yahoo.com"));
        var crumbCount = urls.Count(u => u.Contains("/v1/test/getcrumb"));
        var optionsCount = urls.Count(u => u.Contains("/v7/finance/options/"));
        Assert.Equal(2, cookieCount);
        Assert.Equal(2, crumbCount);
        Assert.Equal(2, optionsCount);
    }

    [Fact]
    public async Task GetOptionPricesAsync_401Twice_ThrowsHttpRequestException()
    {
        var handler = new RoutingHttpMessageHandler(ValidOptionsJson);
        handler.SetAllOptionsResponses(HttpStatusCode.Unauthorized);
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var ex = await Assert.ThrowsAnyAsync<HttpRequestException>(() =>
            provider.GetOptionPricesAsync("AAPL"));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
    }

    [Fact]
    public async Task GetOptionPricesAsync_429WithRetryAfter_RetriesAndHonoursHeader()
    {
        var handler = new RoutingHttpMessageHandler(ValidOptionsJson);
        handler.SetFirstOptionsResponse(HttpStatusCode.TooManyRequests, new Dictionary<string, string>
        {
            { "Retry-After", "2" },
        });
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var delays = CaptureDelays();
        try
        {
            var quotes = await provider.GetOptionPricesAsync("AAPL");

            Assert.NotEmpty(quotes);
            Assert.Single(delays);

            // The failed response carried "Retry-After: 2", so the retry policy
            // honours the header delay instead of the computed backoff.
            Assert.Equal(TimeSpan.FromSeconds(2), delays[0]);
        }
        finally
        {
            Retry.DelayFunc = (delay, ct) => Task.Delay(delay, ct);
        }
    }

    [Fact]
    public async Task GetOptionPricesAsync_500_RetriesWithBackoff()
    {
        var handler = new RoutingHttpMessageHandler(ValidOptionsJson);
        handler.SetFirstOptionsResponse(HttpStatusCode.InternalServerError);
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var delays = CaptureDelays();
        try
        {
            var quotes = await provider.GetOptionPricesAsync("AAPL");

            Assert.NotEmpty(quotes);

            // 500 → transient, retried once (initial + 1 retry = success on 2nd attempt)
            Assert.Single(delays);

            // Default RetryOptions: BaseDelay=250ms, attempt 0 → 250ms
            Assert.Equal(TimeSpan.FromMilliseconds(250), delays[0]);
        }
        finally
        {
            Retry.DelayFunc = (delay, ct) => Task.Delay(delay, ct);
        }
    }

    [Fact]
    public async Task GetOptionPricesAsync_ScopeDTEWindow_FiltersByDaysToExpiry()
    {
        var handler = new RoutingHttpMessageHandler(ValidOptionsJson);
        using var client = new HttpClient(handler);

        // Pinned clock: 2025-12-30
        // Expiry 2026-01-02 → DTE = 3
        // Expiry 2026-01-30 → DTE = 31
        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var scope = new OptionScope { MinExpiryDays = 3, MaxExpiryDays = 3 };
        var quotes = await provider.GetOptionPricesAsync("AAPL", scope);

        // Only the 2026-01-02 expiry is in scope (DTE=3), which has 2 calls + 2 puts = 4
        Assert.Equal(4, quotes.Count);
        Assert.All(quotes, q => Assert.Equal(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Unspecified), q.Expiry));
    }

    [Fact]
    public async Task GetOptionPricesAsync_ScopeNullWindow_KeepsAllExpiries()
    {
        var handler = new RoutingHttpMessageHandler(ValidOptionsJson);
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var quotes = await provider.GetOptionPricesAsync("AAPL", new OptionScope { MinExpiryDays = null, MaxExpiryDays = null });

        // No DTE filter → all 6 contracts
        Assert.Equal(6, quotes.Count);
    }

    [Fact]
    public async Task GetOptionPricesAsync_ScopeStrikeRange_FiltersByStrike()
    {
        var handler = new RoutingHttpMessageHandler(ValidOptionsJson);
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var scope = new OptionScope { MinStrike = 170.0, MaxStrike = 170.0 };
        var quotes = await provider.GetOptionPricesAsync("AAPL", scope);

        // Only strike 170 contracts: 2 expiries × 2 sides = 4
        Assert.Equal(4, quotes.Count);
        Assert.All(quotes, q => Assert.True(Math.Abs(q.Strike - 170.0) < 1e-9));
    }

    [Fact]
    public async Task GetOptionPricesAsync_ScopeCallsOnly_ReturnsOnlyCalls()
    {
        var handler = new RoutingHttpMessageHandler(ValidOptionsJson);
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var quotes = await provider.GetOptionPricesAsync("AAPL", new OptionScope { Right = OptionRights.Calls });

        Assert.All(quotes, q => Assert.Equal(OptionRight.Call, q.Right));

        // 2 calls (first expiry) + 1 call (second expiry) = 3 total calls
        Assert.Equal(3, quotes.Count);
    }

    [Fact]
    public async Task GetOptionPricesAsync_ScopePutsOnly_ReturnsOnlyPuts()
    {
        var handler = new RoutingHttpMessageHandler(ValidOptionsJson);
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var quotes = await provider.GetOptionPricesAsync("AAPL", new OptionScope { Right = OptionRights.Puts });

        Assert.All(quotes, q => Assert.Equal(OptionRight.Put, q.Right));

        // 2 puts (first expiry) + 1 put (second expiry) = 3 total puts
        Assert.Equal(3, quotes.Count);
    }

    [Fact]
    public async Task GetOptionPricesAsync_ScopeCombined_FiltersAllDimensions()
    {
        var handler = new RoutingHttpMessageHandler(ValidOptionsJson);
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var scope = new OptionScope
        {
            MinExpiryDays = 3,
            MaxExpiryDays = 3,
            MinStrike = 170.0,
            MaxStrike = 170.0,
            Right = OptionRights.Calls,
        };
        var quotes = await provider.GetOptionPricesAsync("AAPL", scope);

        // Only: expiry DTE=3 (Jan 2), strike 170, calls → 1 contract
        Assert.Single(quotes);
        var q = quotes[0];
        Assert.Equal("AAPL  260102C00170000", q.ContractId);
        Assert.Equal(170.0, q.Strike);
        Assert.Equal(OptionRight.Call, q.Right);
        Assert.Equal(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Unspecified), q.Expiry);
    }

    [Fact]
    public async Task GetOptionPricesAsync_EmptyResult_ReturnsEmptyList()
    {
        var handler = new RoutingHttpMessageHandler(EmptyOptionsJson);
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var quotes = await provider.GetOptionPricesAsync("AAPL");

        Assert.Empty(quotes);
    }

    [Fact]
    public async Task GetOptionPricesAsync_NullSymbol_ThrowsArgumentException()
    {
        using var client = CreateMockClient(ValidOptionsJson);
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentNullException>(() => provider.GetOptionPricesAsync(null!));
    }

    [Fact]
    public async Task GetOptionPricesAsync_EmptySymbol_ThrowsArgumentException()
    {
        using var client = CreateMockClient(ValidOptionsJson);
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentException>(() => provider.GetOptionPricesAsync(string.Empty));
    }

    [Fact]
    public async Task GetOptionPricesAsync_WhitespaceSymbol_ThrowsArgumentException()
    {
        using var client = CreateMockClient(ValidOptionsJson);
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentException>(() => provider.GetOptionPricesAsync("   "));
    }

    [Fact]
    public async Task GetOptionPricesAsync_CancellationToken_ThrowsWhenAlreadyCancelled()
    {
        using var client = CreateMockClient(ValidOptionsJson);
        var provider = new YahooFinanceProvider(client);

        using var cts = new CancellationTokenSource();
#pragma warning disable S6966 // Await CancelAsync instead — CancellationTokenSource only has synchronous Cancel()
        cts.Cancel();
#pragma warning restore S6966

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            provider.GetOptionPricesAsync("AAPL", cancellationToken: cts.Token));
    }

    [Fact]
    public async Task GetOptionPricesAsync_MissingEntryExpiry_UsesContractLastTradeDateFallback()
    {
        var handler = new RoutingHttpMessageHandler(FallbackExpiryOptionsJson);
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var quotes = await provider.GetOptionPricesAsync("AAPL");

        Assert.Single(quotes);
        var quote = quotes[0];
        Assert.Equal("AAPL", quote.Symbol);
        Assert.Equal("AAPL  260102C00170000", quote.ContractId);
        Assert.Equal(OptionRight.Call, quote.Right);
        Assert.Equal(170.0, quote.Strike);
        Assert.Equal(5.20, quote.Bid);
        Assert.Equal(5.40, quote.Ask);
        Assert.Equal(5.30, quote.Last);

        // 1767225600 = 2026-01-01T00:00:00Z
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), quote.Expiry);
    }

    [Fact]
    public async Task GetOptionPricesAsync_AllNullPrices_FiltersOutContract()
    {
        var optionsJson = """
        {
          "optionChain": {
            "result": [{
              "underlyingSymbol": "TEST",
              "expirationDates": [1767312000],
              "strikes": [150],
              "options": [
                {
                  "expirationDate": 1767398400,
                  "calls": [
                    {
                      "contractSymbol": "TEST  260103C00150000",
                      "strike": 150.0,
                      "lastPrice": null,
                      "bid": null,
                      "ask": null,
                      "lastTradeDate": 1735689600
                    }
                  ],
                  "puts": []
                }
              ]
            }],
            "error": null
          }
        }
        """;

        var handler = new RoutingHttpMessageHandler(optionsJson);
        handler.SetFirstOptionsResponse(HttpStatusCode.OK, new Dictionary<string, string> { { "Set-Cookie", "A=1" } });
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);

        var quotes = await provider.GetOptionPricesAsync("TEST");

        // All-null prices should be filtered out.
        Assert.Empty(quotes);
    }

    [Fact]
    public async Task GetOptionPricesAsync_PartialNullPrices_KeepsContract()
    {
        var optionsJson = """
        {
          "optionChain": {
            "result": [{
              "underlyingSymbol": "TEST",
              "expirationDates": [1767312000],
              "strikes": [150],
              "options": [
                {
                  "expirationDate": 1767398400,
                  "calls": [
                    {
                      "contractSymbol": "TEST  260103C00150000",
                      "strike": 150.0,
                      "lastPrice": 2.50,
                      "bid": null,
                      "ask": null,
                      "lastTradeDate": 1735689600
                    }
                  ],
                  "puts": []
                }
              ]
            }],
            "error": null
          }
        }
        """;

        var handler = new RoutingHttpMessageHandler(optionsJson);
        handler.SetFirstOptionsResponse(HttpStatusCode.OK, new Dictionary<string, string> { { "Set-Cookie", "A=1" } });
        using var client = new HttpClient(handler);

        var provider = new YahooFinanceProvider(client);

        var quotes = await provider.GetOptionPricesAsync("TEST");

        // At least one non-null price keeps the contract.
        Assert.Single(quotes);
        var quote = quotes[0];
        Assert.Equal("TEST", quote.Symbol);
        Assert.Equal(2.50, quote.Last);
        Assert.Null(quote.Bid);
        Assert.Null(quote.Ask);
    }

    [Fact]
    public async Task GetOptionPricesAsync_SendsBrowserUserAgentOnAllOptionsRequests()
    {
        const string optionsJson = """
            {
              "optionChain": {
                "result": [{
                  "options": [{
                    "expirationDate": 1768521600,
                    "calls": [{
                      "contractSymbol": "TEST  260116C00150000",
                      "strike": 150.0,
                      "lastPrice": 2.5,
                      "bid": 2.4,
                      "ask": 2.6,
                      "expiration": 1768521600
                    }],
                    "puts": []
                  }]
                }],
                "error": null
              }
            }
            """;

        var handler = new ScriptedOptionsHandler(optionsJson);
        using var httpClient = new HttpClient(handler);
        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("OpenQuant.NET/0.1.0");
        var provider = new YahooFinanceProvider(httpClient);

        var quotes = await provider.GetOptionPricesAsync("TEST");

        Assert.Single(quotes);
        Assert.Contains(handler.Requests, r => r.Url.Contains("fc.yahoo.com", StringComparison.Ordinal));
        Assert.Contains(handler.Requests, r => r.Url.Contains("/v1/test/getcrumb", StringComparison.Ordinal));
        Assert.Contains(handler.Requests, r => r.Url.Contains("/v7/finance/options/", StringComparison.Ordinal));
        Assert.All(handler.Requests, r => Assert.StartsWith("Mozilla/5.0", r.UserAgent));
    }

    [Fact]
    public async Task GetOptionPricesAsync_Crumb429_HonoursRetryAfterHeader()
    {
        var handler = new ScriptedOptionsHandler(SampleOptionsJson);
        handler.CrumbResponses.Enqueue(() =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            r.Headers.TryAddWithoutValidation("Retry-After", "2");
            return r;
        });
        handler.CrumbResponses.Enqueue(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("testcrumb", Encoding.UTF8, "text/plain"),
        });
        using var httpClient = new HttpClient(handler);
        var provider = new YahooFinanceProvider(httpClient);
        var delays = CaptureDelays();

        IReadOnlyList<OptionQuote> quotes;
        try
        {
            quotes = await provider.GetOptionPricesAsync("TEST");
        }
        finally
        {
            Retry.DelayFunc = (delay, ct) => Task.Delay(delay, ct);
        }

        Assert.Equal(new[] { TimeSpan.FromSeconds(2) }, delays);
        Assert.Single(quotes);
    }

    [Fact]
    public async Task GetOptionPricesAsync_Crumb404_IsNotRetried()
    {
        var handler = new ScriptedOptionsHandler(SampleOptionsJson);
        handler.CrumbResponses.Enqueue(() => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var httpClient = new HttpClient(handler);
        var provider = new YahooFinanceProvider(httpClient);
        var delays = CaptureDelays();

        try
        {
            await Assert.ThrowsAnyAsync<HttpRequestException>(() => provider.GetOptionPricesAsync("TEST"));
        }
        finally
        {
            Retry.DelayFunc = (delay, ct) => Task.Delay(delay, ct);
        }

        Assert.Empty(delays);
        Assert.Single(handler.Requests, r => r.Url.Contains("/v1/test/getcrumb", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GetOptionPricesAsync_Crumb401_RefreshesCookieAndRetriesOnce()
    {
        var handler = new ScriptedOptionsHandler(SampleOptionsJson);
        handler.CrumbResponses.Enqueue(() => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        handler.CrumbResponses.Enqueue(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("testcrumb", Encoding.UTF8, "text/plain"),
        });
        using var httpClient = new HttpClient(handler);
        var provider = new YahooFinanceProvider(httpClient);

        var quotes = await provider.GetOptionPricesAsync("TEST");

        Assert.Single(quotes);
        Assert.Equal(2, handler.Requests.Count(r => r.Url.Contains("/v1/test/getcrumb", StringComparison.Ordinal)));
        Assert.Equal(2, handler.Requests.Count(r => r.Url.Contains("fc.yahoo.com", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task GetOptionPricesAsync_CustomBaseUriPort_IsPreservedInUrls()
    {
        var handler = new ScriptedOptionsHandler(SampleOptionsJson);
        using var httpClient = new HttpClient(handler);
        var provider = new YahooFinanceProvider(httpClient, new Uri("https://localhost:8443/v8/finance/chart"));

        var quotes = await provider.GetOptionPricesAsync("TEST");

        Assert.Single(quotes);
        Assert.Contains(handler.Requests, r => r.Url.Contains("localhost:8443/v1/test/getcrumb", StringComparison.Ordinal));
        Assert.Contains(handler.Requests, r => r.Url.Contains("localhost:8443/v7/finance/options/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GetOptionPricesAsync_ContractExpirationPreferredOverLastTradeDate()
    {
        const string optionsJson = """
            {
              "optionChain": {
                "result": [{
                  "options": [{
                    "calls": [{
                      "contractSymbol": "TEST  260116C00150000",
                      "strike": 150.0,
                      "lastPrice": 2.5,
                      "bid": 2.4,
                      "ask": 2.6,
                      "expiration": 1768521600,
                      "lastTradeDate": 1766275200
                    }],
                    "puts": []
                  }]
                }],
                "error": null
              }
            }
            """;

        var handler = new ScriptedOptionsHandler(optionsJson);
        using var httpClient = new HttpClient(handler);
        var provider = new YahooFinanceProvider(httpClient);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        var unscoped = await provider.GetOptionPricesAsync("TEST");
        var scoped = await provider.GetOptionPricesAsync("TEST", new OptionScope { MinExpiryDays = 17, MaxExpiryDays = 17 });

        Assert.Single(unscoped);
        Assert.Equal(new DateTime(2026, 1, 16, 0, 0, 0, DateTimeKind.Utc), unscoped[0].Expiry);
        Assert.Single(scoped);
    }

    // Legacy string overload tests
    [Fact]
    public async Task GetHistoricalCandlesAsync_WithStringSymbol_ReturnsParsedCandlesAndCapturesRequestUri()
    {
        (var client, var handler) = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetHistoricalCandlesAsync(
            "AAPL",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.Equal(2, candles.Count);
        Assert.Equal(104.0m, candles[0].Close);
        Assert.Equal(106.0m, candles[1].Close);
        Assert.NotNull(handler.CapturedRequestUri);
        Assert.Contains("AAPL", handler.CapturedRequestUri);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_WithStringSymbol_ClassShare_PassthroughSymbol()
    {
        (var client, var handler) = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        await provider.GetHistoricalCandlesAsync(
            "BRK.B",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.NotNull(handler.CapturedRequestUri);

        // The string overload passes the symbol directly without translation,
        // so the dot is preserved in the request URI.
        Assert.Contains("BRK.B", handler.CapturedRequestUri);
    }

    [Fact]
    public async Task GetCandlesAsync_WithStringSymbol_UsesSymbolInRequestUri()
    {
        (var client, var handler) = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        await provider.GetCandlesAsync(
            "MSFT",
            DateTimeOffset.UtcNow,
            10);

        Assert.NotNull(handler.CapturedRequestUri);
        Assert.Contains("MSFT", handler.CapturedRequestUri);
    }

    [Fact]
    public async Task GetLatestCandleAsync_WithStringSymbol_UsesSymbolInRequestUri()
    {
        (var client, var handler) = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        await provider.GetLatestCandleAsync("TSLA");

        Assert.NotNull(handler.CapturedRequestUri);
        Assert.Contains("TSLA", handler.CapturedRequestUri);
        Assert.Contains("range=1d", handler.CapturedRequestUri);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_StringAndCanonicalOverloads_ProduceIdenticalUriForSameSymbol()
    {
        (var client, var handler) = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        var symbol = "AAPL";
        await provider.GetHistoricalCandlesAsync(
            symbol,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);
        var stringUri = handler.CapturedRequestUri;

        (client, handler) = CreateMockClient(ValidChartJson);
        provider = new YahooFinanceProvider(client);

        var canonicalSymbol = new CanonicalSymbol(symbol, AssetClass.Stock, "USD", "XNYS");
        await provider.GetHistoricalCandlesAsync(
            canonicalSymbol,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);
        var canonicalUri = handler.CapturedRequestUri;

        Assert.Equal(stringUri, canonicalUri);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_StringAndCanonicalOverloads_DifferForClassShare()
    {
        (var client, var handler) = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        var symbol = "BRK.B";
        await provider.GetHistoricalCandlesAsync(
            symbol,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);
        var stringUri = handler.CapturedRequestUri;

        (client, handler) = CreateMockClient(ValidChartJson);
        provider = new YahooFinanceProvider(client);

        var canonicalSymbol = new CanonicalSymbol(symbol, AssetClass.Stock, "USD", "XNYS");
        await provider.GetHistoricalCandlesAsync(
            canonicalSymbol,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);
        var canonicalUri = handler.CapturedRequestUri;

        // String overload passes "BRK.B" directly; canonical overload translates to "BRK B".
        Assert.Contains("BRK.B", stringUri);
        Assert.Contains("BRK-B", canonicalUri);
        Assert.NotEqual(stringUri, canonicalUri);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_StringSymbol_NullSymbol_ThrowsArgumentNullException()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            provider.GetHistoricalCandlesAsync((string?)null!, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_StringSymbol_EmptySymbol_ThrowsArgumentException()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            provider.GetHistoricalCandlesAsync(string.Empty, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_StringSymbol_WhitespaceSymbol_ThrowsArgumentException()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            provider.GetHistoricalCandlesAsync("   ", DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task GetCandlesAsync_StringSymbol_NullSymbol_ThrowsArgumentNullException()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            provider.GetCandlesAsync((string?)null!, DateTimeOffset.UtcNow, 10));
    }

    [Fact]
    public async Task GetCandlesAsync_StringSymbol_EmptySymbol_ThrowsArgumentException()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            provider.GetCandlesAsync(string.Empty, DateTimeOffset.UtcNow, 10));
    }

    [Fact]
    public async Task GetCandlesAsync_StringSymbol_CountLessThanOne_ThrowsArgumentOutOfRangeException()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            provider.GetCandlesAsync("AAPL", DateTimeOffset.UtcNow, 0));
    }

    [Fact]
    public async Task GetLatestCandleAsync_StringSymbol_NullSymbol_ThrowsArgumentNullException()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            provider.GetLatestCandleAsync((string?)null!));
    }

    [Fact]
    public async Task GetLatestCandleAsync_StringSymbol_EmptySymbol_ThrowsArgumentException()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            provider.GetLatestCandleAsync(string.Empty));
    }

    [Fact]
    public async Task GetLatestCandleAsync_StringSymbol_WhitespaceSymbol_ThrowsArgumentException()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            provider.GetLatestCandleAsync("  \t  "));
    }

    [Fact]
    public async Task GetCandlesAsync_StringAndCanonicalOverloads_ProduceIdenticalUriForSameSymbol()
    {
        (var client, var handler) = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        var symbol = "MSFT";
        await provider.GetCandlesAsync(symbol, DateTimeOffset.UtcNow, 10);
        var stringUri = handler.CapturedRequestUri;

        (client, handler) = CreateMockClient(ValidChartJson);
        provider = new YahooFinanceProvider(client);

        var canonicalSymbol = new CanonicalSymbol(symbol, AssetClass.Stock, "USD", "XNYS");
        await provider.GetCandlesAsync(canonicalSymbol, DateTimeOffset.UtcNow, 10);
        var canonicalUri = handler.CapturedRequestUri;

        Assert.Equal(stringUri, canonicalUri);
    }

    [Fact]
    public async Task GetLatestCandleAsync_StringAndCanonicalOverloads_ProduceIdenticalUriForSameSymbol()
    {
        (var client, var handler) = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        var symbol = "GOOGL";
        await provider.GetLatestCandleAsync(symbol);
        var stringUri = handler.CapturedRequestUri;

        (client, handler) = CreateMockClient(ValidChartJson);
        provider = new YahooFinanceProvider(client);

        var canonicalSymbol = new CanonicalSymbol(symbol, AssetClass.Stock, "USD", "XNYS");
        await provider.GetLatestCandleAsync(canonicalSymbol);
        var canonicalUri = handler.CapturedRequestUri;

        Assert.Equal(stringUri, canonicalUri);
    }

    private static (HttpClient Client, FakeHttpMessageHandler Handler) CreateMockClient(string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        var handler = new FakeHttpMessageHandler(json, status);
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        return (client, handler);
    }

    /// <summary>
    /// Overload for tests that only need an <see cref="HttpClient"/> (e.g. option tests using
    /// <see cref="RoutingHttpMessageHandler"/> or <see cref="ScriptedOptionsHandler"/>).
    /// </summary>
    private static HttpClient CreateMockClient(HttpMessageHandler handler, HttpStatusCode status = HttpStatusCode.OK)
    {
        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        return new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
    }

    private static List<TimeSpan> CaptureDelays()
    {
        var delays = new List<TimeSpan>();
        Retry.DelayFunc = (delay, _) =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        };
        return delays;
    }

    /// <summary>
    /// A minimal <see cref="HttpMessageHandler"/> that returns a canned JSON response.
    /// </summary>
    private sealed class FakeHttpMessageHandler(string json, HttpStatusCode statusCode) : HttpMessageHandler
    {
        public string? CapturedRequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CapturedRequestUri = request.RequestUri?.ToString();
            var response = new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            return Task.FromResult(response);
        }
    }

    /// <summary>
    /// A stateful <see cref="HttpMessageHandler"/> that routes requests by URL path and
    /// returns different responses per request. Records all requested URLs.
    /// </summary>
    private sealed class RoutingHttpMessageHandler : HttpMessageHandler
    {
        private readonly string _defaultOptionsJson;
        private readonly List<OptionsResponseConfig> _optionsResponses = [];
        private readonly List<string> _requestedUrls = [];
        private int _optionsCallIndex = 0;

        public RoutingHttpMessageHandler(string defaultOptionsJson)
        {
            _defaultOptionsJson = defaultOptionsJson;
        }

        public IReadOnlyList<string> RequestedUrls => _requestedUrls;

        /// <summary>
        /// Configures the response for the first options request.
        /// </summary>
        public void SetFirstOptionsResponse(HttpStatusCode status, Dictionary<string, string>? headers = null)
        {
            _optionsResponses.Clear();
            _optionsResponses.Add(new OptionsResponseConfig(status, headers));
        }

        /// <summary>
        /// Configures all options requests to return the same status.
        /// </summary>
        public void SetAllOptionsResponses(HttpStatusCode status)
        {
            _optionsResponses.Clear();
            _optionsResponses.Add(new OptionsResponseConfig(status, null));
            _optionsResponses.Add(new OptionsResponseConfig(status, null));
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString() ?? string.Empty;
            _requestedUrls.Add(url);

            // Cookie request: return 404 with Set-Cookie header.
            if (url.Contains("fc.yahoo.com"))
            {
                var response = new HttpResponseMessage(HttpStatusCode.NotFound);
                response.Headers.Add("Set-Cookie", "A=1; path=/; HttpOnly");
                return Task.FromResult(response);
            }

            // Crumb request: return plain text crumb.
            if (url.Contains("/v1/test/getcrumb"))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("testcrumb", Encoding.UTF8, "text/plain"),
                });
            }

            // Options request: route to configured response or default.
            if (url.Contains("/v7/finance/options/"))
            {
                if (_optionsResponses.Count > 0 && _optionsCallIndex < _optionsResponses.Count)
                {
                    var config = _optionsResponses[_optionsCallIndex++];
                    var response = new HttpResponseMessage(config.status)
                    {
                        Content = new StringContent(
                            config.status == HttpStatusCode.OK
                                ? _defaultOptionsJson
                                : "{\"error\": {\"code\": \"Unauthorized\"}}",
                            Encoding.UTF8,
                            "application/json"),
                    };
                    if (config.headers is not null)
                    {
                        foreach (var header in config.headers)
                        {
                            response.Headers.Add(header.Key, header.Value);
                        }
                    }

                    // If we only have one configured response, keep reusing it (for 401-once test).
                    if (_optionsResponses.Count == 1)
                    {
                        // After the first use, fall through to default.
                        _optionsCallIndex = int.MaxValue;
                    }

                    return Task.FromResult(response);
                }

                // Default: return the valid options JSON.
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(_defaultOptionsJson, Encoding.UTF8, "application/json"),
                });
            }

            // Fallback: 404.
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private sealed record OptionsResponseConfig(HttpStatusCode status, Dictionary<string, string>? headers);
    }

    /// <summary>
    /// Routes cookie, crumb, and options requests and records each request's URL and User-Agent.
    /// </summary>
    private sealed class ScriptedOptionsHandler : HttpMessageHandler
    {
        private readonly string _optionsJson;

        public ScriptedOptionsHandler(string optionsJson)
        {
            _optionsJson = optionsJson;
        }

        public Queue<Func<HttpResponseMessage>> CrumbResponses { get; } = new();

        public Queue<Func<HttpResponseMessage>> OptionsResponses { get; } = new();

        public List<(string Url, string? UserAgent)> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString() ?? string.Empty;
            var userAgent = request.Headers.TryGetValues("User-Agent", out var values)
                ? string.Join(" ", values)
                : null;
            Requests.Add((url, userAgent));

            if (url.Contains("fc.yahoo.com", StringComparison.Ordinal))
            {
                var cookieResponse = new HttpResponseMessage(HttpStatusCode.NotFound);
                cookieResponse.Headers.TryAddWithoutValidation("Set-Cookie", "A=1; path=/; HttpOnly");
                return Task.FromResult(cookieResponse);
            }

            if (url.Contains("/v1/test/getcrumb", StringComparison.Ordinal))
            {
                if (CrumbResponses.Count > 0)
                {
                    return Task.FromResult(CrumbResponses.Dequeue()());
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("testcrumb", Encoding.UTF8, "text/plain"),
                });
            }

            if (OptionsResponses.Count > 0)
            {
                return Task.FromResult(OptionsResponses.Dequeue()());
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_optionsJson, Encoding.UTF8, "application/json"),
            });
        }
    }

    /// <summary>
    /// A fake <see cref="ISymbolTranslator"/> that returns a fixed translation for testing.
    /// </summary>
    private sealed class FakeCustomSymbolTranslator : ISymbolTranslator
    {
        public CanonicalSymbol FromIbContract(IBApi.Contract contract) =>
            DefaultSymbolTranslator.Instance.FromIbContract(contract);

        public CanonicalSymbol FromYahooSymbol(string symbol) =>
            DefaultSymbolTranslator.Instance.FromYahooSymbol(symbol);

        public IBApi.Contract ToIbContract(CanonicalSymbol symbol) =>
            DefaultSymbolTranslator.Instance.ToIbContract(symbol);

        public string ToYahooSymbol(CanonicalSymbol symbol) => "AAPL-FOR-TEST";
    }
}
    {
        var handler = new FakeHttpMessageHandler(json, status);
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        return (client, handler);
    }

    private static List<TimeSpan> CaptureDelays()
    {
        var delays = new List<TimeSpan>();
        Retry.DelayFunc = (delay, _) =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        };
        return delays;
    }

    /// <summary>
    /// A minimal <see cref="HttpMessageHandler"/> that returns a canned JSON response.
    /// </summary>
    private sealed class FakeHttpMessageHandler(string json, HttpStatusCode statusCode) : HttpMessageHandler
    {
        public string? CapturedRequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CapturedRequestUri = request.RequestUri?.ToString();
            var response = new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            return Task.FromResult(response);
        }
    }

    /// <summary>
    /// A stateful <see cref="HttpMessageHandler"/> that routes requests by URL path and
    /// returns different responses per request. Records all requested URLs.
    /// </summary>
    private sealed class RoutingHttpMessageHandler : HttpMessageHandler
    {
        private readonly string _defaultOptionsJson;
        private readonly List<OptionsResponseConfig> _optionsResponses = [];
        private readonly List<string> _requestedUrls = [];
        private int _optionsCallIndex = 0;

        public RoutingHttpMessageHandler(string defaultOptionsJson)
        {
            _defaultOptionsJson = defaultOptionsJson;
        }

        public IReadOnlyList<string> RequestedUrls => _requestedUrls;

        /// <summary>
        /// Configures the response for the first options request.
        /// </summary>
        public void SetFirstOptionsResponse(HttpStatusCode status, Dictionary<string, string>? headers = null)
        {
            _optionsResponses.Clear();
            _optionsResponses.Add(new OptionsResponseConfig(status, headers));
        }

        /// <summary>
        /// Configures all options requests to return the same status.
        /// </summary>
        public void SetAllOptionsResponses(HttpStatusCode status)
        {
            _optionsResponses.Clear();
            _optionsResponses.Add(new OptionsResponseConfig(status, null));
            _optionsResponses.Add(new OptionsResponseConfig(status, null));
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString() ?? string.Empty;
            _requestedUrls.Add(url);

            // Cookie request: return 404 with Set-Cookie header.
            if (url.Contains("fc.yahoo.com"))
            {
                var response = new HttpResponseMessage(HttpStatusCode.NotFound);
                response.Headers.Add("Set-Cookie", "A=1; path=/; HttpOnly");
                return Task.FromResult(response);
            }

            // Crumb request: return plain text crumb.
            if (url.Contains("/v1/test/getcrumb"))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("testcrumb", Encoding.UTF8, "text/plain"),
                });
            }

            // Options request: route to configured response or default.
            if (url.Contains("/v7/finance/options/"))
            {
                if (_optionsResponses.Count > 0 && _optionsCallIndex < _optionsResponses.Count)
                {
                    var config = _optionsResponses[_optionsCallIndex++];
                    var response = new HttpResponseMessage(config.status)
                    {
                        Content = new StringContent(
                            config.status == HttpStatusCode.OK
                                ? _defaultOptionsJson
                                : "{\"error\": {\"code\": \"Unauthorized\"}}",
                            Encoding.UTF8,
                            "application/json"),
                    };
                    if (config.headers is not null)
                    {
                        foreach (var header in config.headers)
                        {
                            response.Headers.Add(header.Key, header.Value);
                        }
                    }

                    // If we only have one configured response, keep reusing it (for 401-once test).
                    if (_optionsResponses.Count == 1)
                    {
                        // After the first use, fall through to default.
                        _optionsCallIndex = int.MaxValue;
                    }

                    return Task.FromResult(response);
                }

                // Default: return the valid options JSON.
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(_defaultOptionsJson, Encoding.UTF8, "application/json"),
                });
            }

            // Fallback: 404.
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private sealed record OptionsResponseConfig(HttpStatusCode status, Dictionary<string, string>? headers);
    }

    /// <summary>
    /// Routes cookie, crumb, and options requests and records each request's URL and User-Agent.
    /// </summary>
    private sealed class ScriptedOptionsHandler : HttpMessageHandler
    {
        private readonly string _optionsJson;

        public ScriptedOptionsHandler(string optionsJson)
        {
            _optionsJson = optionsJson;
        }

        public Queue<Func<HttpResponseMessage>> CrumbResponses { get; } = new();

        public Queue<Func<HttpResponseMessage>> OptionsResponses { get; } = new();

        public List<(string Url, string? UserAgent)> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString() ?? string.Empty;
            var userAgent = request.Headers.TryGetValues("User-Agent", out var values)
                ? string.Join(" ", values)
                : null;
            Requests.Add((url, userAgent));

            if (url.Contains("fc.yahoo.com", StringComparison.Ordinal))
            {
                var cookieResponse = new HttpResponseMessage(HttpStatusCode.NotFound);
                cookieResponse.Headers.TryAddWithoutValidation("Set-Cookie", "A=1; path=/; HttpOnly");
                return Task.FromResult(cookieResponse);
            }

            if (url.Contains("/v1/test/getcrumb", StringComparison.Ordinal))
            {
                if (CrumbResponses.Count > 0)
                {
                    return Task.FromResult(CrumbResponses.Dequeue()());
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("testcrumb", Encoding.UTF8, "text/plain"),
                });
            }

            if (OptionsResponses.Count > 0)
            {
                return Task.FromResult(OptionsResponses.Dequeue()());
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_optionsJson, Encoding.UTF8, "application/json"),
            });
        }
    }

    /// <summary>
    /// A fake <see cref="ISymbolTranslator"/> that returns a fixed translation for testing.
    /// </summary>
    private sealed class FakeCustomSymbolTranslator : ISymbolTranslator
    {
        public CanonicalSymbol FromIbContract(IBApi.Contract contract) =>
            DefaultSymbolTranslator.Instance.FromIbContract(contract);

        public CanonicalSymbol FromYahooSymbol(string symbol) =>
            DefaultSymbolTranslator.Instance.FromYahooSymbol(symbol);

        public IBApi.Contract ToIbContract(CanonicalSymbol symbol) =>
            DefaultSymbolTranslator.Instance.ToIbContract(symbol);

        public string ToYahooSymbol(CanonicalSymbol symbol) => "AAPL-FOR-TEST";
    }
}
