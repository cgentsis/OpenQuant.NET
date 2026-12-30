using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Infrastructure;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;

using Xunit;

#pragma warning disable SA1505 // Opening brace should not be followed by a blank line
namespace OpenQuant.Tests.Providers.InteractiveBrokers
{
public class InteractiveBrokersProviderTests
{
    private static readonly IbConnectionInfo DummyConnection = new() { Host = "localhost", Port = 7496, ClientId = 1 };

    [Fact]
    public void Name_ReturnsInteractiveBrokers()
    {
        var provider = new InteractiveBrokersProvider(new FakeInteractiveBrokersClient());
        Assert.Equal("Interactive Brokers", provider.Name);
    }

    [Fact]
    public async Task GetAccountSummaryAsync_ForwardsToClient()
    {
        var expected = new AccountSummary
        {
            AccountId = "U12345",
            NetLiquidation = 100_000m,
            CashBalance = 10_000m,
            BuyingPower = 150_000m,
            TotalCashValue = 20_000m,
            Currency = "USD",
        };
        var client = new FakeInteractiveBrokersClient(accountSummary: expected);
        var provider = new InteractiveBrokersProvider(client);

        var result = await provider.GetAccountSummaryAsync(DummyConnection);
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task GetHoldingsAsync_ReturnsHoldings()
    {
        var holdings = new List<PortfolioHolding>
        {
            new PortfolioHolding { Symbol = "AAPL", Quantity = 50, AveragePrice = 150m, MarketPrice = 155m, UnrealizedPnL = 250m, RealizedPnL = 0m, Currency = "USD", AccountId = "DU12345", Instrument = new Instrument { SecurityType = "STK", ConId = 12345, LocalSymbol = "AAPL", Exchange = "SMART" } },
            new PortfolioHolding { Symbol = "MSFT", Quantity = 20, AveragePrice = 250m, MarketPrice = 260m, UnrealizedPnL = 200m, RealizedPnL = 0m, Currency = "USD", AccountId = "DU12345", Instrument = new Instrument { SecurityType = "STK", ConId = 67890, LocalSymbol = "MSFT", Exchange = "SMART" } },
        };
        var client = new FakeInteractiveBrokersClient(holdings: holdings);
        var provider = new InteractiveBrokersProvider(client);

        var result = await provider.GetHoldingsAsync(DummyConnection);
        Assert.Equal(holdings, result);
    }

    [Fact]
    public async Task GetOpenOrdersAsync_ReturnsOrders()
    {
        var orders = new List<OpenOrder>
        {
            new OpenOrder { OrderId = 1, Symbol = "AAPL", Quantity = 10, LimitPrice = 150m, Status = "Submitted", SubmittedAt = DateTimeOffset.UtcNow, AccountId = "DU12345", Action = "BUY", OpenClose = "O", FilledQuantity = 0m, RemainingQuantity = 10m, Instrument = new Instrument { SecurityType = "STK", ConId = 12345, LocalSymbol = "AAPL", Exchange = "SMART" } },
            new OpenOrder { OrderId = 2, Symbol = "MSFT", Quantity = 5, LimitPrice = null, Status = "Submitted", SubmittedAt = DateTimeOffset.UtcNow, AccountId = "DU12345", Action = "SELL", OpenClose = "O", FilledQuantity = 0m, RemainingQuantity = 5m, Instrument = new Instrument { SecurityType = "STK", ConId = 67890, LocalSymbol = "MSFT", Exchange = "SMART" } },
        };
        var client = new FakeInteractiveBrokersClient(openOrders: orders);
        var provider = new InteractiveBrokersProvider(client);
        var result = await provider.GetOpenOrdersAsync(DummyConnection);
        Assert.Equal(orders, result);
    }

    [Fact]
    public async Task GetTradesAsync_ReturnsTrades()
    {
        var trades = new List<Trade>
        {
            new Trade { TradeId = 0, ExecId = "trade001", AccountId = "DU12345", Symbol = "AAPL", Quantity = 10, Price = 151m, ExecutionTime = DateTimeOffset.UtcNow, Side = "BOT", Instrument = new Instrument { SecurityType = "STK", ConId = 12345, LocalSymbol = "AAPL", Exchange = "SMART" } },
            new Trade { TradeId = 0, ExecId = "trade002", AccountId = "DU12345", Symbol = "MSFT", Quantity = 5, Price = 255m, ExecutionTime = DateTimeOffset.UtcNow, Side = "SLD", Instrument = new Instrument { SecurityType = "STK", ConId = 67890, LocalSymbol = "MSFT", Exchange = "SMART" } },
        };
        var client = new FakeInteractiveBrokersClient(trades: trades);
        var provider = new InteractiveBrokersProvider(client);
        var result = await provider.GetTradesAsync(DummyConnection);
        Assert.Equal(trades, result);
    }

    [Fact]
    public async Task GetMarginInfoAsync_ReturnsMarginInfo()
    {
        var margin = new MarginInfo { AccountId = "U12345", InitialMargin = 5000m, MaintenanceMargin = 3000m, AvailableFunds = 20000m };
        var client = new FakeInteractiveBrokersClient(marginInfo: margin);
        var provider = new InteractiveBrokersProvider(client);
        var result = await provider.GetMarginInfoAsync(DummyConnection);
        Assert.Equal(margin, result);
    }

    [Fact]
    public async Task GetAccountSummaryAsync_NullConnection_Throws()
    {
        var provider = new InteractiveBrokersProvider(new FakeInteractiveBrokersClient());
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await provider.GetAccountSummaryAsync(null!));
    }

