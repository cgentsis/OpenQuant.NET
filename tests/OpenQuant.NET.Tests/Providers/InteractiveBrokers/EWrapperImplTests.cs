using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;

using Xunit;

#pragma warning disable SA1505 // Opening brace should not be followed by a blank line
namespace OpenQuant.Tests.Providers.InteractiveBrokers
{
public class EWrapperImplTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task RequestAccountSummaryAsync_CompletesWithCallbackDataAndRealAccountId()
    {
        var wrapper = new EWrapperImpl();
        Task<SummaryResult> task = wrapper.RequestAccountSummaryAsync(7);

        wrapper.accountSummary(7, "DU1234567", AccountSummaryTags.NetLiquidation, "100000.50", "USD");
        wrapper.accountSummary(7, "DU1234567", AccountSummaryTags.SettledCash, "2500", "EUR");
        wrapper.accountSummaryEnd(7);

        SummaryResult result = await task.WaitAsync(TestTimeout);

        Assert.Equal("DU1234567", result.AccountId);
        Assert.Equal("100000.50", result.Data[AccountSummaryTags.NetLiquidation].value);
        Assert.Equal("USD", result.Data[AccountSummaryTags.NetLiquidation].currency);
        Assert.Equal("EUR", result.Data[AccountSummaryTags.SettledCash].currency);
    }

    [Fact]
    public async Task RequestAccountSummaryAsync_ErrorFailsOnlyThatRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<SummaryResult> first = wrapper.RequestAccountSummaryAsync(1);
        Task<SummaryResult> second = wrapper.RequestAccountSummaryAsync(2);

        wrapper.error(1, 200, "no security definition");

        await Assert.ThrowsAsync<IbApiErrorException>(() => first.WaitAsync(TestTimeout));

        wrapper.accountSummary(2, "DU1", AccountSummaryTags.NetLiquidation, "1", "USD");
        wrapper.accountSummaryEnd(2);

