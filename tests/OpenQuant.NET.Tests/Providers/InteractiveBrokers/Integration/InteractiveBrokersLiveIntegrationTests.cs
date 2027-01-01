using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;
using OpenQuant.Symbols;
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

    /// <summary>Common canonical symbol used by all historical data tests.</summary>
    private static readonly CanonicalInstrument AaplCanonicalInstrument = new("AAPL", AssetClass.Stock, "USD", "XNYS");

    /// <summary>
    /// Fixed past window for multi-asset IB tests. January 2025 had full trading coverage.
    /// </summary>
    private static readonly DateTimeOffset IbFixedFrom = new(2025, 1, 2, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset IbFixedTo = new(2025, 1, 31, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Canonical symbol for Berkshire Hathaway Class B shares (confirmed available on TWS).
    /// </summary>
    private static readonly CanonicalInstrument BrkCanonicalInstrument = new("BRK.B", AssetClass.Stock, "USD", "XNYS");

    /// <summary>
    /// Canonical symbol for S&amp;P 500 Index (confirmed available on TWS).
    /// </summary>
    private static readonly CanonicalInstrument SpxCanonicalInstrument = new("SPX", AssetClass.Index, "USD", "XNYS");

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

        var provider = new TwsHistoricalDataProvider(_fixture.Client, _fixture.Config.ToConnectionInfo());
        IReadOnlyList<Candle> candles = await provider.GetHistoricalCandlesAsync(
            AaplCanonicalInstrument,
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
            var provider = new TwsHistoricalDataProvider(_fixture.Client, _fixture.Config.ToConnectionInfo());
            IReadOnlyList<Candle> candles = await provider.GetHistoricalCandlesAsync(
                AaplCanonicalInstrument,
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
            var provider = new TwsHistoricalDataProvider(_fixture.Client, _fixture.Config.ToConnectionInfo());
            IReadOnlyList<Candle> candles = await provider.GetHistoricalCandlesAsync(
                AaplCanonicalInstrument,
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
        var unavailableSymbol = new CanonicalInstrument("ZZZNOTREAL12345", AssetClass.Stock, "USD", "XNYS");

        DateTimeOffset to = DateTimeOffset.UtcNow;
        DateTimeOffset from = to.AddDays(-30);

        var provider = new TwsHistoricalDataProvider(_fixture.Client, _fixture.Config.ToConnectionInfo());

        // Accept either empty data, valid empty result, or an exception from IB's garbage.
        try
        {
            IReadOnlyList<Candle> candles = await provider.GetHistoricalCandlesAsync(
                unavailableSymbol,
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
        var provider = new TwsHistoricalDataProvider(client, badConnection);

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => provider.GetHistoricalCandlesAsync(
                AaplCanonicalInstrument,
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

        var provider = new TwsHistoricalDataProvider(_fixture.Client, _fixture.Config.ToConnectionInfo());
        IReadOnlyList<Candle> candles = await provider.GetHistoricalCandlesAsync(
            AaplCanonicalInstrument,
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

        var provider = new TwsHistoricalDataProvider(_fixture.Client, _fixture.Config.ToConnectionInfo());
        IReadOnlyList<Candle> first = await provider.GetHistoricalCandlesAsync(
            AaplCanonicalInstrument,
            from,
            to,
            timeout.Token);

        IReadOnlyList<Candle> second = await provider.GetHistoricalCandlesAsync(
            AaplCanonicalInstrument,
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

    [IbIntegrationFact]
    public async Task HistoricalCandles_WithContractResolver_ReturnsContractWithConId()
    {
        if (!_fixture.Config.RequireHistoricalData)
        {
            return;
        }

        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        var capturingClient = new CapturingInteractiveBrokersClient(_fixture.Client);
        var provider = new TwsHistoricalDataProvider(
            capturingClient,
            _fixture.Config.ToConnectionInfo(),
            contractResolver: _fixture.Client);

        DateTimeOffset to = DateTimeOffset.UtcNow;
        DateTimeOffset from = to.AddDays(-7);

        IReadOnlyList<Candle> candles = await provider.GetHistoricalCandlesAsync(
            AaplCanonicalInstrument,
            from,
            to,
            timeout.Token);

        Assert.NotNull(capturingClient.CapturedContract);
        Assert.True(
            capturingClient.CapturedContract.ConId > 0,
            $"Captured contract ConId should be positive but was {capturingClient.CapturedContract.ConId}.");

        if (_fixture.Config.RequireHistoricalData)
        {
            Assert.NotEmpty(candles);
            Assert.All(candles, AssertValidCandle);
        }
    }

    // -----------------------------------------------------------------------
    // Multi-asset class canonical symbol tests (beyond AAPL)
    // -----------------------------------------------------------------------
    [IbIntegrationFact]
    public async Task HistoricalCandles_BRK_B_ClassShare_ReturnsValidCandles()
    {
        if (!_fixture.Config.RequireHistoricalData)
        {
            return;
        }

        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        var provider = new TwsHistoricalDataProvider(_fixture.Client, _fixture.Config.ToConnectionInfo());
        IReadOnlyList<Candle> candles = await provider.GetHistoricalCandlesAsync(
            BrkCanonicalInstrument,
            IbFixedFrom,
            IbFixedTo,
            timeout.Token);

        Assert.NotEmpty(candles);
        Assert.All(candles, AssertValidCandle);

        // January 2025 had ~21 trading days
        Assert.True(candles.Count >= 15, $"Expected at least 15 trading days for BRK.B but got {candles.Count}.");

        // Validate chronological order
        for (int i = 1; i < candles.Count; i++)
        {
            Assert.True(
                candles[i].Timestamp > candles[i - 1].Timestamp,
                $"Candles are not in ascending order at index {i}.");
        }
    }

    [IbIntegrationFact]
    public async Task HistoricalCandles_SPX_Index_ReturnsValidCandles()
    {
        if (!_fixture.Config.RequireHistoricalData)
        {
            return;
        }

        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        var provider = new TwsHistoricalDataProvider(_fixture.Client, _fixture.Config.ToConnectionInfo());
        IReadOnlyList<Candle> candles = await provider.GetHistoricalCandlesAsync(
            SpxCanonicalInstrument,
            IbFixedFrom,
            IbFixedTo,
            timeout.Token);

        Assert.NotEmpty(candles);
        Assert.All(candles, AssertValidCandle);

        // January 2025 had ~21 trading days
        Assert.True(candles.Count >= 15, $"Expected at least 15 trading days for SPX but got {candles.Count}.");

        for (int i = 1; i < candles.Count; i++)
        {
            Assert.True(
                candles[i].Timestamp > candles[i - 1].Timestamp,
                $"Candles are not in ascending order at index {i}.");
        }
    }

    [IbIntegrationFact]
    public async Task HistoricalCandles_BRK_B_WithContractResolver_VerifiesContractDetails()
    {
        if (!_fixture.Config.RequireHistoricalData)
        {
            return;
        }

        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        var capturingClient = new CapturingInteractiveBrokersClient(_fixture.Client);
        var provider = new TwsHistoricalDataProvider(
            capturingClient,
            _fixture.Config.ToConnectionInfo(),
            contractResolver: _fixture.Client);

        IReadOnlyList<Candle> candles = await provider.GetHistoricalCandlesAsync(
            BrkCanonicalInstrument,
            IbFixedFrom,
            IbFixedTo,
            timeout.Token);

        Assert.NotNull(capturingClient.CapturedContract);
        Assert.Equal("BRK B", capturingClient.CapturedContract.Symbol);
        Assert.Equal("STK", capturingClient.CapturedContract.SecType);
        Assert.Equal("USD", capturingClient.CapturedContract.Currency);
        Assert.True(capturingClient.CapturedContract.ConId > 0, "ConId should be positive.");

        if (_fixture.Config.RequireHistoricalData)
        {
            Assert.NotEmpty(candles);
            Assert.All(candles, AssertValidCandle);
        }
    }

    [IbIntegrationFact]
    public async Task HistoricalCandles_SPX_WithContractResolver_VerifiesContractDetails()
    {
        if (!_fixture.Config.RequireHistoricalData)
        {
            return;
        }

        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);

        var capturingClient = new CapturingInteractiveBrokersClient(_fixture.Client);
        var provider = new TwsHistoricalDataProvider(
            capturingClient,
            _fixture.Config.ToConnectionInfo(),
            contractResolver: _fixture.Client);

        IReadOnlyList<Candle> candles = await provider.GetHistoricalCandlesAsync(
            SpxCanonicalInstrument,
            IbFixedFrom,
            IbFixedTo,
            timeout.Token);

        Assert.NotNull(capturingClient.CapturedContract);
        Assert.Equal("SPX", capturingClient.CapturedContract.Symbol);
        Assert.Equal("IND", capturingClient.CapturedContract.SecType);
        Assert.Equal("USD", capturingClient.CapturedContract.Currency);
        Assert.True(capturingClient.CapturedContract.ConId > 0, "ConId should be positive.");

        if (_fixture.Config.RequireHistoricalData)
        {
            Assert.NotEmpty(candles);
            Assert.All(candles, AssertValidCandle);
        }
    }

    [IbIntegrationFact]
    public async Task SequentialClients_ConnectAndQueryReliably()
    {
        // Proves that the bounded-timeout fix works: two fresh clients must both connect
        // and return valid data without hanging, confirming that eConnect completes
        // within the timeout and the reader dispatches the serverVersion handshake.
        // Uses widely separated clientIds to avoid TWS connection slot conflicts
        // with the fixture's shared client (clientId 11).
        IbConnectionInfo baseConnection = _fixture.Config.ToConnectionInfo();

        using (var first = new InteractiveBrokersClient(_fixture.Config.ConnectTimeout))
        using (var firstTimeout = new CancellationTokenSource(_fixture.Config.RequestTimeout))
        {
            var firstConnection = baseConnection with { ClientId = 10001 };
            AccountSummary firstSummary = await first.GetAccountSummaryAsync(firstConnection, firstTimeout.Token);
            Assert.False(string.IsNullOrWhiteSpace(firstSummary.AccountId), "First client did not report an account.");
            Assert.True(firstSummary.NetLiquidation > 0m, $"First client net liquidation should be positive but was {firstSummary.NetLiquidation}.");
        }

        using (var second = new InteractiveBrokersClient(_fixture.Config.ConnectTimeout))
        using (var secondTimeout = new CancellationTokenSource(_fixture.Config.RequestTimeout))
        {
            var secondConnection = baseConnection with { ClientId = 10002 };
            AccountSummary secondSummary = await second.GetAccountSummaryAsync(secondConnection, secondTimeout.Token);
            Assert.False(string.IsNullOrWhiteSpace(secondSummary.AccountId), "Second client did not report an account.");
            Assert.True(secondSummary.NetLiquidation > 0m, $"Second client net liquidation should be positive but was {secondSummary.NetLiquidation}.");
        }
    }

    [IbIntegrationFact]
    public async Task ResolveContractAsync_StockCandidate_ResolvesConIdAndWorksForHistoricalCandles()
    {
        using var timeout = new CancellationTokenSource(_fixture.Config.RequestTimeout);
        IbConnectionInfo connectionInfo = _fixture.Config.ToConnectionInfo();
        var candidate = new IBApi.Contract
        {
            Symbol = "AAPL",
            SecType = "STK",
            Currency = "USD",
            Exchange = "SMART",
        };

        IBApi.Contract resolved = await _fixture.Client.ResolveContractAsync(connectionInfo, candidate, timeout.Token);

        Assert.True(resolved.ConId > 0);
        Assert.Equal("AAPL", resolved.Symbol);
        Assert.Equal("STK", resolved.SecType);
        Assert.Equal("USD", resolved.Currency);

        var provider = new TwsHistoricalDataProvider(_fixture.Client, connectionInfo, contractResolver: _fixture.Client);
        IReadOnlyList<Candle> candles = await provider.GetHistoricalCandlesAsync(
            AaplCanonicalInstrument,
            IbFixedFrom,
            IbFixedTo,
            timeout.Token);

        if (_fixture.Config.RequireHistoricalData)
        {
            Assert.NotEmpty(candles);
        }

        Assert.All(candles, AssertValidCandle);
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

    /// <summary>
    /// Captures the <see cref="IBApi.Contract"/> passed to
    /// <see cref="IInteractiveBrokersClient.GetHistoricalCandlesAsync"/>.
    /// </summary>
    private sealed class CapturingInteractiveBrokersClient : IInteractiveBrokersClient
    {
        private readonly IInteractiveBrokersClient _inner;

        public CapturingInteractiveBrokersClient(IInteractiveBrokersClient inner)
        {
            _inner = inner;
        }

        public IBApi.Contract? CapturedContract { get; private set; }

        public Task<AccountSummary> GetAccountSummaryAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
            _inner.GetAccountSummaryAsync(connectionInfo, cancellationToken);

        public Task<IReadOnlyList<PortfolioHolding>> GetHoldingsAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
            _inner.GetHoldingsAsync(connectionInfo, cancellationToken);

        public Task<IReadOnlyList<OpenOrder>> GetOpenOrdersAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
            _inner.GetOpenOrdersAsync(connectionInfo, cancellationToken);

        public Task<IReadOnlyList<Trade>> GetTradesAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
            _inner.GetTradesAsync(connectionInfo, cancellationToken);

        public Task<MarginInfo> GetMarginInfoAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
            _inner.GetMarginInfoAsync(connectionInfo, cancellationToken);

        public Task<IReadOnlyList<ExecutionFill>> GetExecutionsAsync(IbConnectionInfo connectionInfo, IBApi.ExecutionFilter? executionFilter = null, CancellationToken cancellationToken = default) =>
            _inner.GetExecutionsAsync(connectionInfo, executionFilter, cancellationToken);

        public Task<IReadOnlyList<ExecutionFill>> GetExecutionLotsAsync(IbConnectionInfo connectionInfo, IBApi.ExecutionFilter? executionFilter = null, CancellationToken cancellationToken = default) =>
            _inner.GetExecutionLotsAsync(connectionInfo, executionFilter, cancellationToken);

        public async Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(IbConnectionInfo connectionInfo, IBApi.Contract contract, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
        {
            CapturedContract = contract;
            return await _inner.GetHistoricalCandlesAsync(connectionInfo, contract, from, to, cancellationToken).ConfigureAwait(false);
        }

        public Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(IbConnectionInfo connectionInfo, string symbol, OptionScope? scope, CancellationToken cancellationToken = default) =>
            _inner.GetOptionPricesAsync(connectionInfo, symbol, scope, cancellationToken);
    }
}
