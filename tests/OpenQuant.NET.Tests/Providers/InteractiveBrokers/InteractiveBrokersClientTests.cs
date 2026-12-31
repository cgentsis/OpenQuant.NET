using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Infrastructure;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;
using OpenQuant.Symbols;

using Xunit;

#pragma warning disable SA1505 // Opening brace should not be followed by a blank line
namespace OpenQuant.Tests.Providers.InteractiveBrokers
{
[Collection("RetryDelaySeam")]
public class InteractiveBrokersClientTests
{
    private static readonly IbConnectionInfo DummyConnection = new() { Host = "127.0.0.1", Port = 7496, ClientId = 1 };

    private static readonly DateTime PinnedNow = new(2025, 12, 30, 0, 0, 0, DateTimeKind.Utc);

    private static readonly OptionParameter SingleParameter =
        new("SMART", 500, "AAPL", "100", Array.Empty<string>(), Array.Empty<string>());

    [Fact]
    public async Task Dispose_ThenQuery_ThrowsObjectDisposedException()
    {
        var client = new InteractiveBrokersClient();
        client.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.GetHoldingsAsync(DummyConnection));
    }

    [Fact]
    public void Dispose_IsIdempotent()
    {
        var client = new InteractiveBrokersClient();

        Exception? exception = Record.Exception(() =>
        {
            client.Dispose();
            client.Dispose();
        });

        Assert.Null(exception);
    }

