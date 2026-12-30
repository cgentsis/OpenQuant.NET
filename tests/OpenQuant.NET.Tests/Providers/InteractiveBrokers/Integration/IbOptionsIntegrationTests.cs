using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;
using Xunit;

namespace OpenQuant.Tests.Providers.InteractiveBrokers.Integration;

/// <summary>
/// Opt-in integration tests for the Interactive Brokers <see cref="IOptionsProvider"/> implementation
/// via the <see cref="InteractiveBrokersProvider"/>. They are skipped unless
/// <c>interactive-brokers.local.json</c> exists in the test output folder, is valid, and sets
/// <c>"enabled": true</c>. See the repository README for setup instructions.
/// </summary>
[Trait("Category", "Integration")]
[Collection(IbIntegrationFixture.CollectionName)]
public sealed class IbOptionsIntegrationTests
{
    private readonly IbIntegrationFixture _fixture;

    public IbOptionsIntegrationTests(IbIntegrationFixture fixture)
    {
        _fixture = fixture;
    }

    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_Unscoped_ReturnsValidQuotes()
    {
        // Full-chain snapshot fan-out (hundreds of contracts) — use a generous timeout.
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));

        IReadOnlyList<OptionQuote> quotes = await _fixture.Provider.GetOptionPricesAsync(
            "AAPL",
            scope: null,
            timeout.Token);

        Assert.NotEmpty(quotes);
        Assert.All(quotes, AssertValidQuote);
    }

    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_Scoped_ReturnsQuotesWithinWindow()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout * 2);
        var now = DateTime.UtcNow;

        // Derive the strike band from the fixture's shared client.
        var aaplStockContract = new Contract
        {
            Symbol = "AAPL",
            SecType = "STK",
            Currency = "USD",
            Exchange = "SMART",
        };

        double? close = null;
        try
        {
            IReadOnlyList<Candle> candles = await _fixture.Client.GetHistoricalCandlesAsync(
                _fixture.Config.ToConnectionInfo(),
                aaplStockContract,
                now.AddDays(-30),
                now,
                timeout.Token);

            if (candles.Count > 0)
            {
                close = (double)candles[candles.Count - 1].Close;
            }
        }
        catch
        {
            // Fall through to a wide band.
        }

        var scope = close.HasValue
            ? new OptionScope
            {
                MinStrike = Math.Max(0, close.Value - 10),
                MaxStrike = close.Value + 10,
                MinExpiryDays = 1,
                MaxExpiryDays = 10,
            }
            : new OptionScope
            {
                MinStrike = 0,
                MaxStrike = 100_000,
                MinExpiryDays = 1,
                MaxExpiryDays = 10,
            };

        IReadOnlyList<OptionQuote> quotes = await _fixture.Provider.GetOptionPricesAsync(
            "AAPL",
            scope,
            timeout.Token);

        // Empty result is legal (weekends/holidays may have no expiry in the window).
        // Assert invariants on whatever is returned.
        Assert.All(quotes, quote =>
        {
            AssertValidQuote(quote);

            // DTE within the scope window (inclusive), matching the client's DTE computation.
            int dte = (int)Math.Ceiling((quote.Expiry - DateTime.UtcNow).TotalDays);
            Assert.True(dte >= scope.MinExpiryDays!.Value, $"DTE {dte} is below MinExpiryDays {scope.MinExpiryDays}.");
            Assert.True(dte <= scope.MaxExpiryDays!.Value, $"DTE {dte} is above MaxExpiryDays {scope.MaxExpiryDays}.");

            // Strike within the band.
            Assert.True(quote.Strike >= scope.MinStrike!.Value, $"Strike {quote.Strike} is below MinStrike {scope.MinStrike}.");
            Assert.True(quote.Strike <= scope.MaxStrike!.Value, $"Strike {quote.Strike} is above MaxStrike {scope.MaxStrike}.");
        });
    }

    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_CallFilter_ReturnsOnlyCalls()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        var scope = new OptionScope
        {
            MinExpiryDays = 1,
            MaxExpiryDays = 10,
            Right = OptionRights.Calls,
        };

        IReadOnlyList<OptionQuote> quotes = await _fixture.Provider.GetOptionPricesAsync(
            "AAPL",
            scope,
            timeout.Token);

        Assert.All(quotes, quote =>
        {
            AssertValidQuote(quote);
            Assert.Equal(OptionRight.Call, quote.Right);
        });
    }

    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_PutFilter_ReturnsOnlyPuts()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        var scope = new OptionScope
        {
            MinExpiryDays = 1,
            MaxExpiryDays = 10,
            Right = OptionRights.Puts,
        };

        IReadOnlyList<OptionQuote> quotes = await _fixture.Provider.GetOptionPricesAsync(
            "AAPL",
            scope,
            timeout.Token);

        Assert.All(quotes, quote =>
        {
            AssertValidQuote(quote);
            Assert.Equal(OptionRight.Put, quote.Right);
        });
    }

    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_ImpossibleDteWindow_ReturnsEmptyList()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        var scope = new OptionScope
        {
            MinExpiryDays = 10_000,
            MaxExpiryDays = 10_000,
        };

        IReadOnlyList<OptionQuote> quotes = await _fixture.Provider.GetOptionPricesAsync(
            "AAPL",
            scope,
            timeout.Token);

        Assert.Empty(quotes);
    }

    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_LegacyCtor_ThrowsInvalidOperationException()
    {
        // Build a provider with the legacy ctor from a minimal local stub.
        // The stub is never called — we only need it to satisfy the constructor.
        var stub = new StubInteractiveBrokersClient();
        var provider = new InteractiveBrokersProvider(stub);

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => provider.GetOptionPricesAsync("AAPL", null, CancellationToken.None));

        Assert.Contains("IbConnectionInfo", exception.Message);
    }

    /// <summary>
    /// Validates the structural invariants that every <see cref="OptionQuote"/> must satisfy.
    /// </summary>
    private static void AssertValidQuote(OptionQuote quote)
    {
        Assert.Equal("AAPL", quote.Symbol);
        Assert.NotEmpty(quote.ContractId);
        Assert.Matches("^[0-9]+$", quote.ContractId);
        Assert.True(quote.Strike > 0, $"Strike must be positive, was {quote.Strike}.");
        Assert.True(quote.Expiry >= DateTime.UtcNow.Date, $"Expiry must not be in the past, was {quote.Expiry}.");
        Assert.True(
            quote.Bid is not null || quote.Ask is not null || quote.Last is not null,
            "At least one of Bid, Ask, or Last must be non-null.");
    }

    // -----------------------------------------------------------------------
    // Stub implementation of IInteractiveBrokersClient for the legacy-ctor test.
    // -----------------------------------------------------------------------
    private sealed class StubInteractiveBrokersClient : IInteractiveBrokersClient
    {
        public Task<AccountSummary> GetAccountSummaryAsync(
            IbConnectionInfo connectionInfo,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountSummary
            {
                AccountId = string.Empty,
                NetLiquidation = 0,
                CashBalance = 0,
                BuyingPower = 0,
                TotalCashValue = 0,
                Currency = "USD",
            });

        public Task<IReadOnlyList<PortfolioHolding>> GetHoldingsAsync(
            IbConnectionInfo connectionInfo,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PortfolioHolding>>(Array.Empty<PortfolioHolding>());

        public Task<IReadOnlyList<OpenOrder>> GetOpenOrdersAsync(
            IbConnectionInfo connectionInfo,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OpenOrder>>(Array.Empty<OpenOrder>());

        public Task<IReadOnlyList<Trade>> GetTradesAsync(
            IbConnectionInfo connectionInfo,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Trade>>(Array.Empty<Trade>());

        public Task<MarginInfo> GetMarginInfoAsync(
            IbConnectionInfo connectionInfo,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new MarginInfo
            {
                AccountId = string.Empty,
                InitialMargin = 0,
                MaintenanceMargin = 0,
                AvailableFunds = 0,
            });

        public Task<IReadOnlyList<ExecutionFill>> GetExecutionsAsync(
            IbConnectionInfo connectionInfo,
            IBApi.ExecutionFilter? executionFilter = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExecutionFill>>(Array.Empty<ExecutionFill>());

        public Task<IReadOnlyList<ExecutionFill>> GetExecutionLotsAsync(
            IbConnectionInfo connectionInfo,
            IBApi.ExecutionFilter? executionFilter = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExecutionFill>>(Array.Empty<ExecutionFill>());

        public Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(
            IbConnectionInfo connectionInfo,
            Contract contract,
            DateTimeOffset from,
            DateTimeOffset to,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Candle>>(Array.Empty<Candle>());

        public Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(
            IbConnectionInfo connectionInfo,
            string symbol,
            OptionScope? scope,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OptionQuote>>(Array.Empty<OptionQuote>());
    }
}
