using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using IBApi;
using OpenQuant.Infrastructure;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;
using OpenQuant.Providers.YahooFinance;
using OpenQuant.Providers.YahooFinance.Dto;
using Xunit;
using Xunit.Abstractions;

namespace OpenQuant.Tests.Performance;

/// <summary>
/// Measures the in-process orchestration overhead of <c>GetOptionPricesAsync</c>
/// for both Yahoo Finance and Interactive Brokers providers with a large mocked
/// payload (~1000 contracts).  Network time is excluded; only deserialization,
/// scope filtering, and mapping are measured.  Budget: &lt; 50 ms (A6).
/// </summary>
public class OptionRetrievalBudgetTests
{
    private const int ExpiryCount = 10;
    private const int StrikeCount = 50;

    private readonly ITestOutputHelper _output;

    public OptionRetrievalBudgetTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    /// Verifies that Yahoo Finance deserializes a ~1000-contract payload,
    /// applies the scope filter, maps to <see cref="OptionQuote"/>, and returns
    /// within the 50 ms budget when network time is zeroed out.
    /// </summary>
    [Fact]
    public async Task Yahoo_GetOptionPricesAsync_ThousandQuotes_Under50Milliseconds()
    {
        // Build a ~1000-contract payload by constructing the DTO object graph.
        var expiries = new List<DateTimeOffset>();
        var baseDate = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < ExpiryCount; i++)
        {
            expiries.Add(baseDate.AddDays(i * 7)); // weekly expiries
        }

        var strikes = new List<double>();
        for (var i = 0; i < StrikeCount; i++)
        {
            strikes.Add(100.0 + (2.5 * i));
        }

        var expirationDates = expiries.Select(e => e.ToUnixTimeSeconds()).ToList();

        var optionExpirations = new List<YahooOptionExpiration>();
        foreach (var expiry in expiries)
        {
            var calls = new List<YahooOptionContract>();
            var puts = new List<YahooOptionContract>();

            foreach (var strike in strikes)
            {
                var rightStr = strike % 5 == 0 ? "C" : "P"; // alternate sides for variety
                var contractSymbol = $"AAPL  {expiry.UtcDateTime:yyMMdd}{rightStr}{(int)(strike * 1000):D6}";
                var lastTradeUnix = expiry.ToUnixTimeSeconds();

                calls.Add(new YahooOptionContract
                {
                    ContractSymbol = contractSymbol,
                    Strike = strike,
                    Currency = "USD",
                    Bid = strike * 0.01,
                    Ask = strike * 0.02,
                    LastPrice = strike * 0.015,
                    LastTradeDate = lastTradeUnix,
                });

                puts.Add(new YahooOptionContract
                {
                    ContractSymbol = contractSymbol.Replace("C", "P"),
                    Strike = strike,
                    Currency = "USD",
                    Bid = strike * 0.005,
                    Ask = strike * 0.015,
                    LastPrice = strike * 0.01,
                    LastTradeDate = lastTradeUnix,
                });
            }

            optionExpirations.Add(new YahooOptionExpiration
            {
                ExpirationDate = expiry.ToUnixTimeSeconds(),
                Calls = calls,
                Puts = puts,
            });
        }

        var chainResult = new YahooOptionChainResult
        {
            UnderlyingSymbol = "AAPL",
            ExpirationDates = expirationDates,
            Strikes = strikes,
            Options = optionExpirations,
        };

        var chain = new YahooOptionChain
        {
            Result = new List<YahooOptionChainResult> { chainResult },
        };

        var response = new YahooOptionChainResponse
        {
            OptionChain = chain,
        };

        var payload = JsonSerializer.Serialize(response);

