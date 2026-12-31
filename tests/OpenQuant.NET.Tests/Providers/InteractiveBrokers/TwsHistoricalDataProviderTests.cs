using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;
using Xunit;

namespace OpenQuant.Tests.Providers.InteractiveBrokers
{
    public class TwsHistoricalDataProviderTests
    {
        private static readonly IbConnectionInfo DummyConnection = new() { Host = "localhost", Port = 7496, ClientId = 1 };

        private static readonly List<Candle> SampleCandles = new()
        {
            new Candle { Timestamp = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero), Open = 100m, High = 105m, Low = 99m, Close = 104m, Volume = 1000 },
            new Candle { Timestamp = new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero), Open = 102m, High = 107m, Low = 101m, Close = 106m, Volume = 2000 },
            new Candle { Timestamp = new DateTimeOffset(2024, 1, 3, 0, 0, 0, TimeSpan.Zero), Open = 103m, High = 108m, Low = 102m, Close = 107m, Volume = 1500 },
        };

        [Fact]
        public async Task GetHistoricalCandlesAsync_ReturnsAllCandles()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            var result = await provider.GetHistoricalCandlesAsync("AAPL", DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow);

            Assert.Equal(SampleCandles.Count, result.Count);
            Assert.Equal(SampleCandles[0].Close, result[0].Close);
            Assert.Equal(SampleCandles[^1].Close, result[^1].Close);
        }

        [Fact]
        public async Task GetCandlesAsync_TrimToCount()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            var result = await provider.GetCandlesAsync("AAPL", DateTimeOffset.UtcNow, 2);

            Assert.Equal(2, result.Count);

            // Expect the last two candles in chronological order.
            Assert.Equal(SampleCandles[1].Timestamp, result[0].Timestamp);
            Assert.Equal(SampleCandles[2].Timestamp, result[1].Timestamp);
        }

        [Fact]
        public async Task GetLatestCandleAsync_ReturnsMostRecent()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            var latest = await provider.GetLatestCandleAsync("AAPL");

            Assert.NotNull(latest);
            Assert.Equal(SampleCandles[^1].Close, latest.Close);
        }

        [Fact]
        public void Name_ReturnsInteractiveBrokers()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            Assert.Equal("Interactive Brokers", provider.Name);
        }

        [Fact]
        public async Task GetHistoricalCandlesAsync_ThrowsOnNullSymbol()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await Assert.ThrowsAsync<ArgumentNullException>(async () =>
                await provider.GetHistoricalCandlesAsync(null!, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));
        }

        private sealed class FakeHistoricalBrokersClient : IInteractiveBrokersClient
        {
            private readonly IReadOnlyList<Candle> _candles;

            public FakeHistoricalBrokersClient(IReadOnlyList<Candle>? candles = null)
            {
                _candles = candles?.ToArray() ?? [];
            }

            // Unused methods return empty defaults.
            public Task<AccountSummary> GetAccountSummaryAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
                Task.FromResult(new AccountSummary { AccountId = string.Empty, NetLiquidation = 0m, CashBalance = 0m, BuyingPower = 0m, TotalCashValue = 0m, Currency = string.Empty });

            public Task<IReadOnlyList<PortfolioHolding>> GetHoldingsAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
                Task.FromResult<IReadOnlyList<PortfolioHolding>>([]);

            public Task<IReadOnlyList<OpenOrder>> GetOpenOrdersAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
                Task.FromResult<IReadOnlyList<OpenOrder>>([]);

            public Task<IReadOnlyList<Trade>> GetTradesAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
                Task.FromResult<IReadOnlyList<Trade>>([]);

            public Task<IReadOnlyList<ExecutionFill>> GetExecutionsAsync(IbConnectionInfo connectionInfo, IBApi.ExecutionFilter? executionFilter = null, CancellationToken cancellationToken = default) =>
                Task.FromResult<IReadOnlyList<ExecutionFill>>([]);

            public Task<IReadOnlyList<ExecutionFill>> GetExecutionLotsAsync(IbConnectionInfo connectionInfo, IBApi.ExecutionFilter? executionFilter = null, CancellationToken cancellationToken = default) =>
                Task.FromResult<IReadOnlyList<ExecutionFill>>([]);

            public Task<MarginInfo> GetMarginInfoAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default) =>
                Task.FromResult(new MarginInfo { AccountId = string.Empty, InitialMargin = 0m, MaintenanceMargin = 0m, AvailableFunds = 0m });

            public Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(IbConnectionInfo connectionInfo, Contract contract, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default) =>
                Task.FromResult(_candles);

            public Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(IbConnectionInfo connectionInfo, string symbol, OptionScope? scope, CancellationToken cancellationToken = default) =>
                Task.FromResult<IReadOnlyList<OptionQuote>>([]);
        }
    }
}
