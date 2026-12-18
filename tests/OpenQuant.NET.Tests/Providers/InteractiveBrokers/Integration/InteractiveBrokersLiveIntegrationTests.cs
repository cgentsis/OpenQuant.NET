using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;
using Xunit;

namespace OpenQuant.Tests.Providers.InteractiveBrokers.Integration;

/// <summary>
/// Opt-in integration tests that talk to a real TWS or IB Gateway instance. They are skipped
/// unless <c>interactive-brokers.local.json</c> exists in the test output folder, is valid, and
/// sets <c>"enabled": true</c>. See the repository README for setup instructions.
/// </summary>
[Trait("Category", "Integration")]
[Collection(IbIntegrationFixture.CollectionName)]
public sealed class InteractiveBrokersLiveIntegrationTests
{
    private static readonly TimeSpan MaximumExecutionAge = TimeSpan.FromDays(5 * 365);

    private readonly IbIntegrationFixture _fixture;

    public InteractiveBrokersLiveIntegrationTests(IbIntegrationFixture fixture)
    {
        _fixture = fixture;
    }

    [IbIntegrationFact]
    public async Task AccountSummary_ReturnsValidSnapshot()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        AccountSummary summary = await _fixture.Client.GetAccountSummaryAsync(
            _fixture.Config.ToConnectionInfo(),
            timeout.Token);