        // Mock HttpClient with routing handler.
        var handler = new RoutingHttpMessageHandler(payload);
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };

        var provider = new YahooFinanceProvider(httpClient);
        provider.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

        // Warm-up runs (JIT, GC cold cache).
        for (var i = 0; i < 5; i++)
        {
            _ = await provider.GetOptionPricesAsync("AAPL");
        }

        // Measure 5 runs, take the minimum.
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var measured = new List<TimeSpan>();
        for (var i = 0; i < 5; i++)
        {
            stopwatch.Restart();
            _ = await provider.GetOptionPricesAsync("AAPL");
            stopwatch.Stop();
            measured.Add(stopwatch.Elapsed);
        }

        var minimum = measured.Min();

        // Sanity: should have ~1000 quotes.
        var sanityQuotes = await provider.GetOptionPricesAsync("AAPL");
        Assert.True(sanityQuotes.Count >= 900, $"Expected at least 900 quotes but got {sanityQuotes.Count}");

        // Budget assertion.
        _output.WriteLine($"Yahoo orchestration overhead: {minimum.TotalMilliseconds:F2} ms");
        Assert.True(
            minimum < TimeSpan.FromMilliseconds(50),
            $"Yahoo orchestration overhead exceeded 50 ms budget: {minimum.TotalMilliseconds:F2} ms");
    }

    /// <summary>
    /// Verifies that Interactive Brokers scope filtering, semaphore fan-out,
    /// and mapping complete within the 50 ms budget when the fake client
    /// returns 1000 in-scope contracts with instant snapshots.
    /// </summary>
    [Fact]
    public async Task Ib_GetOptionPricesAsync_ThousandContracts_Under50Milliseconds()
    {
        var expiries = new List<string>();
        var baseDate = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < ExpiryCount; i++)
        {
            expiries.Add(baseDate.AddDays(i * 7).ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        }

        var strikes = new List<double>();
        for (var i = 0; i < StrikeCount; i++)
        {
            strikes.Add(100.0 + (2.5 * i));
        }

        // Build 1000 ContractDetails (10 expiries x 50 strikes x 2 sides).
        var allDetails = new List<ContractDetails>();
        var conIdBase = 1_000_000;
        for (var e = 0; e < ExpiryCount; e++)
        {
            var expiry = expiries[e % ExpiryCount];
            for (var s = 0; s < StrikeCount; s++)
            {
                var strike = strikes[s];
                for (var r = 0; r < 2; r++)
                {
                    var right = r == 0 ? "C" : "P";

                    allDetails.Add(new ContractDetails
                    {
                        Contract = new Contract
                        {
                            ConId = (conIdBase + (e * (StrikeCount * 2))) + (s * 2) + r,
                            Symbol = "AAPL",
                            SecType = "OPT",
                            Currency = "USD",
                            Exchange = "SMART",
                            Strike = strike,
                            Right = right,
                            LastTradeDateOrContractMonth = expiry,
                        },
                    });
                }
            }
        }

        // Convert strikes to string list for OptionParameter.
        var strikeStrings = strikes.Select(s => s.ToString(CultureInfo.InvariantCulture)).ToList();

        using var client = new BudgetFakeClient(
            parameters: new[]
            {
                new OptionParameter("SMART", 500, "AAPL", "100", expiries, strikeStrings),
            },
            details: allDetails.ToArray(),
            snapshot: (_, _) => Task.FromResult(new OptionSnapshot(1.0, 1.2, 1.1)));

        client.Now = () => new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Utc);

        var connectionInfo = new IbConnectionInfo { Host = "localhost", Port = 7496, ClientId = 1 };

        // Warm-up runs.
        for (var i = 0; i < 5; i++)
        {
            _ = await client.GetOptionPricesAsync(connectionInfo, "AAPL", scope: null);
        }

        // Measure 5 runs, take the minimum.
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var measured = new List<TimeSpan>();
        IReadOnlyList<OptionQuote> quotes = Array.Empty<OptionQuote>();
        for (var i = 0; i < 5; i++)
        {
            stopwatch.Restart();
            quotes = await client.GetOptionPricesAsync(connectionInfo, "AAPL", scope: null);
            stopwatch.Stop();
            measured.Add(stopwatch.Elapsed);
        }

        var minimum = measured.Min();

        // Sanity: should have ~1000 quotes.
        Assert.True(quotes.Count >= 900, $"Expected at least 900 quotes but got {quotes.Count}");

        // Budget assertion.
        _output.WriteLine($"IB orchestration overhead: {minimum.TotalMilliseconds:F2} ms");
        Assert.True(
            minimum < TimeSpan.FromMilliseconds(50),
            $"IB orchestration overhead exceeded 50 ms budget: {minimum.TotalMilliseconds:F2} ms");
    }

    /// <summary>
    /// A minimal <see cref="HttpMessageHandler"/> that routes requests by URL path and
    /// returns different responses per request type.
    /// </summary>
    private sealed class RoutingHttpMessageHandler(string defaultOptionsJson) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString() ?? string.Empty;

            // Cookie request.
            if (url.Contains("fc.yahoo.com"))
            {
                var response = new HttpResponseMessage(HttpStatusCode.NotFound);
                response.Headers.Add("Set-Cookie", "A=1; path=/; HttpOnly");
                return Task.FromResult(response);
            }

            // Crumb request.
            if (url.Contains("/v1/test/getcrumb"))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("testcrumb", Encoding.UTF8, "text/plain"),
                });
            }

            // Options request.
            if (url.Contains("/v7/finance/options/"))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(defaultOptionsJson, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    /// <summary>
    /// A fake <see cref="InteractiveBrokersClient"/> that returns in-memory option data
    /// without a live TWS connection, used for budget measurement.
    /// </summary>
    private sealed class BudgetFakeClient : InteractiveBrokersClient
    {
        private readonly OptionParameter[] _parameters;
        private readonly ContractDetails[] _details;
        private readonly Func<Contract, CancellationToken, Task<OptionSnapshot>> _snapshot;

        public BudgetFakeClient(
            OptionParameter[] parameters,
            ContractDetails[] details,
            Func<Contract, CancellationToken, Task<OptionSnapshot>> snapshot)
        {
            _parameters = parameters;
            _details = details;
            _snapshot = snapshot;
        }

        internal override Task EnsureConnectedAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken)
            => Task.CompletedTask;

        internal override Task<IReadOnlyList<OptionParameter>> RequestOptionParametersAsync(
            string symbol,
            CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<OptionParameter>>(_parameters);

        internal override Task<IReadOnlyList<ContractDetails>> RequestOptionContractDetailsAsync(
            Contract contract,
            CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ContractDetails>>(
                string.IsNullOrEmpty(contract.LastTradeDateOrContractMonth)
                    ? _details
                    : _details.Where(d => d.Contract.LastTradeDateOrContractMonth == contract.LastTradeDateOrContractMonth).ToArray());

        internal override Task<OptionSnapshot> RequestOptionSnapshotAsync(
            int reqId,
            Contract contract,
            CancellationToken cancellationToken)
            => _snapshot(contract, cancellationToken);
    }
}