    [Fact]
    public async Task GetExecutionsAsync_ForwardsToClient()
    {
        var fills = new List<ExecutionFill>
        {
            new ExecutionFill
            {
                OrderId = 1,
                PermId = 12345,
                ClientId = 999,
                ExecId = "exec001",
                Time = DateTimeOffset.UtcNow,
                Account = "DU12345",
                Exchange = "SMART",
                Side = "BOT",
                Quantity = 10m,
                Price = 151m,
                CumulativeQuantity = 10m,
                AveragePrice = 151m,
                Symbol = "AAPL",
                Instrument = new Instrument { SecurityType = "STK", ConId = 632325, LocalSymbol = "AAPL", Exchange = "SMART" },
                Commission = 1.5m,
                CommissionCurrency = "USD",
                ModelCode = string.Empty,
                OrderReference = string.Empty,
                EconomicValueMultiplier = 1.0,
                LastLiquidity = "A",
            },
        };
        var client = new FakeInteractiveBrokersClient(executionFills: fills);
        var provider = new InteractiveBrokersProvider(client);

        var result = await provider.GetExecutionFillsAsync(DummyConnection);
        Assert.Equal(fills, result);
    }

    [Fact]
    public void BuildExecutionFilter_UsesConfiguredAccount()
    {
        IBApi.ExecutionFilter filter = InteractiveBrokersClient.BuildExecutionFilter(null, "DU12345");

        Assert.Equal("DU12345", filter.AcctCode);
    }

    [Fact]
    public void BuildExecutionFilter_PreservesCallerFilterWithoutMutatingIt()
    {
        var original = new IBApi.ExecutionFilter
        {
            AcctCode = "DU1",
            Symbol = "AAPL",
            SecType = "STK",
            Side = "B",
            ClientId = 7,
        };

        IBApi.ExecutionFilter filter = InteractiveBrokersClient.BuildExecutionFilter(original, "DU2");

        Assert.Equal("DU2", filter.AcctCode);
        Assert.Equal("AAPL", filter.Symbol);
        Assert.Equal("STK", filter.SecType);
        Assert.Equal("B", filter.Side);
        Assert.Equal(7, filter.ClientId);
        Assert.Equal("DU1", original.AcctCode);
    }

    [Fact]
    public void RequestedAccount_ReturnsNullWhenNotConfigured()
    {
        Assert.Null(InteractiveBrokersClient.RequestedAccount(DummyConnection));
        Assert.Equal("DU9", InteractiveBrokersClient.RequestedAccount(DummyConnection with { AccountId = "DU9" }));
    }

    [Fact]
    public async Task GetOptionPricesAsync_LegacyCtor_ThrowsInvalidOperationException()
    {
        var client = new FakeInteractiveBrokersClient();
        var provider = new InteractiveBrokersProvider(client);

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(
            async () => await provider.GetOptionPricesAsync("AAPL"));

        Assert.Contains("InteractiveBrokersProvider(IbConnectionInfo)", exception.Message);
        Assert.Contains("externally supplied IInteractiveBrokersClient", exception.Message);
    }

    [Fact]
    public async Task GetOptionPricesAsync_OwningCtor_DelegatesToClient()
    {
        var fakeClient = new FakeOwningClient();
        using var provider = new InteractiveBrokersProvider(DummyConnection, null, client: fakeClient);

        var scope = new OptionScope
        {
            MinStrike = 90,
            MaxStrike = 110,
            Right = OptionRights.Calls,
        };

        var result = await provider.GetOptionPricesAsync("AAPL", scope);

        Assert.NotNull(fakeClient.ConnectionInfo);
        Assert.Equal(DummyConnection, fakeClient.ConnectionInfo);
        Assert.Equal("AAPL", fakeClient.Symbol);
        Assert.Single(result);
        Assert.Equal("AAPL", result[0].Symbol);
    }