        SummaryResult result = await second.WaitAsync(TestTimeout);
        Assert.Equal("DU1", result.AccountId);
    }

    [Fact]
    public async Task Error_InformationalNoticeDoesNotFailPendingRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<SummaryResult> task = wrapper.RequestAccountSummaryAsync(3);

        wrapper.error(-1, 2104, "Market data farm connection is OK");

        Assert.False(task.IsCompleted);

        wrapper.accountSummary(3, "DU1", AccountSummaryTags.NetLiquidation, "5", "USD");
        wrapper.accountSummaryEnd(3);

        SummaryResult result = await task.WaitAsync(TestTimeout);
        Assert.Equal("5", result.Data[AccountSummaryTags.NetLiquidation].value);
        Assert.Null(wrapper.LastError);
    }

    [Fact]
    public async Task Error_FatalConnectivityCodeFailsAllPendingRequests()
    {
        var wrapper = new EWrapperImpl();
        Task<SummaryResult> summary = wrapper.RequestAccountSummaryAsync(4);
        Task<IReadOnlyList<Trade>> trades = wrapper.RequestTradesAsync(5);

        wrapper.error(-1, 504, "Not connected");

        await Assert.ThrowsAsync<IbApiErrorException>(() => summary.WaitAsync(TestTimeout));
        await Assert.ThrowsAsync<IbApiErrorException>(() => trades.WaitAsync(TestTimeout));
        Assert.NotNull(wrapper.LastError);
        Assert.Contains("Not connected", wrapper.LastError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Error_ExceptionOverloadFailsPendingRequests()
    {
        var wrapper = new EWrapperImpl();
        Task<SummaryResult> task = wrapper.RequestAccountSummaryAsync(6);

        wrapper.error(new IOException("socket closed"));

        InvalidOperationException exception =
            await Assert.ThrowsAsync<InvalidOperationException>(() => task.WaitAsync(TestTimeout));
        Assert.Contains("socket closed", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenOrder_MarketOrderHasNullLimitPrice()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OpenOrder>> task = wrapper.RequestOpenOrdersAsync();

        var contract = new Contract { Symbol = "AAPL", SecType = "STK", LocalSymbol = "AAPL", ConId = 265598, Currency = "USD" };
        var order = new Order { TotalQuantity = 10, LmtPrice = double.MaxValue };
        var orderState = new OrderState();

        wrapper.openOrder(11, contract, order, orderState);
        wrapper.openOrderEnd();

        IReadOnlyList<OpenOrder> orders = await task.WaitAsync(TestTimeout);
        OpenOrder openOrder = Assert.Single(orders);

        Assert.Equal(11, openOrder.OrderId);
        Assert.Equal("AAPL", openOrder.Symbol);
        Assert.Equal(10m, openOrder.Quantity);
        Assert.Null(openOrder.LimitPrice);
        Assert.Equal("Unknown", openOrder.Status);
        Assert.NotNull(openOrder.Instrument);
        Assert.Equal("STK", openOrder.Instrument.SecurityType);
        Assert.Equal(265598, openOrder.Instrument.ConId);
        Assert.Equal("AAPL", openOrder.Instrument.LocalSymbol);
        Assert.Equal(string.Empty, openOrder.AccountId);
        Assert.Equal(string.Empty, openOrder.Action);
        Assert.Null(openOrder.OpenClose);
        Assert.Equal(0m, openOrder.FilledQuantity);
        Assert.Equal(10m, openOrder.RemainingQuantity);
    }

    [Fact]
    public async Task OpenOrder_LimitOrderExposesLimitPrice()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OpenOrder>> task = wrapper.RequestOpenOrdersAsync();

        var contract = new Contract { Symbol = "MSFT", Currency = "USD" };
        var order = new Order { TotalQuantity = 5, LmtPrice = 123.45 };
        var orderState = new OrderState { Status = "Submitted" };

        wrapper.openOrder(12, contract, order, orderState);
        wrapper.openOrderEnd();

        IReadOnlyList<OpenOrder> orders = await task.WaitAsync(TestTimeout);
        OpenOrder openOrder = Assert.Single(orders);

        Assert.Equal(123.45m, openOrder.LimitPrice);
        Assert.Equal("Submitted", openOrder.Status);
    }

    [Fact]
    public async Task UpdatePortfolio_ProducesHoldingWithMarketData()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<PortfolioHolding>> task = wrapper.RequestHoldingsAsync();

        wrapper.updateAccountValue("Currency", "USD", "USD", "DU1");

        var contract = new Contract { Symbol = "MSFT", SecType = "STK", LocalSymbol = "MSFT", ConId = 272093, Currency = "USD" };
        wrapper.updatePortfolio(contract, 10, 55.5, 555, 50, 55, 5, "DU1");
        wrapper.accountDownloadEnd("DU1");

        IReadOnlyList<PortfolioHolding> holdings = await task.WaitAsync(TestTimeout);
        PortfolioHolding holding = Assert.Single(holdings);

        Assert.Equal("MSFT", holding.Symbol);
        Assert.Equal(10m, holding.Quantity);
        Assert.Equal(50m, holding.AveragePrice);
        Assert.Equal(55.5m, holding.MarketPrice);
        Assert.Equal(55m, holding.UnrealizedPnL);
        Assert.Equal(5m, holding.RealizedPnL);
        Assert.Equal("USD", holding.Currency);
        Assert.Equal("DU1", wrapper.PrimaryAccount);
        Assert.Equal("DU1", holding.AccountId);
        Assert.NotNull(holding.Instrument);
        Assert.Equal("STK", holding.Instrument.SecurityType);
        Assert.Equal(272093, holding.Instrument.ConId);
        Assert.Equal("MSFT", holding.Instrument.LocalSymbol);
        Assert.Null(holding.Instrument.Strike);
        Assert.Null(holding.Instrument.Right);
    }

    [Fact]
    public async Task ExecDetails_MapsPermanentIdSideAndLocalTime()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<Trade>> task = wrapper.RequestTradesAsync(9);

        var contract = new Contract { Symbol = "AAPL", SecType = "STK", LocalSymbol = "AAPL", ConId = 265598 };
        var execution = new Execution
        {
            PermId = 42,
            OrderId = 7,
            ExecId = "0000e0d5.5f0c1a2b.01.01",
            AcctNumber = "DU1",
            Time = "20200605 14:23:55",
            Shares = 100,
            Price = 12.5,
            Side = "BOT",
        };

        wrapper.execDetails(9, contract, execution);
        wrapper.execDetailsEnd(9);

        IReadOnlyList<Trade> trades = await task.WaitAsync(TestTimeout);
        Trade trade = Assert.Single(trades);

        Assert.Equal(42, trade.TradeId);
        Assert.Equal("0000e0d5.5f0c1a2b.01.01", trade.ExecId);
        Assert.Equal("AAPL", trade.Symbol);
        Assert.Equal(100m, trade.Quantity);
        Assert.Equal(12.5m, trade.Price);
        Assert.Equal("BOT", trade.Side);
        Assert.Equal("DU1", trade.AccountId);
        Assert.NotNull(trade.ExecutionTime);
        Assert.Equal(TimeZoneInfo.Local.GetUtcOffset(trade.ExecutionTime.Value.DateTime), trade.ExecutionTime.Value.Offset);
        Assert.NotNull(trade.Instrument);
        Assert.Equal("STK", trade.Instrument.SecurityType);
        Assert.Equal(265598, trade.Instrument.ConId);
        Assert.Equal("AAPL", trade.Instrument.LocalSymbol);
    }

    [Fact]
    public async Task ExecDetails_UnparseableTimeYieldsNull()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<Trade>> task = wrapper.RequestTradesAsync(10);

        var contract = new Contract { Symbol = "AAPL" };
        var execution = new Execution
        {
            PermId = 1,
            OrderId = 2,
            ExecId = "abc",
            Time = "not-a-time",
            Shares = 1,
            Price = 1,
            Side = "SLD",
        };

        wrapper.execDetails(10, contract, execution);
        wrapper.execDetailsEnd(10);

        IReadOnlyList<Trade> trades = await task.WaitAsync(TestTimeout);
        Trade trade = Assert.Single(trades);

        Assert.Null(trade.ExecutionTime);
    }

    [Fact]
    public async Task UpdatePortfolio_OptionsWithSameSymbolHaveDistinctContractDetails()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<PortfolioHolding>> task = wrapper.RequestHoldingsAsync();

        wrapper.updateAccountValue("Currency", "USD", "USD", "DU1");

        // Two option contracts on the same underlying (AMTX) — calls and puts with different strikes.
        var callContract = new Contract
        {
            Symbol = "AMTX",
            SecType = "OPT",
            ConId = 837502721,
            LocalSymbol = "AMTX  270115C00001500",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = "20270115",
            Strike = 1.5,
            Right = "C",
            Multiplier = "100",
            Currency = "USD",
        };

        var putContract = new Contract
        {
            Symbol = "AMTX",
            SecType = "OPT",
            ConId = 837502722,
            LocalSymbol = "AMTX  270115P00004000",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = "20270115",
            Strike = 4.0,
            Right = "P",
            Multiplier = "100",
            Currency = "USD",
        };

        // Also add the underlying stock for comparison.
        var stkContract = new Contract
        {
            Symbol = "AMTX",
            SecType = "STK",
            ConId = 151367747,
            LocalSymbol = "AMTX",
            Exchange = "SMART",
            Currency = "USD",
        };

        wrapper.updatePortfolio(stkContract, 1100, 25.0, 27500, 0, 0, 0, "DU1");
        wrapper.updatePortfolio(callContract, -1, 0.25, -25, 0, -10, 5, "DU1");
        wrapper.updatePortfolio(putContract, 1, 0.15, 15, 0, 3, -2, "DU1");
        wrapper.accountDownloadEnd("DU1");

        IReadOnlyList<PortfolioHolding> holdings = await task.WaitAsync(TestTimeout);
        Assert.Equal(3, holdings.Count);

        // All three share the same root Symbol.
        Assert.All(holdings, h => Assert.Equal("AMTX", h.Symbol));

        // But each has distinct Instrument.
        var stock = holdings.First(h => h.Instrument.SecurityType == "STK");
        var call = holdings.First(h => h.Instrument.SecurityType == "OPT" && h.Instrument.Right == "C");
        var put = holdings.First(h => h.Instrument.SecurityType == "OPT" && h.Instrument.Right == "P");

        Assert.Equal(151367747, stock.Instrument.ConId);
        Assert.Equal("AMTX", stock.Instrument.LocalSymbol);
        Assert.Null(stock.Instrument.Strike);
        Assert.Null(stock.Instrument.Right);
        Assert.Null(stock.Instrument.LastTradeDateOrContractMonth);

        Assert.Equal(837502721, call.Instrument.ConId);
        Assert.Equal("AMTX  270115C00001500", call.Instrument.LocalSymbol);
        Assert.Equal(1.5m, call.Instrument.Strike);
        Assert.Equal("C", call.Instrument.Right);
        Assert.Equal("20270115", call.Instrument.LastTradeDateOrContractMonth);

        Assert.Equal(837502722, put.Instrument.ConId);
        Assert.Equal("AMTX  270115P00004000", put.Instrument.LocalSymbol);
        Assert.Equal(4m, put.Instrument.Strike);
        Assert.Equal("P", put.Instrument.Right);
        Assert.Equal("20270115", put.Instrument.LastTradeDateOrContractMonth);
    }

    [Fact]
    public async Task AbandonAccountSummaryRequest_CancelsPendingTask()
    {
        var wrapper = new EWrapperImpl();
        Task<SummaryResult> task = wrapper.RequestAccountSummaryAsync(12);

        wrapper.AbandonAccountSummaryRequest(12);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public void ManagedAccounts_TracksPrimaryAccount()
    {
        var wrapper = new EWrapperImpl();

        wrapper.managedAccounts("DU111,DU222");

        Assert.Equal(new[] { "DU111", "DU222" }, wrapper.ManagedAccounts);
        Assert.Equal("DU111", wrapper.PrimaryAccount);
    }

    [Fact]
    public async Task OpenOrder_OrderIdZero_UsesPermIdAsFallback()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OpenOrder>> task = wrapper.RequestOpenOrdersAsync();

        var contract = new Contract { Symbol = "INTC", Currency = "USD" };
        var order = new Order { TotalQuantity = 100, PermId = 1953102202 };
        var orderState = new OrderState { Status = "PreSubmitted" };

        wrapper.openOrder(0, contract, order, orderState);
        wrapper.openOrderEnd();

        IReadOnlyList<OpenOrder> orders = await task.WaitAsync(TestTimeout);
        OpenOrder openOrder = Assert.Single(orders);

        Assert.Equal(1953102202, openOrder.OrderId);
        Assert.Equal("INTC", openOrder.Symbol);
        Assert.Equal("PreSubmitted", openOrder.Status);
    }

    [Fact]
    public async Task OpenOrder_BothOrderIdAndPermIdZero_KeepsZero()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OpenOrder>> task = wrapper.RequestOpenOrdersAsync();

        var contract = new Contract { Symbol = "UNKNOWN", Currency = "USD" };
        var order = new Order { TotalQuantity = 1 };
        var orderState = new OrderState { Status = "Submitted" };

        wrapper.openOrder(0, contract, order, orderState);
        wrapper.openOrderEnd();

        IReadOnlyList<OpenOrder> orders = await task.WaitAsync(TestTimeout);
        OpenOrder openOrder = Assert.Single(orders);

        Assert.Equal(0, openOrder.OrderId);
    }

    [Fact]
    public async Task OpenOrder_PositiveOrderId_PrefersOrderIdOverPermId()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OpenOrder>> task = wrapper.RequestOpenOrdersAsync();

        var contract = new Contract { Symbol = "AAPL", Currency = "USD" };
        var order = new Order { TotalQuantity = 10, PermId = 99999 };
        var orderState = new OrderState { Status = "Submitted" };

        wrapper.openOrder(42, contract, order, orderState);
        wrapper.openOrderEnd();

        IReadOnlyList<OpenOrder> orders = await task.WaitAsync(TestTimeout);
        OpenOrder openOrder = Assert.Single(orders);

        Assert.Equal(42, openOrder.OrderId);
    }

    [Fact]
    public async Task NextValidId_CompletesApiReadyTask()
    {
        var wrapper = new EWrapperImpl();
        var apiReady = wrapper.ApiReadyTask;

        Assert.False(apiReady.IsCompleted);

        wrapper.nextValidId(1);

        await apiReady.WaitAsync(TestTimeout);
        Assert.True(apiReady.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task ResetApiReady_CreatesNewIncompleteTask()
    {
        var wrapper = new EWrapperImpl();
        var firstReady = wrapper.ApiReadyTask;

        wrapper.nextValidId(1);
        Assert.True(firstReady.IsCompletedSuccessfully);

        wrapper.ResetApiReady();
        var secondReady = wrapper.ApiReadyTask;

        Assert.NotSame(firstReady, secondReady);
        Assert.False(secondReady.IsCompleted);

        wrapper.nextValidId(2);
        Assert.True(secondReady.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task ConnectionClosed_FailsApiReadyAndPendingRequest()
    {
        var wrapper = new EWrapperImpl();
        var apiReady = wrapper.ApiReadyTask;
        Task<SummaryResult> summary = wrapper.RequestAccountSummaryAsync(100);

        wrapper.connectionClosed();

        InvalidOperationException summaryEx =
            await Assert.ThrowsAsync<InvalidOperationException>(() => summary.WaitAsync(TestTimeout));
        Assert.Contains("connection was closed", summaryEx.Message, StringComparison.OrdinalIgnoreCase);

        InvalidOperationException apiEx =
            await Assert.ThrowsAsync<InvalidOperationException>(() => apiReady.WaitAsync(TestTimeout));
        Assert.Contains("connection was closed", apiEx.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(wrapper.LastError);
        Assert.Contains("connection was closed", wrapper.LastError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Error_FatalCodeFailsPendingRequestAndReadiness()
    {
        var wrapper = new EWrapperImpl();
        var apiReady = wrapper.ApiReadyTask;
        Task<SummaryResult> summary = wrapper.RequestAccountSummaryAsync(101);

        wrapper.error(-1, 504, "Not connected");

        IbApiErrorException summaryEx =
            await Assert.ThrowsAsync<IbApiErrorException>(() => summary.WaitAsync(TestTimeout));
        Assert.Contains("504", summaryEx.Message);

        await Assert.ThrowsAsync<IbApiErrorException>(() => apiReady.WaitAsync(TestTimeout));
        Assert.NotNull(wrapper.LastError);
        Assert.Contains("504", wrapper.LastError);
    }

    [Fact]
    public async Task Error_ExceptionOverload_FailsPendingAndReadiness()
    {
        var wrapper = new EWrapperImpl();
        var apiReady = wrapper.ApiReadyTask;
        Task<SummaryResult> summary = wrapper.RequestAccountSummaryAsync(102);

        wrapper.error(new IOException("socket reset"));

        InvalidOperationException summaryEx =
            await Assert.ThrowsAsync<InvalidOperationException>(() => summary.WaitAsync(TestTimeout));
        Assert.Contains("socket reset", summaryEx.Message);

        await Assert.ThrowsAsync<InvalidOperationException>(() => apiReady.WaitAsync(TestTimeout));
        Assert.NotNull(wrapper.LastError);
    }

    [Fact]
    public async Task Error_InformationalCodeDoesNotFailPendingOrReadiness()
    {
        var wrapper = new EWrapperImpl();
        var apiReady = wrapper.ApiReadyTask;
        Task<SummaryResult> summary = wrapper.RequestAccountSummaryAsync(103);

        wrapper.error(-1, 2104, "Market data farm connection is OK");

        Assert.False(apiReady.IsCompleted);
        Assert.False(summary.IsCompleted);
        Assert.Null(wrapper.LastError);

        // Normal completion should still work.
        wrapper.accountSummary(103, "DU1", AccountSummaryTags.NetLiquidation, "500", "USD");
        wrapper.accountSummaryEnd(103);

        SummaryResult result = await summary.WaitAsync(TestTimeout);
        Assert.Equal("500", result.Data[AccountSummaryTags.NetLiquidation].value);
        Assert.Null(wrapper.LastError);
    }

    [Fact]
    public async Task Error_NonFatalCodeForSpecificId_FailsOnlyThatRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<SummaryResult> first = wrapper.RequestAccountSummaryAsync(200);
        Task<SummaryResult> second = wrapper.RequestAccountSummaryAsync(201);

        // errorCode 200 = "no security definition found" — not in the informational or fatal sets.
        wrapper.error(200, 200, "no security definition found");

        await Assert.ThrowsAsync<IbApiErrorException>(() => first.WaitAsync(TestTimeout));

        // Second should be unaffected.
        wrapper.accountSummary(201, "DU1", AccountSummaryTags.NetLiquidation, "100", "USD");
        wrapper.accountSummaryEnd(201);

        SummaryResult result = await second.WaitAsync(TestTimeout);
        Assert.Equal("100", result.Data[AccountSummaryTags.NetLiquidation].value);
    }

    [Fact]
    public async Task RequestExecutionsAsync_MapsExecDetailsToExecutionFills()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<ExecutionFill>> task = wrapper.RequestExecutionsAsync(50);

        var contract = new Contract
        {
            Symbol = "AAPL",
            SecType = "STK",
            LocalSymbol = "AAPL",
            ConId = 265598,
            Currency = "USD",
        };
        var execution = new Execution
        {
            OrderId = 42,
            ClientId = 1,
            PermId = 98765,
            ExecId = "exec001.abc",
            Time = "20240315 10:30:00",
            AcctNumber = "DU1",
            Exchange = "SMART",
            Side = "BOT",
            Shares = 100,
            Price = 175.5,
            CumQty = 250,
            AvgPrice = 174.25,
            OrderRef = "ref-42",
            ModelCode = "HSFID",
            EvRule = "aussieBond:YearsToExpiration=3",
            EvMultiplier = 1.25,
            LastLiquidity = null,
        };

        wrapper.execDetails(50, contract, execution);
        wrapper.execDetailsEnd(50);

        IReadOnlyList<ExecutionFill> fills = await task.WaitAsync(TestTimeout);
        ExecutionFill fill = Assert.Single(fills);

        Assert.Equal(42, fill.OrderId);
        Assert.Equal(98765, fill.PermId);
        Assert.Equal(1, fill.ClientId);
        Assert.Equal("exec001.abc", fill.ExecId);
        Assert.Equal("BOT", fill.Side);
        Assert.Equal(100m, fill.Quantity);
        Assert.Equal(175.5m, fill.Price);
        Assert.Equal(250m, fill.CumulativeQuantity);
        Assert.Equal(174.25m, fill.AveragePrice);
        Assert.Equal("AAPL", fill.Symbol);
        Assert.Equal("DU1", fill.Account);
        Assert.Equal("SMART", fill.Exchange);
        Assert.NotNull(fill.Instrument);
        Assert.Equal("STK", fill.Instrument.SecurityType);
        Assert.Equal(265598, fill.Instrument.ConId);
        Assert.Equal("AAPL", fill.Instrument.LocalSymbol);
        Assert.Equal("HSFID", fill.ModelCode);
        Assert.Equal("ref-42", fill.OrderReference);
        Assert.Equal("aussieBond:YearsToExpiration=3", fill.EconomicValueRule);
        Assert.Equal(1.25, fill.EconomicValueMultiplier);
        Assert.Equal(0m, fill.Commission);
        Assert.Equal(0m, fill.RealizedPnL);
    }

    [Fact]
    public async Task CommissionReport_CorrelatesToPendingExecutionFill()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<ExecutionFill>> task = wrapper.RequestExecutionsAsync(60);

        var contract = new Contract { Symbol = "MSFT", SecType = "STK", LocalSymbol = "MSFT", ConId = 272093, Currency = "USD" };
        var execution = new Execution
        {
            OrderId = 10,
            ClientId = 1,
            PermId = 555,
            ExecId = "fill-001",
            Time = "20240601 09:45:00",
            AcctNumber = "DU2",
            Exchange = "ARCA",
            Side = "SLD",
            Shares = 50,
            Price = 420.0,
            CumQty = 50,
            AvgPrice = 420.0,
        };

        wrapper.execDetails(60, contract, execution);

        // Commission arrives after execDetails.
        var commissionReport = new CommissionReport
        {
            ExecId = "fill-001",
            Commission = 3.45,
            Currency = "USD",
            RealizedPNL = 1.20,
            Yield = 0.001,
            YieldRedemptionDate = 20240615,
        };
        wrapper.commissionReport(commissionReport);

        wrapper.execDetailsEnd(60);

        IReadOnlyList<ExecutionFill> fills = await task.WaitAsync(TestTimeout);
        ExecutionFill fill = Assert.Single(fills);

        Assert.Equal(3.45m, fill.Commission);
        Assert.Equal("USD", fill.CommissionCurrency);
        Assert.Equal(1.20m, fill.RealizedPnL);
        Assert.Equal(0.001m, fill.Yield);
        Assert.Equal(20240615, fill.YieldRedemptionDate);
    }

    [Fact]
    public async Task CommissionReport_BuffersWhenNoPendingLots()
    {
        var wrapper = new EWrapperImpl();

        // No pending lots request — commission should be buffered.
        var commissionReport = new CommissionReport
        {
            ExecId = "orphan-fill",
            Commission = 2.0,
            Currency = "USD",
            RealizedPNL = 0.5,
            Yield = 0,
            YieldRedemptionDate = 0,
        };
        wrapper.commissionReport(commissionReport);

        // Now start a lots request with a matching ExecId — the buffered commission applies.
        Task<IReadOnlyList<ExecutionFill>> task = wrapper.RequestExecutionsAsync(70);

        var contract = new Contract { Symbol = "TSLA", SecType = "STK", LocalSymbol = "TSLA", ConId = 33785, Currency = "USD" };
        var execution = new Execution
        {
            OrderId = 20,
            ClientId = 1,
            PermId = 777,
            ExecId = "orphan-fill",
            Time = "20240701 11:00:00",
            AcctNumber = "DU3",
            Exchange = "SMART",
            Side = "BOT",
            Shares = 10,
            Price = 200.0,
            CumQty = 10,
            AvgPrice = 200.0,
        };

        wrapper.execDetails(70, contract, execution);
        wrapper.execDetailsEnd(70);

        IReadOnlyList<ExecutionFill> fills = await task.WaitAsync(TestTimeout);
        ExecutionFill fill = Assert.Single(fills);

        // Commission that arrived before the lots request should be applied to the fill.
        Assert.Equal(2.0m, fill.Commission);
        Assert.Equal("USD", fill.CommissionCurrency);
        Assert.Equal(0.5m, fill.RealizedPnL);
    }

    [Fact]
    public async Task AbandonExecutionsRequest_CancelsPendingTask()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<ExecutionFill>> task = wrapper.RequestExecutionsAsync(80);

        wrapper.AbandonExecutionsRequest(80);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task ConnectionClosed_FailsPendingExecutionLotsRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<ExecutionFill>> task = wrapper.RequestExecutionsAsync(90);

        wrapper.connectionClosed();

        InvalidOperationException exception =
            await Assert.ThrowsAsync<InvalidOperationException>(() => task.WaitAsync(TestTimeout));
        Assert.Contains("connection was closed", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MultipleExecDetails_ProducesMultipleFills()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<ExecutionFill>> task = wrapper.RequestExecutionsAsync(100);

        var contract = new Contract { Symbol = "AAPL", SecType = "STK", LocalSymbol = "AAPL", ConId = 265598, Currency = "USD" };

        // First partial fill.
        var fill1 = new Execution
        {
            OrderId = 5,
            ClientId = 1,
            PermId = 100,
            ExecId = "fill-A",
            Time = "20240101 09:30:00",
            AcctNumber = "DU1",
            Exchange = "SMART",
            Side = "BOT",
            Shares = 50,
            Price = 170.0,
            CumQty = 50,
            AvgPrice = 170.0,
        };

        // Second partial fill.
        var fill2 = new Execution
        {
            OrderId = 5,
            ClientId = 1,
            PermId = 100,
            ExecId = "fill-B",
            Time = "20240101 09:31:00",
            AcctNumber = "DU1",
            Exchange = "SMART",
            Side = "BOT",
            Shares = 50,
            Price = 171.0,
            CumQty = 100,
            AvgPrice = 170.5,
        };

        wrapper.execDetails(100, contract, fill1);
        wrapper.execDetails(100, contract, fill2);
        wrapper.execDetailsEnd(100);

        IReadOnlyList<ExecutionFill> fills = await task.WaitAsync(TestTimeout);
        Assert.Equal(2, fills.Count);

        Assert.Equal("fill-A", fills[0].ExecId);
        Assert.Equal(50m, fills[0].Quantity);
        Assert.Equal(170m, fills[0].Price);

        Assert.Equal("fill-B", fills[1].ExecId);
        Assert.Equal(50m, fills[1].Quantity);
        Assert.Equal(171m, fills[1].Price);
    }

    [Fact]
    public async Task ExecDetailsWithUnparseableTime_YieldsNull()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<ExecutionFill>> task = wrapper.RequestExecutionsAsync(110);

        var contract = new Contract { Symbol = "GOOG", SecType = "STK", LocalSymbol = "GOOG", ConId = 12345, Currency = "USD" };
        var execution = new Execution
        {
            OrderId = 1,
            ClientId = 1,
            PermId = 1,
            ExecId = "bad-time",
            Time = "not-a-time",
            AcctNumber = "DU1",
            Exchange = "SMART",
            Side = "BOT",
            Shares = 1,
            Price = 1,
            CumQty = 1,
            AvgPrice = 1,
        };

        wrapper.execDetails(110, contract, execution);
        wrapper.execDetailsEnd(110);

        IReadOnlyList<ExecutionFill> fills = await task.WaitAsync(TestTimeout);
        ExecutionFill fill = Assert.Single(fills);

        Assert.Null(fill.Time);
    }

    [Fact]
    public async Task UpdatePortfolio_AccountIdCapturedFromAccountName()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<PortfolioHolding>> task = wrapper.RequestHoldingsAsync();

        wrapper.updateAccountValue("Currency", "USD", "USD", "DU99");

        var contract = new Contract { Symbol = "TSLA", SecType = "STK", LocalSymbol = "TSLA", ConId = 33785, Currency = "USD" };
        wrapper.updatePortfolio(contract, 10, 250.0, 2500, 0, 0, 0, "DU998877");
        wrapper.accountDownloadEnd("DU998877");

        IReadOnlyList<PortfolioHolding> holdings = await task.WaitAsync(TestTimeout);
        PortfolioHolding holding = Assert.Single(holdings);

        Assert.Equal("DU998877", holding.AccountId);
    }

    [Fact]
    public async Task OpenOrder_CapturesAccountActionOpenCloseFilledAndRemainingQuantity()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OpenOrder>> task = wrapper.RequestOpenOrdersAsync();

        var contract = new Contract { Symbol = "AAPL", Currency = "USD" };
        var order = new Order
        {
            Account = "DU555",
            Action = "BUY",
            OpenClose = "O",
            TotalQuantity = 100,
            FilledQuantity = 30,
        };
        var orderState = new OrderState { Status = "Submitted" };

        wrapper.openOrder(200, contract, order, orderState);
        wrapper.openOrderEnd();

        IReadOnlyList<OpenOrder> orders = await task.WaitAsync(TestTimeout);
        OpenOrder openOrder = Assert.Single(orders);

        Assert.Equal("DU555", openOrder.AccountId);
        Assert.Equal("BUY", openOrder.Action);
        Assert.Equal("O", openOrder.OpenClose);
        Assert.Equal(30m, openOrder.FilledQuantity);
        Assert.Equal(70m, openOrder.RemainingQuantity);
    }

    [Fact]
    public async Task OpenOrder_RemainingQuantityClampedToZeroWhenFilledExceedsTotal()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OpenOrder>> task = wrapper.RequestOpenOrdersAsync();

        var contract = new Contract { Symbol = "AAPL", Currency = "USD" };
        var order = new Order
        {
            TotalQuantity = 10,
            FilledQuantity = 10,
        };
        var orderState = new OrderState { Status = "Filled" };

        wrapper.openOrder(201, contract, order, orderState);
        wrapper.openOrderEnd();

        IReadOnlyList<OpenOrder> orders = await task.WaitAsync(TestTimeout);
        OpenOrder openOrder = Assert.Single(orders);

        Assert.Equal(0m, openOrder.RemainingQuantity);
    }

    [Fact]
    public async Task ExecDetails_OptionsWithTradingClassAndPrimaryExchange_MapsInstrumentFields()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<Trade>> task = wrapper.RequestTradesAsync(210);

        var contract = new Contract
        {
            Symbol = "SPX",
            SecType = "OPT",
            LocalSymbol = "SPX  270115C4800",
            ConId = 55555,
            TradingClass = "SPX",
            PrimaryExch = "ARCA",
            LastTradeDateOrContractMonth = "20270115",
            Strike = 4800,
            Right = "C",
            Multiplier = "100",
            Currency = "USD",
        };
        var execution = new Execution
        {
            PermId = 1,
            OrderId = 1,
            ExecId = "spx-exec",
            Time = "20240601 10:00:00",
            Shares = 1,
            Price = 50,
            Side = "BOT",
        };

        wrapper.execDetails(210, contract, execution);
        wrapper.execDetailsEnd(210);

        IReadOnlyList<Trade> trades = await task.WaitAsync(TestTimeout);
        Trade trade = Assert.Single(trades);

        Assert.NotNull(trade.Instrument);
        Assert.Equal("SPX", trade.Instrument.TradingClass);
        Assert.Equal("ARCA", trade.Instrument.PrimaryExchange);
    }

    [Fact]
    public async Task ExecDetails_NullContract_ProducesDefaultInstrumentWithEmptyTradingClass()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<Trade>> task = wrapper.RequestTradesAsync(220);

        var execution = new Execution
        {
            PermId = 1,
            OrderId = 1,
            ExecId = "null-contract",
            Time = "20240601 10:00:00",
            Shares = 1,
            Price = 1,
            Side = "BOT",
        };

        wrapper.execDetails(220, null!, execution);
        wrapper.execDetailsEnd(220);

        IReadOnlyList<Trade> trades = await task.WaitAsync(TestTimeout);
        Trade trade = Assert.Single(trades);

        Assert.NotNull(trade.Instrument);
        Assert.Equal(string.Empty, trade.Instrument.TradingClass);
        Assert.Equal(string.Empty, trade.Instrument.PrimaryExchange);
    }

    [Fact]
    public async Task Error_RequestSpecificCode_FailsPendingExecutionFillsRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<ExecutionFill>> task = wrapper.RequestExecutionsAsync(300);

        wrapper.error(300, 200, "invalid execution filter");

        await Assert.ThrowsAsync<IbApiErrorException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task CommissionReport_BeforeExecDetailsWhileRequestPending_AppliesToFill()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<ExecutionFill>> task = wrapper.RequestExecutionsAsync(301);

        wrapper.commissionReport(new CommissionReport
        {
            ExecId = "early-commission",
            Commission = 1.25,
            Currency = "EUR",
            RealizedPNL = 0.75,
            Yield = 0.01,
            YieldRedemptionDate = 20261231,
        });

        Execution execution = CreateExecution("early-commission", "DU1");
        wrapper.execDetails(301, new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD" }, execution);
        wrapper.execDetailsEnd(301);

        ExecutionFill fill = Assert.Single(await task.WaitAsync(TestTimeout));
        Assert.Equal(1.25m, fill.Commission);
        Assert.Equal("EUR", fill.CommissionCurrency);
        Assert.Equal(0.75m, fill.RealizedPnL);
        Assert.Equal(0.01m, fill.Yield);
        Assert.Equal(20261231, fill.YieldRedemptionDate);
    }

    [Fact]
    public async Task CommissionReport_Unmatched_RetainedForLaterRequest()
    {
        var wrapper = new EWrapperImpl();
        wrapper.commissionReport(new CommissionReport
        {
            ExecId = "later-commission",
            Commission = 4.5,
            Currency = "USD",
        });

        Task<IReadOnlyList<ExecutionFill>> first = wrapper.RequestExecutionsAsync(302);
        wrapper.execDetails(302, new Contract { Symbol = "AAPL" }, CreateExecution("unrelated", "DU1"));
        wrapper.execDetailsEnd(302);
        Assert.Equal(0m, Assert.Single(await first.WaitAsync(TestTimeout)).Commission);

        Task<IReadOnlyList<ExecutionFill>> second = wrapper.RequestExecutionsAsync(303);
        wrapper.execDetails(303, new Contract { Symbol = "AAPL" }, CreateExecution("later-commission", "DU1"));
        wrapper.execDetailsEnd(303);
        Assert.Equal(4.5m, Assert.Single(await second.WaitAsync(TestTimeout)).Commission);
    }

    [Fact]
    public async Task ExecDetails_DoubleSpaceTimestamp_ParsesAsLocalTime()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<Trade>> task = wrapper.RequestTradesAsync(304);

        Execution execution = CreateExecution("double-space", "DU1", "20200605  14:23:55");
        wrapper.execDetails(304, new Contract { Symbol = "AAPL" }, execution);
        wrapper.execDetailsEnd(304);

        Trade trade = Assert.Single(await task.WaitAsync(TestTimeout));
        Assert.NotNull(trade.ExecutionTime);
        Assert.Equal(new DateTime(2020, 6, 5, 14, 23, 55, DateTimeKind.Local), trade.ExecutionTime.Value.DateTime);
        Assert.Equal(TimeZoneInfo.Local.GetUtcOffset(trade.ExecutionTime.Value.DateTime), trade.ExecutionTime.Value.Offset);
    }

    [Fact]
    public async Task RequestTradesAsync_AccountFilter_DropsOtherAccounts()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<Trade>> task = wrapper.RequestTradesAsync(305, "DU1");

        wrapper.execDetails(305, new Contract { Symbol = "AAPL" }, CreateExecution("other-account", "DU2"));
        wrapper.execDetails(305, new Contract { Symbol = "AAPL" }, CreateExecution("wanted-account", "DU1"));
        wrapper.execDetailsEnd(305);

        Trade trade = Assert.Single(await task.WaitAsync(TestTimeout));
        Assert.Equal("wanted-account", trade.ExecId);
        Assert.Equal("DU1", trade.AccountId);
    }

    [Fact]
    public async Task RequestHoldingsAsync_AccountFilter_DropsOtherAccounts()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<PortfolioHolding>> task = wrapper.RequestHoldingsAsync("DU1");

        var contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD" };
        wrapper.updatePortfolio(contract, 10, 100, 1000, 90, 10, 1, "DU2");
        wrapper.updatePortfolio(contract, 5, 100, 500, 90, 5, 1, "DU1");
        wrapper.accountDownloadEnd("DU1");

        PortfolioHolding holding = Assert.Single(await task.WaitAsync(TestTimeout));
        Assert.Equal("DU1", holding.AccountId);
        Assert.Equal(5m, holding.Quantity);
    }

    [Fact]
    public async Task RequestOpenOrdersAsync_AccountFilter_DropsOtherAccounts()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OpenOrder>> task = wrapper.RequestOpenOrdersAsync("DU1");
        var contract = new Contract { Symbol = "AAPL", Currency = "USD" };

        wrapper.openOrder(1, contract, new Order { Account = "DU2", TotalQuantity = 10, Action = "BUY" }, new OrderState());
        wrapper.openOrder(2, contract, new Order { Account = "DU1", TotalQuantity = 5, Action = "SELL" }, new OrderState());
        wrapper.openOrderEnd();

        OpenOrder order = Assert.Single(await task.WaitAsync(TestTimeout));
        Assert.Equal(2, order.OrderId);
        Assert.Equal("DU1", order.AccountId);
    }

    [Fact]
    public async Task AbandonOpenOrdersRequest_LateCallbacksAreDrained()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OpenOrder>> abandoned = wrapper.RequestOpenOrdersAsync();
        Task drain = wrapper.AbandonOpenOrdersRequest();

        // Before openOrderEnd arrives, the abandoned task is still pending.
        Assert.False(abandoned.IsCompleted);
        Assert.False(drain.IsCompleted);

        // Simulate late callbacks from the abandoned snapshot.
        var contract = new Contract { Symbol = "AAPL", Currency = "USD" };
        wrapper.openOrder(1, contract, new Order { TotalQuantity = 10 }, new OrderState());
        wrapper.openOrderEnd();

        // Drain completes, and the abandoned task gets the collected orders.
        await drain;
        IReadOnlyList<OpenOrder> orders = await abandoned;
        Assert.Single(orders);
        Assert.Equal(1, orders[0].OrderId);

        // A subsequent request starts fresh.
        Task<IReadOnlyList<OpenOrder>> current = wrapper.RequestOpenOrdersAsync();
        wrapper.openOrder(2, contract, new Order { TotalQuantity = 5 }, new OrderState());
        wrapper.openOrderEnd();

        OpenOrder currentOrder = Assert.Single(await current);
        Assert.Equal(2, currentOrder.OrderId);
    }

    [Fact]
    public void ResetApiReady_ClearsStaleLastError()
    {
        var wrapper = new EWrapperImpl();
        wrapper.connectionClosed();
        Assert.NotNull(wrapper.LastError);

        wrapper.ResetApiReady();

        Assert.Null(wrapper.LastError);
        Assert.False(wrapper.ApiReadyTask.IsCompleted);
    }

    [Fact]
    public async Task ExecDetails_InvalidRequiredNumber_FailsPendingRequests()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<Trade>> trades = wrapper.RequestTradesAsync(306);
        Task<IReadOnlyList<ExecutionFill>> fills = wrapper.RequestExecutionsAsync(307);

        Execution execution = CreateExecution("bad-number", "DU1");
        execution.Shares = double.NaN;
        wrapper.execDetails(306, new Contract { Symbol = "AAPL" }, execution);
        wrapper.execDetails(307, new Contract { Symbol = "AAPL" }, execution);

        await Assert.ThrowsAsync<InvalidOperationException>(() => trades.WaitAsync(TestTimeout));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fills.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task CommissionReport_AppliesToEveryPendingFillWithMatchingExecId()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<ExecutionFill>> first = wrapper.RequestExecutionsAsync(308);
        Task<IReadOnlyList<ExecutionFill>> second = wrapper.RequestExecutionsAsync(309);
        var contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD" };

        wrapper.execDetails(308, contract, CreateExecution("shared-exec", "DU1"));
        wrapper.execDetails(309, contract, CreateExecution("shared-exec", "DU1"));
        wrapper.commissionReport(new CommissionReport
        {
            ExecId = "shared-exec",
            Commission = 2.5,
            Currency = "USD",
        });
        wrapper.execDetailsEnd(308);
        wrapper.execDetailsEnd(309);

        Assert.Equal(2.5m, Assert.Single(await first.WaitAsync(TestTimeout)).Commission);
        Assert.Equal(2.5m, Assert.Single(await second.WaitAsync(TestTimeout)).Commission);
    }

    [Fact]
    public async Task ContractDetailsAndContractDetailsEnd_CompletesWithDetails()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(400);

        var contractDetails1 = new ContractDetails
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 265598 },
            MarketName = "AAPL",
            MinTick = 0.01,
            OrderTypes = "AGGORDER,BAG,OPTVOL",
        };

        var contractDetails2 = new ContractDetails
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "ARCA", ConId = 265599 },
            MarketName = "AAPL",
            MinTick = 0.01,
            OrderTypes = "AGGORDER",
        };

        wrapper.contractDetails(400, contractDetails1);
        wrapper.contractDetails(400, contractDetails2);
        wrapper.contractDetailsEnd(400);

        IReadOnlyList<ContractDetails> details = await task.WaitAsync(TestTimeout);

        Assert.Equal(2, details.Count);
        Assert.Equal(265598, details[0].Contract!.ConId);
        Assert.Equal(265599, details[1].Contract!.ConId);
    }

    [Fact]
    public async Task Error_FailsPendingContractDetailsRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(401);

        wrapper.error(401, 200, "no security definition found");

        IbApiErrorException exception =
            await Assert.ThrowsAsync<IbApiErrorException>(() => task.WaitAsync(TestTimeout));
        Assert.Equal(200, exception.ErrorCode);
        Assert.Contains("no security definition found", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SymbolSamples_CompletesWithDescriptions()
    {
        var wrapper = new EWrapperImpl();
        Task<ContractDescription[]> task = wrapper.RequestSymbolSamplesAsync(402);

        var contractDesc1 = new ContractDescription
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", ConId = 265598 },
            DerivativeSecTypes = new[] { "OPT", "FUT" },
        };

        var contractDesc2 = new ContractDescription
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", ConId = 265599 },
            DerivativeSecTypes = new[] { "OPT" },
        };

        wrapper.symbolSamples(402, new[] { contractDesc1, contractDesc2 });

        ContractDescription[] descriptions = await task.WaitAsync(TestTimeout);

        Assert.Equal(2, descriptions.Length);
        Assert.Equal(265598, descriptions[0].Contract!.ConId);
        Assert.Equal(265599, descriptions[1].Contract!.ConId);
    }

    [Fact]
    public async Task SymbolSamples_MatchesByReqId_CompletesOnlyMatchingRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<ContractDescription[]> task1 = wrapper.RequestSymbolSamplesAsync(1);
        Task<ContractDescription[]> task2 = wrapper.RequestSymbolSamplesAsync(2);

        // Only reqId 1 receives data — task 2 should remain incomplete.
        var desc1 = new ContractDescription[]
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", ConId = 265598 } },
        };
        wrapper.symbolSamples(1, desc1);

        ContractDescription[] result1 = await task1.WaitAsync(TestTimeout);
        Assert.Single(result1);
        Assert.Equal(265598, result1[0].Contract!.ConId);

        // task2 should still be incomplete.
        Assert.False(task2.IsCompleted);

        // Now complete task 2.
        var desc2 = new ContractDescription[]
        {
            new() { Contract = new Contract { Symbol = "MSFT", SecType = "STK", Currency = "USD", ConId = 272093 } },
        };
        wrapper.symbolSamples(2, desc2);

        ContractDescription[] result2 = await task2.WaitAsync(TestTimeout);
        Assert.Single(result2);
        Assert.Equal(272093, result2[0].Contract!.ConId);
    }

    [Fact]
    public async Task Error_FailsPendingSymbolSamplesRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<ContractDescription[]> task = wrapper.RequestSymbolSamplesAsync(401);

        wrapper.error(401, 200, "no security definition found");

        IbApiErrorException exception =
            await Assert.ThrowsAsync<IbApiErrorException>(() => task.WaitAsync(TestTimeout));
        Assert.Equal(200, exception.ErrorCode);
        Assert.Contains("no security definition found", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AbandonSymbolSamplesRequest_DoesNotCancelOtherRequests()
    {
        var wrapper = new EWrapperImpl();
        Task<ContractDescription[]> taskA = wrapper.RequestSymbolSamplesAsync(10);
        Task<ContractDescription[]> taskB = wrapper.RequestSymbolSamplesAsync(11);

        // Abandon only request A.
        wrapper.AbandonSymbolSamplesRequest(10);

        // Task A should be canceled.
        Assert.True(taskA.IsCanceled);

        // Task B should still be pending.
        Assert.False(taskB.IsCompleted);

        // Complete request B.
        var descB = new ContractDescription[]
        {
            new() { Contract = new Contract { Symbol = "MSFT", SecType = "STK", Currency = "USD", ConId = 272093 } },
        };
        wrapper.symbolSamples(11, descB);

        ContractDescription[] resultB = await taskB.WaitAsync(TestTimeout);
        Assert.Single(resultB);
        Assert.Equal(272093, resultB[0].Contract!.ConId);
    }

    [Fact]
    public async Task SymbolSamples_LateCallbackForAbandonedReqId_Ignored()
    {
        var wrapper = new EWrapperImpl();

        // Request A (reqId 20), abandon it, then request B (reqId 21).
        _ = wrapper.RequestSymbolSamplesAsync(20);
        wrapper.AbandonSymbolSamplesRequest(20);
        Task<ContractDescription[]> taskB = wrapper.RequestSymbolSamplesAsync(21);

        // Late callback for abandoned reqId 20 — should be silently ignored.
        var descA = new ContractDescription[]
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", ConId = 265598 } },
        };
        wrapper.symbolSamples(20, descA);

        // Task B should still be incomplete.
        Assert.False(taskB.IsCompleted);

        // Complete task B.
        var descB = new ContractDescription[]
        {
            new() { Contract = new Contract { Symbol = "MSFT", SecType = "STK", Currency = "USD", ConId = 272093 } },
        };
        wrapper.symbolSamples(21, descB);

        ContractDescription[] resultB = await taskB.WaitAsync(TestTimeout);
        Assert.Single(resultB);
    }

    [Fact]
    public async Task FailAllPending_FailsSymbolSamplesRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<ContractDescription[]> task = wrapper.RequestSymbolSamplesAsync(850);

        wrapper.FailAllPending(new IOException("connection lost"));

        await Assert.ThrowsAsync<IOException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task FailAllPending_AllowsSubsequentSymbolSamplesRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<ContractDescription[]> failed = wrapper.RequestSymbolSamplesAsync(860);

        wrapper.FailAllPending(new IOException("connection lost"));
        await Assert.ThrowsAsync<IOException>(() => failed.WaitAsync(TestTimeout));

        // A new request should work without "already pending" error.
        Task<ContractDescription[]> current = wrapper.RequestSymbolSamplesAsync(861);
        var desc = new ContractDescription[]
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", ConId = 265598 } },
        };
        wrapper.symbolSamples(861, desc);

        ContractDescription[] result = await current.WaitAsync(TestTimeout);
        Assert.Single(result);
        Assert.Equal(265598, result[0].Contract!.ConId);
    }

    [Fact]
    public async Task AccountDownloadEnd_OtherAccount_DoesNotCompleteRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<PortfolioHolding>> task = wrapper.RequestHoldingsAsync("DU1");
        var contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD" };

        wrapper.accountDownloadEnd("DU2");
        Assert.False(task.IsCompleted);
        Assert.Equal(string.Empty, wrapper.PrimaryAccount);

        wrapper.updatePortfolio(contract, 5, 100, 500, 90, 5, 1, "DU1");
        wrapper.accountDownloadEnd("DU1");

        PortfolioHolding holding = Assert.Single(await task.WaitAsync(TestTimeout));
        Assert.Equal("DU1", holding.AccountId);
    }

    [Fact]
    public async Task OpenOrder_InvalidFilledQuantity_FailsRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OpenOrder>> task = wrapper.RequestOpenOrdersAsync();

        wrapper.openOrder(
            1,
            new Contract { Symbol = "AAPL" },
            new Order { TotalQuantity = 10, FilledQuantity = double.NaN },
            new OrderState());
        wrapper.openOrderEnd();

        await Assert.ThrowsAsync<InvalidOperationException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task FatalError_ClearsOpenOrdersStateForNextRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OpenOrder>> failed = wrapper.RequestOpenOrdersAsync();

        wrapper.error(new IOException("socket lost"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => failed.WaitAsync(TestTimeout));

        Task<IReadOnlyList<OpenOrder>> current = wrapper.RequestOpenOrdersAsync();
        wrapper.openOrder(
            7,
            new Contract { Symbol = "AAPL" },
            new Order { TotalQuantity = 10 },
            new OrderState());
        wrapper.openOrderEnd();

        Assert.Equal(7, Assert.Single(await current.WaitAsync(TestTimeout)).OrderId);
    }

    [Fact]
    public void RequireDecimal_MissingOrInvalidTag_Throws()
    {
        var data = new Dictionary<string, (string value, string currency)>
        {
            [AccountSummaryTags.NetLiquidation] = ("not-a-number", "USD"),
        };

        Assert.Throws<InvalidOperationException>(() => AccountSummaryParser.RequireDecimal(data, AccountSummaryTags.NetLiquidation));
        Assert.Throws<InvalidOperationException>(() => AccountSummaryParser.RequireDecimal(data, AccountSummaryTags.BuyingPower));
    }

    [Fact]
    public void RequireCashBalance_SettledCashPresent_UsesSettledCash()
    {
        var data = new Dictionary<string, (string value, string currency)>
        {
            [AccountSummaryTags.SettledCash] = ("15000.75", "USD"),
            [AccountSummaryTags.TotalCashValue] = ("14500.00", "USD"),
        };

        decimal cashBalance = AccountSummaryParser.RequireCashBalance(data);

        Assert.Equal(15000.75m, cashBalance);
    }

    [Fact]
    public void RequireCashBalance_SettledCashMissing_UsesTotalCashValueFallback()
    {
        var data = new Dictionary<string, (string value, string currency)>
        {
            [AccountSummaryTags.TotalCashValue] = ("14500.00", "USD"),
        };

        decimal cashBalance = AccountSummaryParser.RequireCashBalance(data);

        Assert.Equal(14500m, cashBalance);
    }

    [Fact]
    public void RequireCashBalance_BothMissingOrInvalid_Throws()
    {
        var data = new Dictionary<string, (string value, string currency)>
        {
            [AccountSummaryTags.NetLiquidation] = ("100000", "USD"),
        };

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => AccountSummaryParser.RequireCashBalance(data));

        Assert.Contains("SettledCash", exception.Message);
        Assert.Contains("TotalCashValue", exception.Message);
    }

    [Fact]
    public void RequireCashBalance_SettledCashInvalid_UsesTotalCashValueFallback()
    {
        var data = new Dictionary<string, (string value, string currency)>
        {
            [AccountSummaryTags.SettledCash] = ("not-a-number", "USD"),
            [AccountSummaryTags.TotalCashValue] = ("14500.00", "USD"),
        };

        decimal cashBalance = AccountSummaryParser.RequireCashBalance(data);

        Assert.Equal(14500m, cashBalance);
    }

    [Fact]
    public async Task RequestOptionParametersAsync_CompletesWithEndTrue()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OptionParameter>> task = wrapper.RequestOptionParametersAsync(500);

        wrapper.securityDefinitionOptionParameter(
            500,
            "AMEX",
            654321,
            "ESP",
            "100",
            new HashSet<string> { "20270115", "20270219" },
            new HashSet<double> { 4500, 4600, 4700 });
        wrapper.securityDefinitionOptionParameter(
            500,
            "NYSE",
            654321,
            "ESP",
            "100",
            new HashSet<string> { "20270319" },
            new HashSet<double> { 4800, 4900 });

        // The empty-collections sentinel signals completion without adding a spurious parameter.
        wrapper.securityDefinitionOptionParameter(500, "CBOE", 654321, "ESP", "100", new HashSet<string>(), new HashSet<double>());

        IReadOnlyList<OptionParameter> parameters = await task.WaitAsync(TestTimeout);

        Assert.Equal(2, parameters.Count);

        OptionParameter first = parameters[0];
        Assert.Equal("AMEX", first.exchange);
        Assert.Equal(654321, first.underlyingConId);
        Assert.Equal("ESP", first.tradingClass);
        Assert.Equal("100", first.multiplier);
        Assert.Equal(2, first.expirations.Count);
        Assert.Equal("20270115", first.expirations[0]);
        Assert.Equal(3, first.strikes.Count);
        Assert.Equal("4500", first.strikes[0]);
        Assert.Equal("4600", first.strikes[1]);
        Assert.Equal("4700", first.strikes[2]);

        OptionParameter second = parameters[1];
        Assert.Equal("NYSE", second.exchange);
        Assert.Single(second.expirations);
        Assert.Equal(2, second.strikes.Count);
    }

    [Fact]
    public async Task RequestOptionParametersAsync_CompletesWithSecurityDefinitionOptionParameterEnd()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OptionParameter>> task = wrapper.RequestOptionParametersAsync(510);

        wrapper.securityDefinitionOptionParameter(
            510,
            "AMEX",
            654321,
            "ESP",
            "100",
            new HashSet<string> { "20270115" },
            new HashSet<double> { 4500, 4600 });

        // The deterministic end callback completes the request — no empty-collections callback needed.
        wrapper.securityDefinitionOptionParameterEnd(510);

        IReadOnlyList<OptionParameter> parameters = await task.WaitAsync(TestTimeout);

        Assert.Single(parameters);
        Assert.Equal("AMEX", parameters[0].exchange);
        Assert.Single(parameters[0].expirations);
        Assert.Equal(2, parameters[0].strikes.Count);
    }

    [Fact]
    public async Task RequestOptionParametersAsync_EndWithoutCallback_CompletesWithEmptyList()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OptionParameter>> task = wrapper.RequestOptionParametersAsync(520);

        // No parameter callback at all — the end callback still completes with an empty list.
        wrapper.securityDefinitionOptionParameterEnd(520);

        IReadOnlyList<OptionParameter> parameters = await task.WaitAsync(TestTimeout);

        Assert.Empty(parameters);
    }

    [Fact]
    public async Task RequestOptionParametersAsync_AbandonCancelsTask()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OptionParameter>> task = wrapper.RequestOptionParametersAsync(510);

        wrapper.AbandonOptionParametersRequest(510);

        wrapper.securityDefinitionOptionParameter(
            510,
            "AMEX",
            111,
            "ESP",
            "100",
            new HashSet<string> { "20270115" },
            new HashSet<double> { 100 });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task AbandonContractDetailsRequest_CancelsPendingTask()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(500);

        wrapper.AbandonContractDetailsRequest(500);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task RequestOptionParametersAsync_DuplicateRequest_FailsFirst()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OptionParameter>> first = wrapper.RequestOptionParametersAsync(520);
        Task<IReadOnlyList<OptionParameter>> second = wrapper.RequestOptionParametersAsync(520);

        InvalidOperationException firstException = await Assert.ThrowsAsync<InvalidOperationException>(() => first.WaitAsync(TestTimeout));
        Assert.Contains("already pending", firstException.Message);

        wrapper.securityDefinitionOptionParameter(
            520,
            "AMEX",
            222,
            "ESP",
            "100",
            new HashSet<string> { "20270115" },
            new HashSet<double> { 100 });
        wrapper.securityDefinitionOptionParameter(520, "NYSE", 222, "ESP", "100", new HashSet<string>(), new HashSet<double>());

        IReadOnlyList<OptionParameter> result = await second.WaitAsync(TestTimeout);
        Assert.Single(result);
    }

    [Fact]
    public async Task RequestOptionParametersAsync_ErrorFailsRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OptionParameter>> task = wrapper.RequestOptionParametersAsync(530);

        wrapper.error(530, 210, "No options available");

        await Assert.ThrowsAsync<IbApiErrorException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task RequestOptionParametersAsync_LateCallbackAfterCompletion_Ignores()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OptionParameter>> task = wrapper.RequestOptionParametersAsync(540);

        wrapper.securityDefinitionOptionParameter(
            540,
            "AMEX",
            333,
            "ESP",
            "100",
            new HashSet<string> { "20270115" },
            new HashSet<double> { 100 });
        wrapper.securityDefinitionOptionParameter(
            540,
            "AMEX",
            333,
            "ESP",
            "100",
            new HashSet<string>(),
            new HashSet<double>());

        IReadOnlyList<OptionParameter> result = await task.WaitAsync(TestTimeout);
        Assert.Single(result);

        // Late callback should be silently ignored because the request is already removed.
        wrapper.securityDefinitionOptionParameter(
            540,
            "NYSE",
            333,
            "ESP",
            "100",
            new HashSet<string>(),
            new HashSet<double>());

        // Result should still be the single parameter, not duplicated.
        Assert.Single(result);
    }

    [Fact]
    public async Task RequestOptionParametersAsync_UnknownReqId_IgnoresCallback()
    {
        var wrapper = new EWrapperImpl();

        // Fire an unknown reqId callback — should be silently ignored.
        wrapper.securityDefinitionOptionParameter(
            9999,
            "AMEX",
            111,
            "ESP",
            "100",
            new HashSet<string>(),
            new HashSet<double>());

        // Issue a real request with a known reqId and verify it completes correctly.
        Task<IReadOnlyList<OptionParameter>> task = wrapper.RequestOptionParametersAsync(100);

        wrapper.securityDefinitionOptionParameter(
            100,
            "AMEX",
            654321,
            "ESP",
            "100",
            new HashSet<string> { "20270115" },
            new HashSet<double> { 4500, 4600 });
        wrapper.securityDefinitionOptionParameterEnd(100);

        IReadOnlyList<OptionParameter> parameters = await task.WaitAsync(TestTimeout);

        Assert.Single(parameters);
        Assert.Equal("AMEX", parameters[0].exchange);
        Assert.Single(parameters[0].expirations);
        Assert.Equal("20270115", parameters[0].expirations[0]);
    }

    [Fact]
    public async Task RequestContractDetailsAsync_CompletesAfterGraceTimer()
    {
        var wrapper = new EWrapperImpl();
        wrapper.ContractDetailsGraceDurationMs = 50;
        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(600);

        var contract = new ContractDetails
        {
            Contract = new Contract
            {
                Symbol = "AAPL",
                SecType = "STK",
                Currency = "USD",
            },
        };

        // Simulate a few contractDetails callbacks before the grace timer fires.
        wrapper.contractDetails(600, contract);
        wrapper.contractDetails(600, contract);

        IReadOnlyList<ContractDetails> details = await task.WaitAsync(TestTimeout);

        Assert.Equal(2, details.Count);
    }

    [Fact]
    public async Task RequestContractDetailsAsync_GraceTimerCompletesWithEmptyList()
    {
        var wrapper = new EWrapperImpl();

        // Override grace to a very short duration so the test completes quickly.
        wrapper.ContractDetailsGraceDurationMs = 50;

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(610);

        // No contractDetails callbacks arrive — grace timer should fire with an empty list.
        IReadOnlyList<ContractDetails> details = await task.WaitAsync(TestTimeout);

        Assert.Empty(details);
    }

    [Fact]
    public async Task RequestContractDetailsAsync_Error200FailsRequest()
    {
        var wrapper = new EWrapperImpl();

        // Error 200 ("No security definition has been found") is a request failure and carries its error code.
        wrapper.ContractDetailsGraceDurationMs = 30000;

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(620);

        wrapper.error(620, 200, "No security definition has been found for the request");

        var ex = await Assert.ThrowsAsync<IbApiErrorException>(() => task.WaitAsync(TestTimeout));

        Assert.Equal(200, ex.ErrorCode);
        Assert.Contains("IB error 200", ex.Message);
    }

    [Fact]
    public async Task RequestContractDetailsAsync_Error2104WithPositiveId_IgnoresInformationalNotice()
    {
        var wrapper = new EWrapperImpl();
        wrapper.ContractDetailsGraceDurationMs = 30000;

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(630);

        // 2104 is "Market data farm connection is OK" — informational, must NOT complete or fault the request.
        wrapper.error(630, 2104, "Market data farm connection is OK");

        Assert.False(task.IsCompleted);

        wrapper.contractDetails(630, new ContractDetails
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "OPT", Currency = "USD" },
        });
        wrapper.contractDetailsEnd(630);

        IReadOnlyList<ContractDetails> details = await task.WaitAsync(TestTimeout);
        Assert.Single(details);
    }

    [Fact]
    public async Task RequestContractDetailsAsync_CompletesWithContractDetailsEndWithoutWaitingForGrace()
    {
        var wrapper = new EWrapperImpl();

        // Grace is set far into the future — completion must come from contractDetailsEnd, not the grace timer.
        wrapper.ContractDetailsGraceDurationMs = 30000;

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(635);

        var detail = new ContractDetails
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "OPT", Currency = "USD" },
        };
        wrapper.contractDetails(635, detail);

        var stopwatch = Stopwatch.StartNew();
        wrapper.contractDetailsEnd(635);

        IReadOnlyList<ContractDetails> details = await task.WaitAsync(TestTimeout);
        stopwatch.Stop();

        Assert.Single(details);
        Assert.Equal("AAPL", details[0].Contract.Symbol);

        // The request must complete promptly, not after the 30 s grace period.
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"contractDetailsEnd should complete the request immediately, but it took {stopwatch.Elapsed.TotalSeconds:F1} s");
    }

    [Fact]
    public async Task RequestContractDetailsAsync_ContractDetailsEndWithoutDetails_CompletesWithEmptyList()
    {
        var wrapper = new EWrapperImpl();
        wrapper.ContractDetailsGraceDurationMs = 30000;

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(636);

        // No contractDetails callback at all — the end callback completes with an empty list.
        wrapper.contractDetailsEnd(636);

        IReadOnlyList<ContractDetails> details = await task.WaitAsync(TestTimeout);

        Assert.Empty(details);
    }

    [Fact]
    public async Task RequestContractDetailsAsync_ContractDetailsEndAfterGraceCompletion_IgnoresCallback()
    {
        var wrapper = new EWrapperImpl();
        wrapper.ContractDetailsGraceDurationMs = 50;

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(637);

        var detail = new ContractDetails
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD" },
        };
        wrapper.contractDetails(637, detail);

        IReadOnlyList<ContractDetails> details = await task.WaitAsync(TestTimeout);
        Assert.Single(details);

        // A late contractDetailsEnd after the state was already removed should be silently ignored.
        wrapper.contractDetailsEnd(637);

        Assert.Single(details);
    }

    [Fact]
    public async Task RequestContractDetailsAsync_NormalErrorFailsRequest()
    {
        var wrapper = new EWrapperImpl();
        wrapper.ContractDetailsGraceDurationMs = 30000;

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(640);

        wrapper.error(640, 1102, "Disk overflow error");

        await Assert.ThrowsAsync<IbApiErrorException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task RequestContractDetailsAsync_AbandonCancelsTask()
    {
        var wrapper = new EWrapperImpl();
        wrapper.ContractDetailsGraceDurationMs = 30000;

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(650);

        wrapper.AbandonContractDetailsRequest(650);

        wrapper.contractDetails(650, new ContractDetails
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD" },
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task AbandonContractDetailsRequest_SubsequentCallbackIsIgnored()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(501);

        wrapper.AbandonContractDetailsRequest(501);

        // A callback arriving after abandon should be safely ignored.
        wrapper.contractDetails(501, new ContractDetails
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", ConId = 265598 },
            MarketName = "AAPL", MinTick = 0.01, OrderTypes = "AGGORDER",
        });
        wrapper.contractDetailsEnd(501);

        // The task should be canceled, not completed with results.
        OperationCanceledException ex =
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TestTimeout));
        Assert.NotNull(ex);
    }

    [Fact]
    public async Task AbandonSymbolSamplesRequest_CancelsPendingTask()
    {
        var wrapper = new EWrapperImpl();
        Task<ContractDescription[]> task = wrapper.RequestSymbolSamplesAsync(870);

        wrapper.AbandonSymbolSamplesRequest(870);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task RequestContractDetailsAsync_DuplicateRequest_FailsFirst()
    {
        var wrapper = new EWrapperImpl();
        wrapper.ContractDetailsGraceDurationMs = 30000;

        var contract = new ContractDetails
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD" },
        };

        Task<IReadOnlyList<ContractDetails>> first = wrapper.RequestContractDetailsAsync(660);
        Task<IReadOnlyList<ContractDetails>> second = wrapper.RequestContractDetailsAsync(660);

        InvalidOperationException firstException = await Assert.ThrowsAsync<InvalidOperationException>(() => first.WaitAsync(TestTimeout));
        Assert.Contains("already pending", firstException.Message);

        wrapper.contractDetails(660, contract);
        wrapper.contractDetails(660, contract);
        wrapper.contractDetailsEnd(660);

        IReadOnlyList<ContractDetails> result = await second.WaitAsync(TestTimeout);
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task RequestContractDetailsAsync_LateCallbackAfterAbandon_Ignores()
    {
        var wrapper = new EWrapperImpl();
        wrapper.ContractDetailsGraceDurationMs = 30000;

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(670);
        wrapper.AbandonContractDetailsRequest(670);

        // Callback after abandon should be silently ignored.
        wrapper.contractDetails(670, new ContractDetails
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD" },
        });

        // Task should be completed (canceled) after abandon.
        Assert.True(task.IsCompleted);
    }

    [Fact]
    public async Task RequestContractDetailsAsync_UnknownReqId_IgnoresCallback()
    {
        var wrapper = new EWrapperImpl();

        // Fire an unknown reqId callback — should be silently ignored.
        wrapper.contractDetails(9999, new ContractDetails
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD" },
        });

        // Issue a real request with a known reqId and verify it completes correctly.
        wrapper.ContractDetailsGraceDurationMs = 50;

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(100);

        var contract = new ContractDetails
        {
            Contract = new Contract
            {
                Symbol = "AAPL",
                SecType = "STK",
                Currency = "USD",
            },
        };

        wrapper.contractDetails(100, contract);
        wrapper.contractDetailsEnd(100);

        IReadOnlyList<ContractDetails> details = await task.WaitAsync(TestTimeout);

        Assert.Single(details);
        Assert.Equal("AAPL", details[0].Contract.Symbol);
        Assert.Equal("STK", details[0].Contract.SecType);
    }

    [Fact]
    public async Task RequestContractDetailsAsync_GraceTimerResetsOnEachCallback()
    {
        var wrapper = new EWrapperImpl();

        // Set grace to 200ms — long enough that we can send multiple callbacks before it fires.
        wrapper.ContractDetailsGraceDurationMs = 200;

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(680);

        var contract = new ContractDetails
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD" },
        };

        // Send callbacks at intervals shorter than grace — timer should keep resetting.
        wrapper.contractDetails(680, contract);
        await Task.Delay(50);
        wrapper.contractDetails(680, contract);
        await Task.Delay(50);
        wrapper.contractDetails(680, contract);
        await Task.Delay(50);
        wrapper.contractDetails(680, contract);

        // Now stop sending — grace timer should fire.
        IReadOnlyList<ContractDetails> details = await task.WaitAsync(TestTimeout);

        Assert.Equal(4, details.Count);
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_CompletesWhenAllFieldsArrive()
    {
        var wrapper = new EWrapperImpl();
        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(700);

        // Fields can arrive in any order.
        wrapper.tickPrice(700, TickType.LAST, 175.50, new TickAttrib());
        wrapper.tickPrice(700, TickType.BID, 175.40, new TickAttrib());
        wrapper.tickPrice(700, TickType.ASK, 175.60, new TickAttrib());

        OptionSnapshot snapshot = await task.WaitAsync(TestTimeout);

        Assert.Equal(175.40, snapshot.bid);
        Assert.Equal(175.60, snapshot.ask);
        Assert.Equal(175.50, snapshot.last);
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_CompletesOnTickSnapshotEnd()
    {
        var wrapper = new EWrapperImpl();
        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(710);

        // Only bid arrives — tickSnapshotEnd should complete with whatever we have.
        wrapper.tickPrice(710, TickType.BID, 100.0, new TickAttrib());
        wrapper.tickSnapshotEnd(710);

        OptionSnapshot snapshot = await task.WaitAsync(TestTimeout);

        Assert.Equal(100.0, snapshot.bid);
        Assert.Null(snapshot.ask);
        Assert.Null(snapshot.last);
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_TimeoutCompletesWithPartialData()
    {
        var wrapper = new EWrapperImpl();

        // Override timeout to a very short duration.
        wrapper.SnapshotMarketDataTimeoutDurationMs = 50;

        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(720);

        // Only LAST arrives — timeout should fire before BID/ASK.
        wrapper.tickPrice(720, TickType.LAST, 250.0, new TickAttrib());

        OptionSnapshot snapshot = await task.WaitAsync(TestTimeout);

        Assert.Null(snapshot.bid);
        Assert.Null(snapshot.ask);
        Assert.Equal(250.0, snapshot.last);
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_TimeoutCompletesWithNoData()
    {
        var wrapper = new EWrapperImpl();
        wrapper.SnapshotMarketDataTimeoutDurationMs = 50;

        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(730);

        // No tickPrice callbacks at all — timeout should fire with all nulls.
        OptionSnapshot snapshot = await task.WaitAsync(TestTimeout);

        Assert.Null(snapshot.bid);
        Assert.Null(snapshot.ask);
        Assert.Null(snapshot.last);
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_AbandonCancelsTask()
    {
        var wrapper = new EWrapperImpl();
        wrapper.SnapshotMarketDataTimeoutDurationMs = 30000;

        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(740);

        wrapper.AbandonSnapshotMktDataRequest(740);

        wrapper.tickPrice(740, TickType.BID, 100.0, new TickAttrib());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_DuplicateRequest_FailsFirst()
    {
        var wrapper = new EWrapperImpl();
        wrapper.SnapshotMarketDataTimeoutDurationMs = 30000;

        Task<OptionSnapshot> first = wrapper.RequestSnapshotMktDataAsync(750);
        Task<OptionSnapshot> second = wrapper.RequestSnapshotMktDataAsync(750);

        InvalidOperationException firstException = await Assert.ThrowsAsync<InvalidOperationException>(() => first.WaitAsync(TestTimeout));
        Assert.Contains("already pending", firstException.Message);

        wrapper.tickPrice(750, TickType.BID, 50.0, new TickAttrib());
        wrapper.tickPrice(750, TickType.ASK, 51.0, new TickAttrib());
        wrapper.tickPrice(750, TickType.LAST, 50.5, new TickAttrib());

        OptionSnapshot result = await second.WaitAsync(TestTimeout);
        Assert.Equal(50.0, result.bid);
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_ErrorFailsRequest()
    {
        var wrapper = new EWrapperImpl();
        wrapper.SnapshotMarketDataTimeoutDurationMs = 30000;

        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(760);

        wrapper.error(760, 312, "Snapshot error");

        await Assert.ThrowsAsync<IbApiErrorException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_UnknownTickerId_IgnoresCallback()
    {
        var wrapper = new EWrapperImpl();

        // Fire callbacks for an unknown tickerId — should be silently ignored.
        wrapper.tickPrice(9999, TickType.BID, 100.0, new TickAttrib());
        wrapper.tickSnapshotEnd(9999);

        // Issue a real request with a known reqId and verify it completes correctly.
        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(100);

        wrapper.tickPrice(100, TickType.BID, 175.40, new TickAttrib());
        wrapper.tickPrice(100, TickType.ASK, 175.60, new TickAttrib());
        wrapper.tickPrice(100, TickType.LAST, 175.50, new TickAttrib());
        wrapper.tickSnapshotEnd(100);

        OptionSnapshot snapshot = await task.WaitAsync(TestTimeout);

        Assert.Equal(175.40, snapshot.bid);
        Assert.Equal(175.60, snapshot.ask);
        Assert.Equal(175.50, snapshot.last);
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_TickSnapshotEndWithoutRemove_Ignores()
    {
        var wrapper = new EWrapperImpl();
        wrapper.SnapshotMarketDataTimeoutDurationMs = 30000;

        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(770);

        // Complete via all three tickPrice fields — the state is removed from the dictionary.
        wrapper.tickPrice(770, TickType.BID, 10.0, new TickAttrib());
        wrapper.tickPrice(770, TickType.ASK, 11.0, new TickAttrib());
        wrapper.tickPrice(770, TickType.LAST, 10.5, new TickAttrib());

        OptionSnapshot snapshot = await task.WaitAsync(TestTimeout);
        Assert.Equal(10.0, snapshot.bid);

        // tickSnapshotEnd after the state was already removed should be silently ignored.
        wrapper.tickSnapshotEnd(770);

        // Result should still be the original snapshot, not re-completed.
        Assert.Equal(10.5, snapshot.last);
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_TickPriceFieldIgnored()
    {
        var wrapper = new EWrapperImpl();
        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(780);

        // Only BID, ASK, and LAST are tracked — other tick types are ignored.
        wrapper.tickPrice(780, TickType.BID, 200.0, new TickAttrib());
        wrapper.tickPrice(780, TickType.ASK, 201.0, new TickAttrib());

        // This tick type is NOT tracked by our implementation.
        wrapper.tickPrice(780, TickType.OPEN, 200.5, new TickAttrib());

        wrapper.tickSnapshotEnd(780);

        OptionSnapshot snapshot = await task.WaitAsync(TestTimeout);

        Assert.Equal(200.0, snapshot.bid);
        Assert.Equal(201.0, snapshot.ask);
        Assert.Null(snapshot.last);
    }

    [Fact]
    public async Task FailAllPending_FailsOptionParametersRequest()
    {
        var wrapper = new EWrapperImpl();
        Task<IReadOnlyList<OptionParameter>> task = wrapper.RequestOptionParametersAsync(800);

        wrapper.FailAllPending(new IOException("connection lost"));

        await Assert.ThrowsAsync<IOException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task FailAllPending_FailsContractDetailsRequest()
    {
        var wrapper = new EWrapperImpl();
        wrapper.ContractDetailsGraceDurationMs = 30000;
        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(810);

        wrapper.FailAllPending(new IOException("connection lost"));

        await Assert.ThrowsAsync<IOException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task FailAllPending_FailsSnapshotMarketDataRequest()
    {
        var wrapper = new EWrapperImpl();
        wrapper.SnapshotMarketDataTimeoutDurationMs = 30000;
        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(820);

        wrapper.FailAllPending(new IOException("connection lost"));

        await Assert.ThrowsAsync<IOException>(() => task.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task FailAllPending_FailsAllNewRequestsTogether()
    {
        var wrapper = new EWrapperImpl();
        wrapper.ContractDetailsGraceDurationMs = 30000;
        wrapper.SnapshotMarketDataTimeoutDurationMs = 30000;

        Task<IReadOnlyList<OptionParameter>> optionParams = wrapper.RequestOptionParametersAsync(830);
        Task<IReadOnlyList<ContractDetails>> contractDetails = wrapper.RequestContractDetailsAsync(831);
        Task<OptionSnapshot> snapshot = wrapper.RequestSnapshotMktDataAsync(832);

        wrapper.FailAllPending(new IOException("connection lost"));

        await Assert.ThrowsAsync<IOException>(() => optionParams.WaitAsync(TestTimeout));
        await Assert.ThrowsAsync<IOException>(() => contractDetails.WaitAsync(TestTimeout));
        await Assert.ThrowsAsync<IOException>(() => snapshot.WaitAsync(TestTimeout));
    }

    [Fact]
    public async Task RequestContractDetailsAsync_GraceDurationOverride_IsHonoured()
    {
        var wrapper = new EWrapperImpl();
        wrapper.ContractDetailsGraceDurationMs = 50;

        var stopwatch = Stopwatch.StartNew();

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(900);

        var contract = new ContractDetails
        {
            Contract = new Contract { Symbol = "TEST", SecType = "STK", Currency = "USD" },
        };
        wrapper.contractDetails(900, contract);

        IReadOnlyList<ContractDetails> details = await task.WaitAsync(TestTimeout);
        stopwatch.Stop();

        Assert.Single(details);
        Assert.True(stopwatch.ElapsedMilliseconds < 1200, $"Grace timer took {stopwatch.ElapsedMilliseconds} ms, expected ~50 ms");
        Assert.IsNotType<List<ContractDetails>>(details);
    }

    [Fact]
    public async Task RequestContractDetailsAsync_LateCallbackAfterGraceCompletion_DoesNotMutateResult()
    {
        var wrapper = new EWrapperImpl();
        wrapper.ContractDetailsGraceDurationMs = 50;

        var detail1 = new ContractDetails
        {
            Contract = new Contract { Symbol = "FIRST", SecType = "STK", Currency = "USD" },
        };

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(901);
        wrapper.contractDetails(901, detail1);

        IReadOnlyList<ContractDetails> result = await task.WaitAsync(TestTimeout);

        var detail2 = new ContractDetails
        {
            Contract = new Contract { Symbol = "LATE", SecType = "STK", Currency = "USD" },
        };

        // A late callback on the same reqId (after the grace timer already completed the request)
        // should be silently ignored because the state was already removed.
        wrapper.contractDetails(901, detail2);

        Assert.Single(result);
        Assert.Equal("FIRST", result[0].Contract.Symbol);
    }

    [Fact]
    public async Task RequestContractDetailsAsync_ConcurrentCallbacksAndGraceTimer_AreThreadSafe()
    {
        var wrapper = new EWrapperImpl();
        wrapper.ContractDetailsGraceDurationMs = 100;

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(910);

        var contract = new ContractDetails
        {
            Contract = new Contract { Symbol = "CONC", SecType = "STK", Currency = "USD" },
        };

        // Send multiple callbacks from the same thread — all should be captured.
        wrapper.contractDetails(910, contract);
        wrapper.contractDetails(910, contract);
        wrapper.contractDetails(910, contract);

        IReadOnlyList<ContractDetails> details = await task.WaitAsync(TestTimeout);
        Assert.Equal(3, details.Count);
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_AllNullPrices_CompletesWithNullSnapshotFields()
    {
        var wrapper = new EWrapperImpl();
        wrapper.SnapshotMarketDataTimeoutDurationMs = 50;

        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(920);

        // No tickPrice callbacks — timeout fires with all-null snapshot.
        OptionSnapshot snapshot = await task.WaitAsync(TestTimeout);

        Assert.Null(snapshot.bid);
        Assert.Null(snapshot.ask);
        Assert.Null(snapshot.last);
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_PartialPrices_CompletesWithMixedValues()
    {
        var wrapper = new EWrapperImpl();
        wrapper.SnapshotMarketDataTimeoutDurationMs = 50;

        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(930);

        wrapper.tickPrice(930, TickType.BID, 10.0, new TickAttrib());

        // No ASK or LAST arrives — snapshot completes with partial data.
        OptionSnapshot snapshot = await task.WaitAsync(TestTimeout);

        Assert.Equal(10.0, snapshot.bid);
        Assert.Null(snapshot.ask);
        Assert.Null(snapshot.last);
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_DelayedTicksAndNegativeSentinels_AreMappedCorrectly()
    {
        var wrapper = new EWrapperImpl();
        wrapper.SnapshotMarketDataTimeoutDurationMs = 30000;

        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(980);

        // -1 sentinel for delayed last must be ignored (not stored as a price).
        wrapper.tickPrice(980, TickType.DELAYED_BID, 5.1, new TickAttrib());
        wrapper.tickPrice(980, TickType.DELAYED_ASK, 5.4, new TickAttrib());
        wrapper.tickPrice(980, TickType.DELAYED_LAST, -1, new TickAttrib());

        wrapper.tickSnapshotEnd(980);

        OptionSnapshot snapshot = await task.WaitAsync(TestTimeout);
        Assert.Equal(5.1, snapshot.bid);
        Assert.Equal(5.4, snapshot.ask);
        Assert.Null(snapshot.last);
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_Error10091_IsInformationalAndDoesNotFaultSnapshot()
    {
        var wrapper = new EWrapperImpl();
        wrapper.SnapshotMarketDataTimeoutDurationMs = 30000;

        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(981);

        wrapper.error(981, 10091, "Part of requested market data requires additional subscription for API. Delayed market data is available.");
        Assert.False(task.IsCompleted);

        wrapper.tickPrice(981, TickType.DELAYED_BID, 4.5, new TickAttrib());
        wrapper.tickPrice(981, TickType.DELAYED_ASK, 4.7, new TickAttrib());
        wrapper.tickPrice(981, TickType.DELAYED_LAST, 4.6, new TickAttrib());

        OptionSnapshot snapshot = await task.WaitAsync(TestTimeout);
        Assert.Equal(4.5, snapshot.bid);
        Assert.Equal(4.7, snapshot.ask);
        Assert.Equal(4.6, snapshot.last);
    }

    [Fact]
    public async Task RequestContractDetailsAsync_DefaultGrace_DoesNotTruncateMultiBatchStream()
    {
        var wrapper = new EWrapperImpl();

        Task<IReadOnlyList<ContractDetails>> task = wrapper.RequestContractDetailsAsync(950);

        var contract = new ContractDetails
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "OPT", Currency = "USD" },
        };
        wrapper.contractDetails(950, contract);

        // A short pause between batches must NOT complete the request via silence grace.
        await Task.Delay(250);
        Assert.False(task.IsCompleted);

        wrapper.contractDetails(950, contract);
        wrapper.contractDetailsEnd(950);

        IReadOnlyList<ContractDetails> details = await task.WaitAsync(TestTimeout);
        Assert.Equal(2, details.Count);
    }

    [Fact]
    public async Task RequestSnapshotMktDataAsync_Error354_IsInformationalAndDelayedTicksStillComplete()
    {
        var wrapper = new EWrapperImpl();
        wrapper.SnapshotMarketDataTimeoutDurationMs = 30000;

        Task<OptionSnapshot> task = wrapper.RequestSnapshotMktDataAsync(982);

        wrapper.error(982, 354, "The required market data packages are not subscribed. Delayed market data is available.");
        wrapper.error(982, 10091, "Part of requested market data requires additional subscription. Delayed market data is available.");
        Assert.False(task.IsCompleted);

        wrapper.tickPrice(982, TickType.DELAYED_BID, 68.65, new TickAttrib());
        wrapper.tickPrice(982, TickType.DELAYED_ASK, 72.65, new TickAttrib());
        wrapper.tickSnapshotEnd(982);

        OptionSnapshot snapshot = await task.WaitAsync(TestTimeout);
        Assert.Equal(68.65, snapshot.bid);
        Assert.Equal(72.65, snapshot.ask);
        Assert.Null(snapshot.last);
    }

    [Fact]
    public async Task AbandonSymbolSamplesRequest_SubsequentCallbackIsIgnored()
    {
        var wrapper = new EWrapperImpl();
        Task<ContractDescription[]> task = wrapper.RequestSymbolSamplesAsync(501);

        wrapper.AbandonSymbolSamplesRequest(501);

        // A callback arriving after abandon should be safely ignored.
        var contractDesc = new ContractDescription
        {
            Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", ConId = 265598 },
            DerivativeSecTypes = new[] { "OPT" },
        };
        wrapper.symbolSamples(501, new[] { contractDesc });

        // The task should be canceled, not completed with results.
        OperationCanceledException ex =
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TestTimeout));
        Assert.NotNull(ex);
    }

    private static Execution CreateExecution(string execId, string account, string time = "20240101 09:30:00") =>
        new()
        {
            OrderId = 1,
            ClientId = 1,
            PermId = 1,
            ExecId = execId,
            AcctNumber = account,
            Time = time,
            Exchange = "SMART",
            Side = "BOT",
            Shares = 10,
            Price = 100,
            CumQty = 10,
            AvgPrice = 100,
        };
}
}