        Assert.False(string.IsNullOrWhiteSpace(summary.AccountId), "IB did not report an account identifier.");
        Assert.Matches("^[A-Z]{3}$", summary.Currency);
        Assert.True(summary.NetLiquidation > 0m, $"Net liquidation should be positive but was {summary.NetLiquidation}.");
        Assert.True(summary.BuyingPower >= 0m, $"Buying power should not be negative but was {summary.BuyingPower}.");
    }

    [IbIntegrationFact]
    public async Task MarginInfo_ReturnsValidSnapshot()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        MarginInfo margin = await _fixture.Client.GetMarginInfoAsync(
            _fixture.Config.ToConnectionInfo(),
            timeout.Token);

        Assert.False(string.IsNullOrWhiteSpace(margin.AccountId), "IB did not report an account identifier.");
        Assert.True(margin.InitialMargin >= 0m, $"Initial margin should not be negative but was {margin.InitialMargin}.");
        Assert.True(margin.MaintenanceMargin >= 0m, $"Maintenance margin should not be negative but was {margin.MaintenanceMargin}.");
        Assert.True(
            margin.InitialMargin >= margin.MaintenanceMargin,
            $"Initial margin ({margin.InitialMargin}) should be at least the maintenance margin ({margin.MaintenanceMargin}).");
        Assert.True(
            margin.InitialMargin != 0m || margin.MaintenanceMargin != 0m || margin.AvailableFunds != 0m,
            "IB returned an all-zero margin snapshot, which means the callbacks carried no data.");
    }

    [IbIntegrationFact]
    public async Task Holdings_ReturnStructurallyValidRows()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        IReadOnlyList<PortfolioHolding> holdings = await _fixture.Client.GetHoldingsAsync(
            _fixture.Config.ToConnectionInfo(),
            timeout.Token);

        if (_fixture.Config.RequireHoldings)
        {
            Assert.NotEmpty(holdings);
        }

        Assert.All(holdings, holding =>
        {
            Assert.False(string.IsNullOrWhiteSpace(holding.Symbol), "A holding has no symbol.");
            Assert.NotEqual(0m, holding.Quantity);
            Assert.True(holding.AveragePrice >= 0m, $"Average price should not be negative but was {holding.AveragePrice}.");
            Assert.True(holding.MarketPrice >= 0m, $"Market price should not be negative but was {holding.MarketPrice}.");
            Assert.Matches("^[A-Z]{3}$", holding.Currency);
        });
    }

    [IbIntegrationFact]
    public async Task OpenOrders_ReturnStructurallyValidRows()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        IReadOnlyList<OpenOrder> orders = await _fixture.Client.GetOpenOrdersAsync(
            _fixture.Config.ToConnectionInfo(),
            timeout.Token);

        if (_fixture.Config.RequireOpenOrders)
        {
            Assert.NotEmpty(orders);
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;

        Assert.All(orders, order =>
        {
            Assert.True(order.OrderId > 0, $"Order id should be positive but was {order.OrderId}.");
            Assert.False(string.IsNullOrWhiteSpace(order.Symbol), $"Order {order.OrderId} has no symbol.");
            Assert.True(order.Quantity > 0m, $"Order {order.OrderId} has a non-positive quantity.");
            Assert.False(string.IsNullOrWhiteSpace(order.Status), $"Order {order.OrderId} has no status.");
            Assert.True(
                order.LimitPrice is null or > 0m,
                $"Order {order.OrderId} has an unusable limit price ({order.LimitPrice}).");
            Assert.True(order.SubmittedAt > now.AddMinutes(-5), $"Order {order.OrderId} was observed more than five minutes ago.");
            Assert.True(order.SubmittedAt <= now.AddMinutes(1), $"Order {order.OrderId} reports a future submission time.");
        });
    }

    [IbIntegrationFact]
    public async Task Trades_ReturnUniqueExecutionsWithLocalTimes()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        IReadOnlyList<Trade> trades = await _fixture.Client.GetTradesAsync(
            _fixture.Config.ToConnectionInfo(),
            timeout.Token);

        if (_fixture.Config.RequireTrades)
        {
            Assert.NotEmpty(trades);
        }

        Assert.Equal(
            trades.Count,
            trades.Select(trade => trade.ExecId).Distinct(StringComparer.Ordinal).Count());

        DateTimeOffset now = DateTimeOffset.UtcNow;

        Assert.All(trades, trade =>
        {
            Assert.False(string.IsNullOrWhiteSpace(trade.ExecId), "A trade has no execution id.");
            Assert.NotEqual(0, trade.TradeId);
            Assert.False(string.IsNullOrWhiteSpace(trade.Symbol), $"Execution {trade.ExecId} has no symbol.");
            Assert.True(trade.Quantity > 0m, $"Execution {trade.ExecId} has a non-positive quantity.");
            Assert.True(trade.Price > 0m, $"Execution {trade.ExecId} has a non-positive price.");
            Assert.False(string.IsNullOrWhiteSpace(trade.Side), $"Execution {trade.ExecId} has no side.");
            DateTimeOffset? executionTime = trade.ExecutionTime;
            Assert.NotNull(executionTime);
            Assert.True(
                executionTime.Value >= now - MaximumExecutionAge,
                $"Execution {trade.ExecId} is older than five years ({executionTime}).");
            Assert.True(
                executionTime.Value <= now.AddDays(1),
                $"Execution {trade.ExecId} reports a future time ({executionTime}).");

            // IB sends TWS-local time without an offset, so the parsed timestamp must carry the
            // offset this machine uses for that wall-clock time.
            Assert.Equal(TimeZoneInfo.Local.GetUtcOffset(executionTime.Value.DateTime), executionTime.Value.Offset);
        });
    }

    [IbIntegrationFact]
    public async Task AccountSummary_ParallelRequestsBothComplete()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);
        IbConnectionInfo connection = _fixture.Config.ToConnectionInfo();

        Task<AccountSummary> first = _fixture.Client.GetAccountSummaryAsync(connection, timeout.Token);
        Task<AccountSummary> second = _fixture.Client.GetAccountSummaryAsync(connection, timeout.Token);

        AccountSummary[] summaries = await Task.WhenAll(first, second);

        Assert.All(summaries, summary =>
        {
            Assert.False(string.IsNullOrWhiteSpace(summary.AccountId), "IB did not report an account identifier.");
            Assert.True(summary.NetLiquidation > 0m, $"Net liquidation should be positive but was {summary.NetLiquidation}.");
        });
    }

    [IbIntegrationFact]
    public async Task NewClient_AfterDispose_ConnectsAndReturnsSameAccount()
    {
        // TWS keeps a client id reserved briefly after a disconnect, so the replacement clients use
        // adjacent ids; this still exercises the per-instance reader lifecycle end to end.
        IbConnectionInfo firstConnection = _fixture.Config.ToConnectionInfo() with { ClientId = _fixture.Config.ClientId + 1 };
        IbConnectionInfo secondConnection = _fixture.Config.ToConnectionInfo() with { ClientId = _fixture.Config.ClientId + 2 };

        string accountBefore = string.Empty;

        using (var first = new InteractiveBrokersClient(_fixture.Config.ConnectTimeout))
        using (var firstTimeout = new CancellationTokenSource(_fixture.Config.RequestTimeout))
        {
            AccountSummary summary = await first.GetAccountSummaryAsync(firstConnection, firstTimeout.Token);
            accountBefore = summary.AccountId;

            Assert.False(string.IsNullOrWhiteSpace(accountBefore), "IB did not report an account identifier.");

            // Disconnect mid-session before creating the replacement client.
            first.Dispose();
        }

        using var second = new InteractiveBrokersClient(_fixture.Config.ConnectTimeout);
        using var secondTimeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        AccountSummary after = await second.GetAccountSummaryAsync(secondConnection, secondTimeout.Token);

        Assert.Equal(accountBefore, after.AccountId);
        Assert.True(after.NetLiquidation > 0m, $"Net liquidation should be positive but was {after.NetLiquidation}.");
    }
}