    [Fact]
    public void OwningCtor_RetryOptionsNull_SetsDefaultRetryOptions()
    {
        var fakeClient = new FakeOwningClient();
        using var provider = new InteractiveBrokersProvider(DummyConnection, null, client: fakeClient);

        Assert.NotNull(fakeClient.RetryOptions);
        Assert.Equal(new RetryOptions(), fakeClient.RetryOptions);
    }

    [Fact]
    public void OwningCtor_RetryOptionsSupplied_UsesSuppliedRetryOptions()
    {
        var customRetryOptions = new RetryOptions
        {
            MaxRetries = 5,
            BaseDelay = TimeSpan.FromMilliseconds(500),
            BackoffMultiplier = 3.0,
        };
        var fakeClient = new FakeOwningClient();
        using var provider = new InteractiveBrokersProvider(DummyConnection, customRetryOptions, client: fakeClient);

        Assert.Same(customRetryOptions, fakeClient.RetryOptions);
    }

    [Fact]
    public void OwningCtor_RetryOptionsSupplied_StoresCorrectValues()
    {
        var customRetryOptions = new RetryOptions
        {
            MaxRetries = 7,
            BaseDelay = TimeSpan.FromMilliseconds(100),
            BackoffMultiplier = 1.5,
            MaxDelay = TimeSpan.FromSeconds(30),
        };
        var fakeClient = new FakeOwningClient();
        using var provider = new InteractiveBrokersProvider(DummyConnection, customRetryOptions, client: fakeClient);

        Assert.Equal(7, fakeClient.RetryOptions.MaxRetries);
        Assert.Equal(TimeSpan.FromMilliseconds(100), fakeClient.RetryOptions.BaseDelay);
        Assert.Equal(1.5, fakeClient.RetryOptions.BackoffMultiplier);
        Assert.Equal(TimeSpan.FromSeconds(30), fakeClient.RetryOptions.MaxDelay);
    }

    [Fact]
    public void Dispose_OwningCtor_DisposesClient()
    {
        var fakeClient = new FakeOwningClient();
        var provider = new InteractiveBrokersProvider(DummyConnection, null, client: fakeClient);

        provider.Dispose();

        Assert.True(fakeClient.Disposed);
    }

    [Fact]
    public void Dispose_OwningCtor_DisposesClientExactlyOnce()
    {
        var fakeClient = new FakeOwningClient();
        var provider = new InteractiveBrokersProvider(DummyConnection, null, client: fakeClient);

        provider.Dispose();
        provider.Dispose();

        Assert.Equal(1, fakeClient.DisposalCount);
    }

    [Fact]
    public void Dispose_LegacyCtor_DoesNotDisposeInjectedClient()
    {
        var fakeClient = new FakeInteractiveBrokersClient();
        var provider = new InteractiveBrokersProvider(fakeClient);

        provider.Dispose();

        // The legacy ctor does not own the client, so Dispose must not dispose it.
        Assert.False(fakeClient.Disposed);
    }

    [Fact]
    public async Task GetOptionPricesAsync_OwningCtor_ReturnsQuotes()
    {
        var fakeClient = new FakeOwningClient();
        using var provider = new InteractiveBrokersProvider(DummyConnection, null, client: fakeClient);

        var result = await provider.GetOptionPricesAsync("AAPL", null);

        Assert.Single(result);
        Assert.Equal("AAPL", result[0].Symbol);
        Assert.Equal(OptionRight.Call, result[0].Right);
        Assert.Equal(1.0, result[0].Bid);
        Assert.Equal(1.2, result[0].Ask);
        Assert.Equal(1.1, result[0].Last);
    }

    [Fact]
    public async Task GetOptionPricesAsync_OwningCtor_ReturnsEmptyWhenFakeReturnsEmpty()
    {
        var fakeClient = new FakeEmptyOwningClient();
        using var provider = new InteractiveBrokersProvider(DummyConnection, null, client: fakeClient);

        var result = await provider.GetOptionPricesAsync("AAPL", null);

        Assert.Empty(result);
    }

    private class FakeOwningClient : InteractiveBrokersClient
    {
        public FakeOwningClient()
        {
        }

        public IbConnectionInfo? ConnectionInfo { get; private set; }

        public string? Symbol { get; private set; }