    // FindUniqueMatch unit tests (accessed via internal static)
    [Fact]
    public void FindUniqueMatch_ExactMatch_WinsOverSmartAndCandidate()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 265598 } },
            new() { Contract = new Contract { Symbol = "AAPLX", SecType = "STK", Currency = "USD", Exchange = "ARCA", ConId = 265599 } },
        };

        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD");

        Assert.NotNull(match);
        Assert.Equal(265598, match.ConId);
    }

    [Fact]
    public void FindUniqueMatch_NoExactMatch_SmartFallbackWinsOverCandidate()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPLX", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 265598 } },
            new() { Contract = new Contract { Symbol = "AAPLX", SecType = "STK", Currency = "USD", Exchange = "ARCA", ConId = 265599 } },
        };

        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD");

        Assert.NotNull(match);
        Assert.Equal(265598, match.ConId);
    }

    [Fact]
    public void FindUniqueMatch_MismatchedSecTypeOrCurrency_OrConIdZero_AreIgnored()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 265598 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "EUR", Exchange = "SMART", ConId = 265599 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 0 } },
        };

        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD");

        Assert.Null(match);
    }

    [Fact]
    public void FindUniqueMatch_AmbiguousExactMatches_ThrowsSymbolTranslationException()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 265598 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "ARCA", ConId = 265599 } },
        };

        var ex = Assert.Throws<SymbolTranslationException>(() =>
            InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD"));

        Assert.Contains("265598", ex.Message);
        Assert.Contains("265599", ex.Message);
    }

    [Fact]
    public void FindUniqueMatch_AmbiguousSmartMatches_ThrowsSymbolTranslationException()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPLX", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 265598 } },
            new() { Contract = new Contract { Symbol = "AAPLX", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 265599 } },
        };

        var ex = Assert.Throws<SymbolTranslationException>(() =>
            InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD"));

        Assert.Contains("SMART", ex.Message);
        Assert.Contains("265598", ex.Message);
        Assert.Contains("265599", ex.Message);
    }

    [Fact]
    public void FindUniqueMatch_DuplicateConId_DoesNotTriggerAmbiguity()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 265598 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 265598 } },
        };

        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD");

        Assert.NotNull(match);
        Assert.Equal(265598, match.ConId);
    }

    [Fact]
    public async Task Connect_ToClosedPort_ThrowsException()
    {
        int port = FindClosedPort();
        using var client = new InteractiveBrokersClient(TimeSpan.FromSeconds(2));
        var connection = new IbConnectionInfo { Host = "127.0.0.1", Port = port, ClientId = 1 };

        Exception exception =
            await Assert.ThrowsAnyAsync<Exception>(
                () => client.GetOpenOrdersAsync(connection));

        // The error message may come from the socket (InvalidOperationException) or from
        // the bounded timeout (TimeoutException). Both are acceptable for a closed port.
        Assert.NotNull(exception.Message);
    }

    [Fact]
    public async Task EnsureConnectedAsync_HonorsTimeout()
    {
        // Verify that EnsureConnectedAsync does NOT hang indefinitely when the server never
        // responds. Use a port with no listener and a short timeout to confirm bounded behavior.
        int port = FindClosedPort();
        using var client = new InteractiveBrokersClient(TimeSpan.FromMilliseconds(500));
        var connection = new IbConnectionInfo { Host = "127.0.0.1", Port = port, ClientId = 1 };

        var sw = System.Diagnostics.Stopwatch.StartNew();

        // The error may come from the socket (InvalidOperationException) or from
        // the bounded timeout (TimeoutException). Both are acceptable for a closed port.
        await Assert.ThrowsAnyAsync<Exception>(() => client.EnsureConnectedAsync(connection, CancellationToken.None));
        sw.Stop();

        // Must complete within ~5s (500ms timeout + overhead for TCP failure on closed port).
        Assert.True(
            sw.Elapsed < TimeSpan.FromSeconds(5),
            $"Connection attempt hung for {sw.Elapsed.TotalMilliseconds}ms instead of respecting the timeout");
    }

    [Fact]
    public async Task GetOptionPricesAsync_ScopeFiltersByDTEStrikeAndRight_ReturnsMatchingQuotes()
    {
        var details = new[]
        {
            CreateDetails(1001, 100, "C", "20260102"), // DTE 3, in scope.
            CreateDetails(1002, 105, "C", "20260102"), // DTE 3, in scope.
            CreateDetails(1003, 110, "C", "20260102"), // DTE 3, in scope (MaxStrike is inclusive).
            CreateDetails(1004, 90, "C", "20260102"),  // DTE 3, out of scope (strike below MinStrike).
            CreateDetails(1005, 100, "P", "20260102"), // DTE 3, out of scope (put, scope is calls only).
            CreateDetails(1006, 100, "C", "20260130"), // DTE 31, out of scope (beyond the DTE window).
        };

        var snapshots = new Dictionary<int, OptionSnapshot>
        {
            [1001] = new OptionSnapshot(1.0, 1.2, 1.1),
            [1002] = new OptionSnapshot(2.0, 2.2, 2.1),
            [1003] = new OptionSnapshot(3.0, 3.2, 3.1),
        };

        using var client = CreateFakeClient(details, conId => Task.FromResult(snapshots[conId]));
        client.Now = () => PinnedNow;

        var scope = new OptionScope
        {
            MinExpiryDays = 3,
            MaxExpiryDays = 3,
            MinStrike = 100,
            MaxStrike = 110,
            Right = OptionRights.Calls,
        };

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", scope);

        Assert.Equal(3, quotes.Count);
        Assert.Equal(3, client.SnapshotRequestCount);

        var byContractId = quotes.ToDictionary(q => q.ContractId);

        var first = byContractId["1001"];
        Assert.Equal("AAPL", first.Symbol);
        Assert.Equal(100.0, first.Strike);
        Assert.Equal(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), first.Expiry);
        Assert.Equal(OptionRight.Call, first.Right);
        Assert.Equal(1.0, first.Bid);
        Assert.Equal(1.2, first.Ask);
        Assert.Equal(1.1, first.Last);

        Assert.Equal(2.0, byContractId["1002"].Bid);
        Assert.Equal(2.2, byContractId["1002"].Ask);
        Assert.Equal(3.0, byContractId["1003"].Bid);
        Assert.Equal(3.2, byContractId["1003"].Ask);
    }

    [Fact]
    public async Task GetOptionPricesAsync_ScopeFiltersBeforeSnapshot_OnlyInScopeContractsAreRequested()
    {
        var details = new[]
        {
            CreateDetails(2001, 100, "C", "20260102"), // DTE 3, in scope.
            CreateDetails(2002, 105, "P", "20260102"), // DTE 3, in scope.
            CreateDetails(2003, 100, "C", "20260109"), // DTE 10, out of scope.
            CreateDetails(2004, 110, "P", "20260129"), // DTE 30, out of scope.
        };

        using var client = CreateFakeClient(details);
        client.Now = () => PinnedNow;

        var scope = new OptionScope { MinExpiryDays = 3, MaxExpiryDays = 3 };

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", scope);

        Assert.Equal(2, quotes.Count);
        Assert.Equal(2, client.SnapshotRequestCount);
        Assert.Equal(1, client.ContractDetailsRequestCount);
        Assert.Equal(1, client.ParametersRequestCount);
    }

    [Fact]
    public async Task GetOptionPricesAsync_NoOptionParameters_ReturnsEmptyWithoutDetailsOrSnapshots()
    {
        using var client = new FakeIbClient(
            (_, _) => Task.FromResult<IReadOnlyList<OptionParameter>>(Array.Empty<OptionParameter>()),
            (_, _) => throw new InvalidOperationException("contract details must not be requested"),
            (_, _, _) => throw new InvalidOperationException("snapshot must not be requested"));

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", null);

        Assert.Empty(quotes);
        Assert.Equal(1, client.ParametersRequestCount);
        Assert.Equal(0, client.ContractDetailsRequestCount);
        Assert.Equal(0, client.SnapshotRequestCount);
    }

    [Fact]
    public async Task GetOptionPricesAsync_SingleSnapshotFailure_SkipsOnlyThatContract()
    {
        var details = new[]
        {
            CreateDetails(3001, 100, "C", "20260102"),
            CreateDetails(3002, 105, "C", "20260102"),
            CreateDetails(3003, 110, "C", "20260102"),
        };

        using var client = CreateFakeClient(details, conId =>
        {
            if (conId == 3002)
            {
                throw new InvalidOperationException("snapshot unavailable");
            }

            return Task.FromResult(new OptionSnapshot(1.0, 1.2, 1.1));
        });
        client.Now = () => PinnedNow;

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", null);

        Assert.Equal(2, quotes.Count);
        Assert.Equal(3, client.SnapshotRequestCount);

        var contractIds = quotes.Select(q => q.ContractId).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "3001", "3003" }, contractIds);
    }

    [Fact]
    public async Task GetOptionPricesAsync_TransientParametersFailure_RetriesWithExponentialBackoff()
    {
        int attempt = 0;
        var details = new[] { CreateDetails(4001, 100, "C", "20260102") };

        using var client = new FakeIbClient(
            (_, _) =>
            {
                attempt++;
                if (attempt < 3)
                {
                    throw new TimeoutException("transient failure");
                }

                return Task.FromResult<IReadOnlyList<OptionParameter>>(new[] { SingleParameter });
            },
            (_, _) => Task.FromResult<IReadOnlyList<ContractDetails>>(details),
            (_, _, _) => Task.FromResult(new OptionSnapshot(1.0, 1.2, 1.1)));
        client.Now = () => PinnedNow;

        var delays = CaptureDelays();
        try
        {
            IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", null);

            Assert.Single(quotes);
            Assert.Equal(3, attempt);

            // Default RetryOptions: BaseDelay=250ms, BackoffMultiplier=2.0 →
            // delay after attempt 0 is 250ms, after attempt 1 is 500ms.
            Assert.Equal(new[] { TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500) }, delays);
        }
        finally
        {
            Retry.DelayFunc = (delay, ct) => Task.Delay(delay, ct);
        }
    }

    [Fact]
    public async Task GetOptionPricesAsync_CancellationRequested_OperationCanceledExceptionPropagates()
    {
        using var cts = new CancellationTokenSource();
        using var client = new FakeIbClient(
            (_, ct) =>
            {
                var tcs = new TaskCompletionSource<IReadOnlyList<OptionParameter>>();
                ct.Register(() => tcs.TrySetCanceled());
                return tcs.Task;
            },
            (_, _) => Task.FromResult<IReadOnlyList<ContractDetails>>(Array.Empty<ContractDetails>()),
            (_, _, _) => Task.FromResult(new OptionSnapshot(1.0, 1.2, 1.1)));

        Task<IReadOnlyList<OptionQuote>> task = client.GetOptionPricesAsync(DummyConnection, "AAPL", null, cts.Token);
        await cts.CancelAsync();

        // TaskCanceledException (an OperationCanceledException) must propagate as-is,
        // not be swallowed or retried by the transient-failure wrapper.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task GetOptionPricesAsync_MaxConcurrentSnapshots_LimitsInFlightRequests()
    {
        var details = new[]
        {
            CreateDetails(5001, 100, "C", "20260102"),
            CreateDetails(5002, 105, "C", "20260102"),
            CreateDetails(5003, 110, "C", "20260102"),
            CreateDetails(5004, 115, "C", "20260102"),
        };

        var gate = new object();
        int inFlight = 0;
        int maxInFlight = 0;

        using var client = CreateFakeClient(details, _ =>
        {
            lock (gate)
            {
                inFlight++;
                if (inFlight > maxInFlight)
                {
                    maxInFlight = inFlight;
                }
            }

            return Task.Delay(20).ContinueWith(
                _ =>
                {
                    lock (gate)
                    {
                        inFlight--;
                    }

                    return new OptionSnapshot(1.0, 1.2, 1.1);
                });
        });
        client.Now = () => PinnedNow;
        client.MaxConcurrentSnapshots = 1;

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", null);

        Assert.Equal(4, quotes.Count);
        Assert.Equal(1, maxInFlight);
    }

    [Fact]
    public async Task GetOptionPricesAsync_ShuffledContracts_ReturnsSortedResults()
    {
        // Contracts returned in shuffled order (different expiries, strikes, rights).
        var details = new[]
        {
            CreateDetails(6003, 110, "C", "20260115"),  // later expiry
            CreateDetails(6001, 100, "P", "20260102"),  // first expiry, put
            CreateDetails(6002, 100, "C", "20260102"),  // first expiry, call
            CreateDetails(6004, 105, "C", "20260102"),  // first expiry, higher strike
        };

        using var client = CreateFakeClient(details);
        client.Now = () => PinnedNow;

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", null);

        Assert.Equal(4, quotes.Count);

        // Expected order: 2026-01-02/100/C, 2026-01-02/100/P, 2026-01-02/105/C, 2026-01-15/110/C
        Assert.Equal("6002", quotes[0].ContractId);
        Assert.Equal(100.0, quotes[0].Strike);
        Assert.Equal(OptionRight.Call, quotes[0].Right);

        Assert.Equal("6001", quotes[1].ContractId);
        Assert.Equal(100.0, quotes[1].Strike);
        Assert.Equal(OptionRight.Put, quotes[1].Right);

        Assert.Equal("6004", quotes[2].ContractId);
        Assert.Equal(105.0, quotes[2].Strike);
        Assert.Equal(OptionRight.Call, quotes[2].Right);

        Assert.Equal("6003", quotes[3].ContractId);
        Assert.Equal(110.0, quotes[3].Strike);
        Assert.Equal(OptionRight.Call, quotes[3].Right);
    }

    [Fact]
    public async Task GetOptionPricesAsync_UnparseableExpiry_SkippedWithNullScope()
    {
        var details = new[]
        {
            CreateDetails(7001, 100, "C", "20260102"),  // valid expiry
            CreateDetails(7002, 105, "C", "INVALID"),   // unparseable expiry
            CreateDetails(7003, 110, "C", string.Empty),           // empty expiry
        };

        using var client = CreateFakeClient(details);
        client.Now = () => PinnedNow;

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", null);

        // Only the valid expiry should pass through.
        Assert.Single(quotes);
        Assert.Equal("7001", quotes[0].ContractId);
    }

    [Fact]
    public async Task GetOptionPricesAsync_InvalidRight_SkippedWithNullScope()
    {
        var details = new[]
        {
            CreateDetails(8001, 100, "C", "20260102"),  // valid call
            CreateDetails(8002, 105, "W", "20260102"),  // unknown right
            CreateDetails(8003, 110, string.Empty, "20260102"),    // empty right
            CreateDetails(8004, 115, "P", "20260102"),  // valid put
        };

        using var client = CreateFakeClient(details);
        client.Now = () => PinnedNow;

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", null);

        // Only valid C/P rights should pass through.
        Assert.Equal(2, quotes.Count);
        Assert.Equal("8001", quotes[0].ContractId);
        Assert.Equal("8004", quotes[1].ContractId);
    }

    [Fact]
    public async Task GetOptionPricesAsync_NullRight_SkippedWithNullScope()
    {
        var details = new[]
        {
            CreateDetails(9001, 100, "C", "20260102"),  // valid call
            CreateDetails(9002, 105, null, "20260102"),  // null right
        };

        using var client = CreateFakeClient(details);
        client.Now = () => PinnedNow;

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", null);

        // Null right must be skipped, not throw.
        Assert.Single(quotes);
        Assert.Equal("9001", quotes[0].ContractId);
    }

    [Fact]
    public async Task GetOptionPricesAsync_AllNullPrices_FiltersOutContract()
    {
        var details = new[]
        {
            CreateDetails(10001, 100, "C", "20260102"),
        };

        using var client = CreateFakeClient(details, _ => Task.FromResult(new OptionSnapshot(null, null, null)));
        client.Now = () => PinnedNow;

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", null);

        // All-null prices should be filtered out.
        Assert.Empty(quotes);
    }

    [Fact]
    public async Task GetOptionPricesAsync_PartialNullPrices_KeepsContract()
    {
        var details = new[]
        {
            CreateDetails(10002, 100, "C", "20260102"),
        };

        using var client = CreateFakeClient(details, _ => Task.FromResult(new OptionSnapshot(1.5, null, 1.25)));
        client.Now = () => PinnedNow;

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", null);

        // At least one non-null price keeps the contract.
        Assert.Single(quotes);
        Assert.Equal("10002", quotes[0].ContractId);
        Assert.Equal(1.5, quotes[0].Bid);
        Assert.Null(quotes[0].Ask);
        Assert.Equal(1.25, quotes[0].Last);
    }

    [Fact]
    public async Task GetOptionPricesAsync_MixedNullAndValid_OnlyReturnsValid()
    {
        var details = new[]
        {
            CreateDetails(10003, 100, "C", "20260102"),
            CreateDetails(10004, 105, "P", "20260102"),
            CreateDetails(10005, 110, "C", "20260102"),
        };

        using var client = CreateFakeClient(
            details,
            reqId =>
            {
                var snapshot = reqId switch
                {
                    10003 => new OptionSnapshot(1.5, 1.6, 1.55),  // valid (contract 10003)
                    10004 => new OptionSnapshot(null, null, null),  // all null (contract 10004)
                    10005 => new OptionSnapshot(2.0, 2.1, 2.05),  // valid (contract 10005)
                    _ => throw new InvalidOperationException(),
                };
                return Task.FromResult(snapshot);
            });
        client.Now = () => PinnedNow;

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", null);

        // The all-null contract (10004) should be filtered out.
        Assert.Equal(2, quotes.Count);
        Assert.Equal("10003", quotes[0].ContractId);
        Assert.Equal("10005", quotes[1].ContractId);
    }

    [Fact]
    public async Task GetOptionPricesAsync_ContractDetailsFailure_SkipsAllAndReturnsEmpty()
    {
        var parameters = new[]
        {
            new OptionParameter("SMART", 500, "AAPL", "100", Array.Empty<string>(), Array.Empty<string>()),
            new OptionParameter("SMART", 500, "AAPL", "200", Array.Empty<string>(), Array.Empty<string>()),
        };

        using var client = new FakeIbClientWithFailingDetails(
            (_, _) => Task.FromResult<IReadOnlyList<OptionParameter>>(parameters),
            (_, contract, _) => throw new InvalidOperationException("details failed"));
        client.Now = () => PinnedNow;

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", null);

        Assert.Empty(quotes);
    }

    [Fact]
    public async Task GetOptionPricesAsync_Error200OnParameters_ReturnsEmptyWithoutRetry()
    {
        using var client = new FakeIbClient(
            (_, _) => Task.FromException<IReadOnlyList<OptionParameter>>(new IbApiErrorException(200, "No security definition has been found for the request")),
            (_, _) => Task.FromResult<IReadOnlyList<ContractDetails>>(Array.Empty<ContractDetails>()),
            (_, _, _) => Task.FromResult(new OptionSnapshot(1.0, 1.2, 1.1)));
        client.Now = () => PinnedNow;

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "UNKNOWN", null);

        Assert.Empty(quotes);
        Assert.Equal(1, client.ParametersRequestCount);
        Assert.Equal(0, client.ContractDetailsRequestCount);
    }

    [Fact]
    public async Task GetOptionPricesAsync_CurrencyWildcard_RequestsWithoutCurrencyFilterAndIncludesEurContracts()
    {
        var parameters = new[]
        {
            new OptionParameter("XETRA", 500, "SAP", "100", Array.Empty<string>(), Array.Empty<string>()),
        };
        var details = new[]
        {
            CreateDetails(70001, 150, "C", "20260116"),
        };

        var requestedCurrencies = new List<string?>();

        using var client = new FakeIbClient(
            (_, _) => Task.FromResult<IReadOnlyList<OptionParameter>>(parameters),
            (contract, _) =>
            {
                requestedCurrencies.Add(contract.Currency);
                details[0].Contract.Currency = "EUR";
                return Task.FromResult<IReadOnlyList<ContractDetails>>(details);
            },
            (_, _, _) => Task.FromResult(new OptionSnapshot(3.1, 3.3, 3.2)));
        client.Now = () => PinnedNow;

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(DummyConnection, "SAP", null);

        Assert.Single(requestedCurrencies);
        Assert.True(string.IsNullOrEmpty(requestedCurrencies[0]), "Partial contract must not hardcode Currency.");
        Assert.Single(quotes);
        Assert.Equal("70001", quotes[0].ContractId);
    }

    [Fact]
    public async Task GetOptionPricesAsync_PerExpiryEnumeration_RequestsOnlyMatchingExpiriesOnSmart()
    {
        var parameters = new[]
        {
            new OptionParameter("CBOE", 500, "AAPL", "100", new[] { "20260102" }, Array.Empty<string>()),
            new OptionParameter("SMART", 500, "AAPL", "100", new[] { "20260102", "20260109", "20260213" }, Array.Empty<string>()),
        };
        var requestedExpiries = new List<string?>();
        var requestedExchanges = new List<string>();

        using var client = new FakeIbClient(
            (_, _) => Task.FromResult<IReadOnlyList<OptionParameter>>(parameters),
            (contract, _) =>
            {
                requestedExpiries.Add(contract.LastTradeDateOrContractMonth);
                requestedExchanges.Add(contract.Exchange);

                // Return only details matching the requested expiry (real TWS behaviour).
                return Task.FromResult<IReadOnlyList<ContractDetails>>(
                    new[] { CreateDetails(9001, 100, "C", "20260102") }
                        .Where(d => contract.LastTradeDateOrContractMonth is null
                            || d.Contract.LastTradeDateOrContractMonth == contract.LastTradeDateOrContractMonth)
                        .ToArray());
            },
            (_, _, _) => Task.FromResult(new OptionSnapshot(1.0, 1.2, 1.1)));
        client.Now = () => PinnedNow;

        // DTE 3 to 10 days from 2025-12-30 → 2026-01-02 (DTE 3) and 2026-01-09 (DTE 10), excludes 2026-02-13.
        var scope = new OptionScope { MinExpiryDays = 3, MaxExpiryDays = 10 };

        var quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", scope);

        Assert.Single(quotes);
        Assert.Equal(new[] { "20260102", "20260109" }, requestedExpiries.OrderBy(x => x).ToArray());
        Assert.All(requestedExchanges, ex => Assert.Equal("SMART", ex));
    }

    [Fact]
    public async Task GetOptionPricesAsync_ImpossibleDte_PreFiltersExpiriesBeforeDetailsRequests()
    {
        var parameters = new[]
        {
            new OptionParameter("SMART", 500, "AAPL", "100", new[] { "20260102", "20260109" }, Array.Empty<string>()),
        };

        using var client = new FakeIbClient(
            (_, _) => Task.FromResult<IReadOnlyList<OptionParameter>>(parameters),
            (_, _) => throw new InvalidOperationException("No details request should be issued for an impossible DTE window"),
            (_, _, _) => throw new InvalidOperationException("No snapshot expected"));
        client.Now = () => PinnedNow;

        var quotes = await client.GetOptionPricesAsync(DummyConnection, "AAPL", new OptionScope { MinExpiryDays = 10000, MaxExpiryDays = 10000 });

        Assert.Empty(quotes);
        Assert.Equal(1, client.ParametersRequestCount);
        Assert.Equal(0, client.ContractDetailsRequestCount);
    }

    private static ContractDetails CreateDetails(int conId, double strike, string? right, string expiry)
    {
        return new ContractDetails
        {
            Contract = new Contract
            {
                ConId = conId,
                Symbol = "AAPL",
                SecType = "OPT",
                Currency = "USD",
                Exchange = "SMART",
                Strike = strike,
                Right = right,
                LastTradeDateOrContractMonth = expiry,
            },
        };
    }

    private static FakeIbClient CreateFakeClient(
        IReadOnlyList<ContractDetails> details,
        Func<int, Task<OptionSnapshot>>? snapshot = null)
    {
        snapshot ??= _ => Task.FromResult(new OptionSnapshot(1.0, 1.5, 1.25));

        return new FakeIbClient(
            (_, _) => Task.FromResult<IReadOnlyList<OptionParameter>>(new[] { SingleParameter }),
            (_, _) => Task.FromResult<IReadOnlyList<ContractDetails>>(details),
            (_, contract, _) => snapshot(contract.ConId));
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

    private static int FindClosedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    private sealed class FakeIbClient : InteractiveBrokersClient
    {
        private readonly Func<string, CancellationToken, Task<IReadOnlyList<OptionParameter>>> _optionParameters;
        private readonly Func<Contract, CancellationToken, Task<IReadOnlyList<ContractDetails>>> _contractDetails;
        private readonly Func<int, Contract, CancellationToken, Task<OptionSnapshot>> _snapshot;

        public FakeIbClient(
            Func<string, CancellationToken, Task<IReadOnlyList<OptionParameter>>> optionParameters,
            Func<Contract, CancellationToken, Task<IReadOnlyList<ContractDetails>>> contractDetails,
            Func<int, Contract, CancellationToken, Task<OptionSnapshot>> snapshot)
        {
            _optionParameters = optionParameters;
            _contractDetails = contractDetails;
            _snapshot = snapshot;
        }

        public int ParametersRequestCount { get; private set; }

        public int ContractDetailsRequestCount { get; private set; }

        public int SnapshotRequestCount { get; private set; }

        internal override Task EnsureConnectedAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken)
            => Task.CompletedTask;

        internal override Task<IReadOnlyList<OptionParameter>> RequestOptionParametersAsync(
            string symbol,
            CancellationToken cancellationToken)
        {
            ParametersRequestCount++;
            return _optionParameters(symbol, cancellationToken);
        }

        internal override Task<IReadOnlyList<ContractDetails>> RequestOptionContractDetailsAsync(
            Contract contract,
            CancellationToken cancellationToken)
        {
            ContractDetailsRequestCount++;
            return _contractDetails(contract, cancellationToken);
        }

        internal override Task<OptionSnapshot> RequestOptionSnapshotAsync(
            int reqId,
            Contract contract,
            CancellationToken cancellationToken)
        {
            SnapshotRequestCount++;
            return _snapshot(reqId, contract, cancellationToken);
        }
    }

    private sealed class FakeIbClientWithFailingDetails : InteractiveBrokersClient
    {
        private readonly Func<string, CancellationToken, Task<IReadOnlyList<OptionParameter>>> _optionParameters;
        private readonly Func<int, Contract, CancellationToken, Task<OptionSnapshot>> _snapshot;

        public FakeIbClientWithFailingDetails(
            Func<string, CancellationToken, Task<IReadOnlyList<OptionParameter>>> optionParameters,
            Func<int, Contract, CancellationToken, Task<OptionSnapshot>> snapshot)
        {
            _optionParameters = optionParameters;
            _snapshot = snapshot;
        }

        internal override Task EnsureConnectedAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken)
            => Task.CompletedTask;

        internal override Task<IReadOnlyList<OptionParameter>> RequestOptionParametersAsync(
            string symbol,
            CancellationToken cancellationToken)
        {
            return _optionParameters(symbol, cancellationToken);
        }

        internal override Task<IReadOnlyList<ContractDetails>> RequestOptionContractDetailsAsync(
            Contract contract,
            CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("details failed");
        }

        internal override Task<OptionSnapshot> RequestOptionSnapshotAsync(
            int reqId,
            Contract contract,
            CancellationToken cancellationToken)
        {
            return _snapshot(reqId, contract, cancellationToken);
        }
    }
}
}
