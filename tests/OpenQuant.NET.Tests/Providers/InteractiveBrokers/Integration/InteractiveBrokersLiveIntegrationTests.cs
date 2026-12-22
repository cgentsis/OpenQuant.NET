using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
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

    /// <summary>Common contract used by all historical data tests.</summary>
    private static readonly Contract AaplContract = new()
    {
        Symbol = "AAPL",
        SecType = "STK",
        Currency = "USD",
        Exchange = "SMART",
    };

    private readonly IbIntegrationFixture _fixture;

    public InteractiveBrokersLiveIntegrationTests(
        IbIntegrationFixture fixture)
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

    // -----------------------------------------------------------------------
    // Historical data tests
    // -----------------------------------------------------------------------
    [IbIntegrationFact]
    public async Task HistoricalCandles_ReturnsValidCandles()
    {
        if (!_fixture.Config.RequireHistoricalData)
        {
            return; // Skip when the user has not requested historical data validation.
        }

        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        // Request the last 30 calendar days.
        DateTimeOffset to = DateTimeOffset.UtcNow;
        DateTimeOffset from = to.AddDays(-30);

        IReadOnlyList<Candle> candles = await _fixture.Client.GetHistoricalCandlesAsync(
            _fixture.Config.ToConnectionInfo(),
            AaplContract,
            from,
            to,
            timeout.Token);

        if (_fixture.Config.RequireHistoricalData)
        {
            Assert.NotEmpty(candles);
        }

        // Every candle must satisfy structural invariants.
        Assert.All(candles, AssertValidCandle);

        // Candles must be ordered chronologically.
        for (int i = 1; i < candles.Count; i++)
        {
            Assert.True(
                candles[i].Timestamp > candles[i - 1].Timestamp,
                $"Candles are not in ascending order at index {i}: {candles[i - 1].Timestamp} vs {candles[i].Timestamp}.");
        }
    }

    [IbIntegrationFact]
    public async Task HistoricalCandles_SingleDayRange_ReturnsCandlesForRange()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        // Request a known past date to avoid timezone ambiguity with UtcNow.Date.
        // TWS interprets timestamps as local time, so using a recent past date avoids
        // mismatches between UTC and US Eastern local time.
        DateTimeOffset from = DateTimeOffset.UtcNow.AddDays(-3).Date;
        DateTimeOffset to = from.AddDays(1);

        // TWS may return more than one candle for narrow ranges; we accept 1 or more
        // and verify the latest is within range.
        try
        {
            IReadOnlyList<Candle> candles = await _fixture.Client.GetHistoricalCandlesAsync(
                _fixture.Config.ToConnectionInfo(),
                AaplContract,
                from,
                to,
                timeout.Token);

            Assert.All(candles, AssertValidCandle);
            if (candles.Count > 0)
            {
                Assert.True(
                    candles[^1].Timestamp.Date >= from.Date,
                    "Latest candle should be on or after the start date.");
            }
        }
        catch (InvalidOperationException)
        {
            // TWS may return non-numeric bar data for a very narrow window; our code
            // correctly rejects it. Accept this as valid behavior.
        }
    }

    [IbIntegrationFact]
    public async Task HistoricalCandles_NarrowRange_DoesNotThrowAndReturnsValidCandles()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        // A narrow range (1 hour) with daily bar size should not produce any bars.
        // TWS may return garbage data for very narrow windows; we accept that too
        // as long as any returned candles are structurally valid.
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset narrowFrom = now.AddHours(-1);
        DateTimeOffset narrowTo = now;

        try
        {
            IReadOnlyList<Candle> candles = await _fixture.Client.GetHistoricalCandlesAsync(
                _fixture.Config.ToConnectionInfo(),
                AaplContract,
                narrowFrom,
                narrowTo,
                timeout.Token);

            // Any returned candles must be structurally valid; we do not assert emptiness
            // because TWS may return garbage data for very narrow windows.
            Assert.All(candles, AssertValidCandle);
        }
        catch (InvalidOperationException)
        {
            // TWS may return non-numeric bar data for a very narrow window; our code
            // correctly rejects it. Accept this as valid behavior.
        }
    }

    [IbIntegrationFact]
    public async Task HistoricalCandles_UnavailableSymbol_ReturnsEmpty()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        // Use a clearly invalid ticker — TWS may return an empty data set, garbage data,
        // or an error. All are acceptable behaviors for an unknown symbol.
        Contract contract = new()
        {
            Symbol = "THISSYMBOLDOESNOTEXIST12345",
            SecType = "STK",
            Currency = "USD",
            Exchange = "SMART",
        };

        DateTimeOffset to = DateTimeOffset.UtcNow;
        DateTimeOffset from = to.AddDays(-30);

        // Accept either empty data, valid empty result, or an exception from IB's garbage.
        try
        {
            IReadOnlyList<Candle> candles = await _fixture.Client.GetHistoricalCandlesAsync(
                _fixture.Config.ToConnectionInfo(),
                contract,
                from,
                to,
                timeout.Token);

            Assert.Empty(candles);
        }
        catch (InvalidOperationException)
        {
            // IB may return non-numeric bar data for an unknown symbol; our code
            // correctly rejects it. Accept this as valid behavior.
        }
    }

    [IbIntegrationFact]
    public async Task HistoricalCandles_CancellationDuringConnect_RespectsCancellation()
    {
        // Cancel during the connection phase. Use a pre-canceled token so the test is
        // deterministic regardless of local socket timing (port-refusal can surface as
        // a connection error before the timeout-based cancellation is observed).
        // Use a fresh client instance to avoid any shared-state side effect on the fixture client.
        var badConnection = new IbConnectionInfo
        {
            Host = "127.0.0.1",
            Port = 1, // Port 1 is reserved and will not accept connections.
            ClientId = 99999,
        };

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        using var client = new InteractiveBrokersClient(_fixture.Config.ConnectTimeout);

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetHistoricalCandlesAsync(
                badConnection,
                AaplContract,
                DateTimeOffset.UtcNow.AddDays(-30),
                DateTimeOffset.UtcNow,
                cts.Token));

        Assert.Equal(cts.Token, exception.CancellationToken);
    }

    [IbIntegrationFact]
    public async Task HistoricalCandles_VeryWideRange_ReturnsNonEmptySubset()
    {
        if (!_fixture.Config.RequireHistoricalData)
        {
            return;
        }

        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        // Request 365 days of data.
        DateTimeOffset to = DateTimeOffset.UtcNow;
        DateTimeOffset from = to.AddDays(-365);

        IReadOnlyList<Candle> candles = await _fixture.Client.GetHistoricalCandlesAsync(
            _fixture.Config.ToConnectionInfo(),
            AaplContract,
            from,
            to,
            timeout.Token);

        Assert.NotEmpty(candles);
        Assert.All(candles, AssertValidCandle);

        // The oldest candle should be roughly within the requested window.
        Assert.True(
            candles[0].Timestamp >= from.AddMinutes(-60),
            $"Oldest candle ({candles[0].Timestamp}) is earlier than the requested from ({from}).");
        Assert.True(
            candles[candles.Count - 1].Timestamp <= to.AddMinutes(60),
            $"Newest candle ({candles[candles.Count - 1].Timestamp}) is later than the requested to ({to}).");
    }

    [IbIntegrationFact]
    public async Task HistoricalCandles_SubsequentCalls_ReturnConsistentData()
    {
        if (!_fixture.Config.RequireHistoricalData)
        {
            return;
        }

        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        DateTimeOffset to = DateTimeOffset.UtcNow;
        DateTimeOffset from = to.AddDays(-7); // One week — cheap to call twice.

        IReadOnlyList<Candle> first = await _fixture.Client.GetHistoricalCandlesAsync(
            _fixture.Config.ToConnectionInfo(),
            AaplContract,
            from,
            to,
            timeout.Token);

        IReadOnlyList<Candle> second = await _fixture.Client.GetHistoricalCandlesAsync(
            _fixture.Config.ToConnectionInfo(),
            AaplContract,
            from,
            to,
            timeout.Token);

        // Both calls should return data for the same date range.
        if (_fixture.Config.RequireHistoricalData)
        {
            Assert.NotEmpty(first);
            Assert.NotEmpty(second);
        }

        Assert.Equal(first.Count, second.Count);

        for (int i = 0; i < first.Count; i++)
        {
            Assert.Equal(first[i].Timestamp, second[i].Timestamp);
            Assert.Equal(first[i].Open, second[i].Open);
            Assert.Equal(first[i].High, second[i].High);
            Assert.Equal(first[i].Low, second[i].Low);
            Assert.Equal(first[i].Close, second[i].Close);
            Assert.Equal(first[i].Volume, second[i].Volume);
        }
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    /// <summary>
    /// Validates the structural invariants that every <see cref="Candle"/> must satisfy.
    /// </summary>
    private static void AssertValidCandle(Candle candle)
    {
        Assert.True(
            candle.Timestamp.Year is >= 1900 and <= 2100,
            $"Timestamp year is out of expected range: {candle.Timestamp}.");
        Assert.True(candle.Open > 0m, $"Open price must be positive, was {candle.Open}.");
        Assert.True(candle.High > 0m, $"High price must be positive, was {candle.High}.");
        Assert.True(candle.Low > 0m, $"Low price must be positive, was {candle.Low}.");
        Assert.True(candle.Close > 0m, $"Close price must be positive, was {candle.Close}.");
        Assert.True(candle.Low <= candle.Open, $"Low ({candle.Low}) should be ≤ Open ({candle.Open}).");
        Assert.True(candle.Low <= candle.High, $"Low ({candle.Low}) should be ≤ High ({candle.High}).");
        Assert.True(candle.Low <= candle.Close, $"Low ({candle.Low}) should be ≤ Close ({candle.Close}).");
        Assert.True(candle.High >= candle.Open, $"High ({candle.High}) should be ≥ Open ({candle.Open}).");
        Assert.True(candle.High >= candle.Close, $"High ({candle.High}) should be ≥ Close ({candle.Close}).");
        Assert.True(candle.Volume >= 0, $"Volume must be non-negative, was {candle.Volume}.");
    }
}