        public bool Disposed { get; private set; }

        public int DisposalCount { get; private set; }

        internal override Task EnsureConnectedAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken)
        {
            ConnectionInfo = connectionInfo;
            return Task.CompletedTask;
        }

        internal override Task<IReadOnlyList<OptionParameter>> RequestOptionParametersAsync(
            string symbol,
            CancellationToken cancellationToken)
        {
            Symbol = symbol;
            return Task.FromResult<IReadOnlyList<OptionParameter>>(new[]
            {
                new OptionParameter("SMART", 500, symbol, "100", Array.Empty<string>(), Array.Empty<string>()),
            });
        }

        internal override Task<IReadOnlyList<ContractDetails>> RequestOptionContractDetailsAsync(
            Contract contract,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ContractDetails>>(new[]
            {
                new ContractDetails
                {
                    Contract = new Contract
                    {
                        ConId = 1,
                        Symbol = contract.Symbol ?? "AAPL",
                        SecType = "OPT",
                        Currency = "USD",
                        Exchange = "SMART",
                        Strike = 100,
                        Right = "C",
                        LastTradeDateOrContractMonth = "20270201",
                    },
                },
            });

        internal override Task<OptionSnapshot> RequestOptionSnapshotAsync(
            int reqId,
            Contract contract,
            CancellationToken cancellationToken) =>
            Task.FromResult(new OptionSnapshot(1.0, 1.2, 1.1));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposalCount++;
                Disposed = true;
            }

            base.Dispose(disposing);
        }
    }

    private class FakeEmptyOwningClient : FakeOwningClient
    {
        internal override Task<IReadOnlyList<OptionParameter>> RequestOptionParametersAsync(
            string symbol,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OptionParameter>>(Array.Empty<OptionParameter>());
    }

    // Simple fake client used for unit testing. It returns the values supplied via the constructor.
    private sealed class FakeInteractiveBrokersClient : IInteractiveBrokersClient, IDisposable
    {
        private readonly AccountSummary _accountSummary;
        private readonly IReadOnlyList<PortfolioHolding> _holdings;
        private readonly IReadOnlyList<OpenOrder> _openOrders;
        private readonly IReadOnlyList<Trade> _trades;
        private readonly IReadOnlyList<ExecutionFill> _executionFills;
        private readonly MarginInfo _marginInfo;

        public FakeInteractiveBrokersClient(
            AccountSummary? accountSummary = null,
            IReadOnlyList<PortfolioHolding>? holdings = null,
            IReadOnlyList<OpenOrder>? openOrders = null,
            IReadOnlyList<Trade>? trades = null,
            IReadOnlyList<ExecutionFill>? executionFills = null,
            MarginInfo? marginInfo = null)
        {
            _accountSummary = accountSummary ?? new AccountSummary { AccountId = string.Empty, NetLiquidation = 0m, CashBalance = 0m, BuyingPower = 0m, TotalCashValue = 0m, Currency = string.Empty };
            _holdings = holdings ?? [];
            _openOrders = openOrders ?? [];
            _trades = trades ?? [];
            _executionFills = executionFills ?? [];
            _marginInfo = marginInfo ?? new MarginInfo { AccountId = string.Empty, InitialMargin = 0m, MaintenanceMargin = 0m, AvailableFunds = 0m };
        }

        public bool Disposed { get; private set; }

        public Task<AccountSummary> GetAccountSummaryAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
            Task.FromResult(_accountSummary);

        public Task<IReadOnlyList<PortfolioHolding>> GetHoldingsAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
            Task.FromResult(_holdings);

        public Task<IReadOnlyList<OpenOrder>> GetOpenOrdersAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
            Task.FromResult(_openOrders);

        public Task<IReadOnlyList<Trade>> GetTradesAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
            Task.FromResult(_trades);

        public Task<IReadOnlyList<ExecutionFill>> GetExecutionsAsync(IbConnectionInfo connectionInfo, IBApi.ExecutionFilter? executionFilter = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(_executionFills);

        public Task<IReadOnlyList<ExecutionFill>> GetExecutionLotsAsync(IbConnectionInfo connectionInfo, IBApi.ExecutionFilter? executionFilter = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(_executionFills);

        public Task<MarginInfo> GetMarginInfoAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
            Task.FromResult(_marginInfo);

        public Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(IbConnectionInfo connectionInfo, Contract contract, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Candle>>([]);

        public Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(IbConnectionInfo connectionInfo, string symbol, OptionScope? scope, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OptionQuote>>([]);

        public void Dispose()
        {
            Disposed = true;
        }
    }
}
}
