using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;
using OpenQuant.Symbols;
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
        public async Task GetHistoricalCandlesAsync_WithCanonicalSymbol_ReturnsAllCandlesAndCapturesContract()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            var canonicalSymbol = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
            var result = await provider.GetHistoricalCandlesAsync(canonicalSymbol, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow);

            Assert.Equal(SampleCandles.Count, result.Count);
            Assert.Equal(SampleCandles[0].Close, result[0].Close);
            Assert.Equal(SampleCandles[^1].Close, result[^1].Close);
            Assert.NotNull(client.CapturedContract);
            Assert.Equal("AAPL", client.CapturedContract.Symbol);
            Assert.Equal("STK", client.CapturedContract.SecType);
            Assert.Equal("SMART", client.CapturedContract.Exchange);
            Assert.Equal("USD", client.CapturedContract.Currency);
        }

        [Fact]
        public async Task GetHistoricalCandlesAsync_WithCanonicalSymbol_ClassShare_UsesSpaceInSymbol()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            var canonicalSymbol = new CanonicalSymbol("BRK.B", AssetClass.Stock, "USD", "XNYS");
            await provider.GetHistoricalCandlesAsync(canonicalSymbol, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow);

            Assert.NotNull(client.CapturedContract);
            Assert.Equal("BRK B", client.CapturedContract.Symbol);
            Assert.Equal("STK", client.CapturedContract.SecType);
            Assert.Equal("SMART", client.CapturedContract.Exchange);
            Assert.Equal("USD", client.CapturedContract.Currency);
        }

        [Fact]
        public async Task GetCandlesAsync_WithCanonicalSymbol_TrimToCount()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            var canonicalSymbol = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
            var result = await provider.GetCandlesAsync(canonicalSymbol, DateTimeOffset.UtcNow, 2);

            Assert.Equal(2, result.Count);
            Assert.Equal(SampleCandles[1].Timestamp, result[0].Timestamp);
            Assert.Equal(SampleCandles[^1].Timestamp, result[^1].Timestamp);
        }

        [Fact]
        public async Task GetLatestCandleAsync_WithCanonicalSymbol_ReturnsMostRecent()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            var canonicalSymbol = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
            var latest = await provider.GetLatestCandleAsync(canonicalSymbol);

            Assert.NotNull(latest);
            Assert.Equal(SampleCandles[^1].Close, latest.Close);
        }

        [Fact]
        public async Task GetHistoricalCandlesAsync_WithCanonicalSymbol_NullSymbol_ThrowsArgumentNullException()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                provider.GetHistoricalCandlesAsync((CanonicalSymbol)null!, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));
        }

        [Fact]
        public async Task GetCandlesAsync_WithCanonicalSymbol_NullSymbol_ThrowsArgumentNullException()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                provider.GetCandlesAsync((CanonicalSymbol)null!, DateTimeOffset.UtcNow, 10));
        }

        [Fact]
        public async Task GetLatestCandleAsync_WithCanonicalSymbol_NullSymbol_ThrowsArgumentNullException()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                provider.GetLatestCandleAsync((CanonicalSymbol)null!));
        }

        [Fact]
        public async Task GetHistoricalCandlesAsync_WithCustomTranslator_UsesCustomTranslation()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var customTranslator = new FakeCustomSymbolTranslator();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection, customTranslator);

            var canonicalSymbol = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
            await provider.GetHistoricalCandlesAsync(canonicalSymbol, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow);

            Assert.NotNull(client.CapturedContract);
            Assert.Equal("FAKE-IB-SYMBOL", client.CapturedContract.Symbol);
        }

        [Fact]
        public async Task GetCandlesAsync_WithCanonicalSymbol_CountLessThanOne_ThrowsArgumentOutOfRangeException()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            var canonicalSymbol = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                provider.GetCandlesAsync(canonicalSymbol, DateTimeOffset.UtcNow, 0));
        }

        [Fact]
        public void Name_ReturnsInteractiveBrokers()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            Assert.Equal("Interactive Brokers", provider.Name);
        }

        [Fact]
        public async Task GetHistoricalCandlesAsync_WithContractResolver_UsesResolvedContract()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var resolver = new FakeContractResolver(new Contract
            {
                Symbol = "AAPL",
                SecType = "STK",
                Currency = "USD",
                Exchange = "SMART",
                ConId = 12345,
            });
            var provider = new TwsHistoricalDataProvider(client, DummyConnection, contractResolver: resolver);

            var canonicalSymbol = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
            await provider.GetHistoricalCandlesAsync(canonicalSymbol, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow);

            Assert.NotNull(client.CapturedContract);
            Assert.Equal(12345, client.CapturedContract.ConId);
            Assert.Equal("AAPL", client.CapturedContract.Symbol);
        }

        [Fact]
        public async Task GetCandlesAsync_WithContractResolver_UsesResolvedContract()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var resolver = new FakeContractResolver(new Contract
            {
                Symbol = "AAPL",
                SecType = "STK",
                Currency = "USD",
                Exchange = "SMART",
                ConId = 67890,
            });
            var provider = new TwsHistoricalDataProvider(client, DummyConnection, contractResolver: resolver);

            var canonicalSymbol = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
            await provider.GetCandlesAsync(canonicalSymbol, DateTimeOffset.UtcNow, 5);

            Assert.NotNull(client.CapturedContract);
            Assert.Equal(67890, client.CapturedContract.ConId);
        }

        [Fact]
        public async Task GetLatestCandleAsync_WithContractResolver_UsesResolvedContract()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var resolver = new FakeContractResolver(new Contract
            {
                Symbol = "AAPL",
                SecType = "STK",
                Currency = "USD",
                Exchange = "SMART",
                ConId = 11111,
            });
            var provider = new TwsHistoricalDataProvider(client, DummyConnection, contractResolver: resolver);

            var canonicalSymbol = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
            await provider.GetLatestCandleAsync(canonicalSymbol);

            Assert.NotNull(client.CapturedContract);
            Assert.Equal(11111, client.CapturedContract.ConId);
        }

        [Fact]
        public async Task GetHistoricalCandlesAsync_ResolverThrows_ExceptionPropagates()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var resolver = new FailingContractResolver(new SymbolTranslationException("No match", "AAPL"));
            var provider = new TwsHistoricalDataProvider(client, DummyConnection, contractResolver: resolver);

            var canonicalSymbol = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");

            SymbolTranslationException exception = await Assert.ThrowsAsync<SymbolTranslationException>(
                () => provider.GetHistoricalCandlesAsync(canonicalSymbol, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));

            Assert.Equal("AAPL", exception.Symbol);
        }

        [Fact]
        public async Task GetHistoricalCandlesAsync_WithoutResolver_PreservesExistingBehavior()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            var canonicalSymbol = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
            await provider.GetHistoricalCandlesAsync(canonicalSymbol, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow);

            // Without a resolver, the contract comes from the default translator (no ConId).
            Assert.NotNull(client.CapturedContract);
            Assert.Equal(0, client.CapturedContract.ConId);
            Assert.Equal("AAPL", client.CapturedContract.Symbol);
        }

        // Legacy string overload tests
        [Fact]
        public async Task GetHistoricalCandlesAsync_WithStringSymbol_BuildsDefaultContract()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await provider.GetHistoricalCandlesAsync("AAPL", DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow);

            Assert.NotNull(client.CapturedContract);
            Assert.Equal("AAPL", client.CapturedContract.Symbol);
            Assert.Equal("STK", client.CapturedContract.SecType);
            Assert.Equal("SMART", client.CapturedContract.Exchange);
            Assert.Equal("USD", client.CapturedContract.Currency);
        }

        [Fact]
        public async Task GetHistoricalCandlesAsync_WithStringSymbol_ClassShare_PassthroughSymbol()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await provider.GetHistoricalCandlesAsync("BRK.B", DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow);

            Assert.NotNull(client.CapturedContract);

            // The string overload passes the symbol directly to BuildContract, which sets it verbatim.
            Assert.Equal("BRK.B", client.CapturedContract.Symbol);
            Assert.Equal("STK", client.CapturedContract.SecType);
            Assert.Equal("SMART", client.CapturedContract.Exchange);
            Assert.Equal("USD", client.CapturedContract.Currency);
        }

        [Fact]
        public async Task GetCandlesAsync_WithStringSymbol_PassesCorrectContract()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await provider.GetCandlesAsync("MSFT", DateTimeOffset.UtcNow, 10);

            Assert.NotNull(client.CapturedContract);
            Assert.Equal("MSFT", client.CapturedContract.Symbol);
            Assert.Equal("STK", client.CapturedContract.SecType);
            Assert.Equal("SMART", client.CapturedContract.Exchange);
            Assert.Equal("USD", client.CapturedContract.Currency);
        }

        [Fact]
        public async Task GetLatestCandleAsync_WithStringSymbol_PassesCorrectContract()
        {
            var client = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await provider.GetLatestCandleAsync("TSLA");

            Assert.NotNull(client.CapturedContract);
            Assert.Equal("TSLA", client.CapturedContract.Symbol);
            Assert.Equal("STK", client.CapturedContract.SecType);
            Assert.Equal("SMART", client.CapturedContract.Exchange);
            Assert.Equal("USD", client.CapturedContract.Currency);
        }

        [Fact]
        public async Task GetHistoricalCandlesAsync_StringAndCanonicalOverloads_ProduceIdenticalContractForSameSymbol()
        {
            var client1 = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client1, DummyConnection);

            var symbol = "AAPL";
            await provider.GetHistoricalCandlesAsync(symbol, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow);
            var stringContract = client1.CapturedContract!;

            var client2 = new FakeHistoricalBrokersClient(SampleCandles);
            provider = new TwsHistoricalDataProvider(client2, DummyConnection);

            var canonicalSymbol = new CanonicalSymbol(symbol, AssetClass.Stock, "USD", "XNYS");
            await provider.GetHistoricalCandlesAsync(canonicalSymbol, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow);
            var canonicalContract = client2.CapturedContract!;

            Assert.Equal(stringContract.Symbol, canonicalContract.Symbol);
            Assert.Equal(stringContract.SecType, canonicalContract.SecType);
            Assert.Equal(stringContract.Exchange, canonicalContract.Exchange);
            Assert.Equal(stringContract.Currency, canonicalContract.Currency);
        }

        [Fact]
        public async Task GetHistoricalCandlesAsync_StringAndCanonicalOverloads_DifferForClassShare()
        {
            var client1 = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client1, DummyConnection);

            var symbol = "BRK.B";
            await provider.GetHistoricalCandlesAsync(symbol, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow);
            var stringContract = client1.CapturedContract!;

            var client2 = new FakeHistoricalBrokersClient(SampleCandles);
            provider = new TwsHistoricalDataProvider(client2, DummyConnection);

            var canonicalSymbol = new CanonicalSymbol(symbol, AssetClass.Stock, "USD", "XNYS");
            await provider.GetHistoricalCandlesAsync(canonicalSymbol, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow);
            var canonicalContract = client2.CapturedContract!;

            // String overload passes "BRK.B" directly; canonical translates to "BRK B".
            Assert.Equal("BRK.B", stringContract.Symbol);
            Assert.Equal("BRK B", canonicalContract.Symbol);
            Assert.NotEqual(stringContract.Symbol, canonicalContract.Symbol);
        }

        [Fact]
        public async Task GetHistoricalCandlesAsync_StringSymbol_NullSymbol_ThrowsArgumentNullException()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                provider.GetHistoricalCandlesAsync((string?)null!, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));
        }

        [Fact]
        public async Task GetHistoricalCandlesAsync_StringSymbol_EmptySymbol_ThrowsArgumentException()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                provider.GetHistoricalCandlesAsync(string.Empty, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));
        }

        [Fact]
        public async Task GetHistoricalCandlesAsync_StringSymbol_WhitespaceSymbol_ThrowsArgumentException()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                provider.GetHistoricalCandlesAsync("   ", DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));
        }

        [Fact]
        public async Task GetCandlesAsync_StringSymbol_NullSymbol_ThrowsArgumentNullException()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                provider.GetCandlesAsync((string?)null!, DateTimeOffset.UtcNow, 10));
        }

        [Fact]
        public async Task GetCandlesAsync_StringSymbol_EmptySymbol_ThrowsArgumentException()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                provider.GetCandlesAsync(string.Empty, DateTimeOffset.UtcNow, 10));
        }

        [Fact]
        public async Task GetCandlesAsync_StringSymbol_CountLessThanOne_ThrowsArgumentOutOfRangeException()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                provider.GetCandlesAsync("AAPL", DateTimeOffset.UtcNow, 0));
        }

        [Fact]
        public async Task GetLatestCandleAsync_StringSymbol_NullSymbol_ThrowsArgumentNullException()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                provider.GetLatestCandleAsync((string?)null!));
        }

        [Fact]
        public async Task GetLatestCandleAsync_StringSymbol_EmptySymbol_ThrowsArgumentException()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                provider.GetLatestCandleAsync(string.Empty));
        }

        [Fact]
        public async Task GetLatestCandleAsync_StringSymbol_WhitespaceSymbol_ThrowsArgumentException()
        {
            var client = new FakeHistoricalBrokersClient();
            var provider = new TwsHistoricalDataProvider(client, DummyConnection);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                provider.GetLatestCandleAsync("  \t  "));
        }

        [Fact]
        public async Task GetCandlesAsync_StringAndCanonicalOverloads_ProduceIdenticalContractForSameSymbol()
        {
            var client1 = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client1, DummyConnection);

            var symbol = "MSFT";
            await provider.GetCandlesAsync(symbol, DateTimeOffset.UtcNow, 10);
            var stringContract = client1.CapturedContract!;

            var client2 = new FakeHistoricalBrokersClient(SampleCandles);
            provider = new TwsHistoricalDataProvider(client2, DummyConnection);

            var canonicalSymbol = new CanonicalSymbol(symbol, AssetClass.Stock, "USD", "XNYS");
            await provider.GetCandlesAsync(canonicalSymbol, DateTimeOffset.UtcNow, 5);
            var canonicalContract = client2.CapturedContract!;

            Assert.Equal(stringContract.Symbol, canonicalContract.Symbol);
            Assert.Equal(stringContract.SecType, canonicalContract.SecType);
            Assert.Equal(stringContract.Exchange, canonicalContract.Exchange);
            Assert.Equal(stringContract.Currency, canonicalContract.Currency);
        }

        [Fact]
        public async Task GetLatestCandleAsync_StringAndCanonicalOverloads_ProduceIdenticalContractForSameSymbol()
        {
            var client1 = new FakeHistoricalBrokersClient(SampleCandles);
            var provider = new TwsHistoricalDataProvider(client1, DummyConnection);

            var symbol = "GOOGL";
            await provider.GetLatestCandleAsync(symbol);
            var stringContract = client1.CapturedContract!;

            var client2 = new FakeHistoricalBrokersClient(SampleCandles);
            provider = new TwsHistoricalDataProvider(client2, DummyConnection);

            var canonicalSymbol = new CanonicalSymbol(symbol, AssetClass.Stock, "USD", "XNYS");
            await provider.GetLatestCandleAsync(canonicalSymbol);
            var canonicalContract = client2.CapturedContract!;

            Assert.Equal(stringContract.Symbol, canonicalContract.Symbol);
            Assert.Equal(stringContract.SecType, canonicalContract.SecType);
            Assert.Equal(stringContract.Exchange, canonicalContract.Exchange);
            Assert.Equal(stringContract.Currency, canonicalContract.Currency);
        }

        private sealed class FakeHistoricalBrokersClient : IInteractiveBrokersClient
        {
            private readonly IReadOnlyList<Candle> _candles;

            public FakeHistoricalBrokersClient(IReadOnlyList<Candle>? candles = null)
            {
                _candles = candles?.ToArray() ?? [];
            }

            public Contract? CapturedContract { get; private set; }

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

            public Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(IbConnectionInfo connectionInfo, Contract contract, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
            {
                CapturedContract = contract;
                return Task.FromResult(_candles);
            }

            public Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(IbConnectionInfo connectionInfo, string symbol, OptionScope? scope, CancellationToken cancellationToken = default) =>
                Task.FromResult<IReadOnlyList<OptionQuote>>([]);
        }

        /// <summary>
        /// A fake <see cref="ISymbolTranslator"/> that returns a fixed IB symbol for testing.
        /// </summary>
        private sealed class FakeCustomSymbolTranslator : ISymbolTranslator
        {
            public CanonicalSymbol FromIbContract(IBApi.Contract contract) =>
                DefaultSymbolTranslator.Instance.FromIbContract(contract);

            public CanonicalSymbol FromYahooSymbol(string symbol) =>
                DefaultSymbolTranslator.Instance.FromYahooSymbol(symbol);

            public IBApi.Contract ToIbContract(CanonicalSymbol symbol) =>
                new Contract { Symbol = "FAKE-IB-SYMBOL", SecType = "STK", Exchange = "SMART", Currency = "USD" };

            public string ToYahooSymbol(CanonicalSymbol symbol) =>
                DefaultSymbolTranslator.Instance.ToYahooSymbol(symbol);
        }

        /// <summary>
        /// A fake <see cref="IIbContractResolver"/> that returns a fixed contract.
        /// </summary>
        private sealed class FakeContractResolver : IIbContractResolver
        {
            private readonly Contract _contract;

            public FakeContractResolver(Contract contract)
            {
                _contract = contract;
            }

            public Task<Contract> ResolveContractAsync(IbConnectionInfo connectionInfo, Contract candidate, CancellationToken cancellationToken = default) =>
                Task.FromResult(_contract);
        }

        /// <summary>
        /// A fake <see cref="IIbContractResolver"/> that always throws.
        /// </summary>
        private sealed class FailingContractResolver : IIbContractResolver
        {
            private readonly Exception _exception;

            public FailingContractResolver(Exception exception)
            {
                _exception = exception;
            }

            public Task<Contract> ResolveContractAsync(IbConnectionInfo connectionInfo, Contract candidate, CancellationToken cancellationToken = default) =>
                throw _exception;
        }
    }
}
