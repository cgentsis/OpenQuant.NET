using System;
using System.Collections.Concurrent;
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

    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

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
    public void FindUniqueMatch_ExactSymbolMatch_ReturnsContract()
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
    public void FindUniqueMatch_NonMatchingSymbol_ReturnsNull()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPLX", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 265598 } },
            new() { Contract = new Contract { Symbol = "AAPLX", SecType = "STK", Currency = "USD", Exchange = "ARCA", ConId = 265599 } },
        };

        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD");

        Assert.Null(match);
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
    public void FindUniqueMatch_MultipleExchangesWithoutRequested_ThrowsAmbiguity()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 265598 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "ARCA", ConId = 265599 } },
        };

        var ex = Assert.Throws<SymbolTranslationException>(() =>
            InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD"));

        Assert.Contains("265598", ex.Message);
        Assert.Contains("265599", ex.Message);
        Assert.Equal("AAPL", ex.Symbol);
    }

    [Fact]
    public void FindUniqueMatch_AmbiguousSmartMatches_ThrowsSymbolTranslationException()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 265598 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 265599 } },
        };

        var ex = Assert.Throws<SymbolTranslationException>(() =>
            InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD"));

        Assert.Contains("SMART", ex.Message);
        Assert.Contains("265598", ex.Message);
        Assert.Contains("265599", ex.Message);
        Assert.Equal("AAPL", ex.Symbol);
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
    public void FindUniqueMatch_CaseInsensitiveSecTypeAndCurrency_Matches()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 265598 } },
        };

        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "stk", "usd");

        Assert.NotNull(match);
        Assert.Equal(265598, match.ConId);
    }

    [Fact]
    public void FindUniqueMatch_ClassShareDotSpace_Equivalence()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "BRK B", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 12345 } },
        };

        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "BRK.B", "STK", "USD");

        Assert.NotNull(match);
        Assert.Equal(12345, match.ConId);
    }

    [Fact]
    public void FindUniqueMatch_RequestedExchange_PicksCorrectExchange()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 265598 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "ARCA", ConId = 265599 } },
        };

        var requested = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE" };
        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD", requested);

        Assert.NotNull(match);
        Assert.Equal(265598, match.ConId);
        Assert.Equal("NYSE", match.Exchange);
    }

    [Fact]
    public void FindUniqueMatch_MultipleNonSmartSameSymbol_ThrowsAmbiguity()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 265598 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "ARCA", ConId = 265599 } },
        };

        var ex = Assert.Throws<SymbolTranslationException>(() =>
            InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD"));

        Assert.Equal("AAPL", ex.Symbol);
        Assert.Contains("265598", ex.Message);
        Assert.Contains("265599", ex.Message);
    }

    [Fact]
    public void FindUniqueMatch_SmartPreferredOverNonSmartWhenNoRequestedExchange()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 265598 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 265599 } },
        };

        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD");

        Assert.NotNull(match);
        Assert.Equal(265599, match.ConId);
        Assert.Equal("SMART", match.Exchange);
    }

    [Fact]
    public void FindUniqueMatch_OptionStrikeFilter_SelectsCorrectContract()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 1001, Strike = 150, Right = "C", LastTradeDateOrContractMonth = "20260115" } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 1002, Strike = 160, Right = "C", LastTradeDateOrContractMonth = "20260115" } },
        };

        var requested = new Contract { Symbol = "AAPL", SecType = "OPT", Currency = "USD", Exchange = "SMART", Strike = 150, Right = "C", LastTradeDateOrContractMonth = "20260115" };
        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "OPT", "USD", requested);

        Assert.NotNull(match);
        Assert.Equal(1001, match.ConId);
        Assert.Equal(150, match.Strike);
    }

    [Fact]
    public void FindUniqueMatch_OptionNoStrikeFilter_ThrowsOnDistinctConIds()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 1001, Strike = 150, Right = "C", LastTradeDateOrContractMonth = "20260115" } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 1002, Strike = 160, Right = "C", LastTradeDateOrContractMonth = "20260115" } },
        };

        var ex = Assert.Throws<SymbolTranslationException>(() =>
            InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "OPT", "USD"));

        Assert.Equal("AAPL", ex.Symbol);
    }

    [Fact]
    public void FindUniqueMatch_OptionRightFilter_SelectsCorrectContract()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 1001, Strike = 150, Right = "C", LastTradeDateOrContractMonth = "20260115" } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 1002, Strike = 150, Right = "P", LastTradeDateOrContractMonth = "20260115" } },
        };

        var requested = new Contract { Symbol = "AAPL", SecType = "OPT", Currency = "USD", Exchange = "SMART", Strike = 150, Right = "P", LastTradeDateOrContractMonth = "20260115" };
        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "OPT", "USD", requested);

        Assert.NotNull(match);
        Assert.Equal(1002, match.ConId);
        Assert.Equal("P", match.Right);
    }

    [Fact]
    public void FindUniqueMatch_NonMatchingSymbolOnNonSmart_IgnoresNonMatching()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPLX", SecType = "STK", Currency = "USD", Exchange = "ARCA", ConId = 265598 } },
            new() { Contract = new Contract { Symbol = "AAPLY", SecType = "STK", Currency = "USD", Exchange = "BATS", ConId = 265599 } },
        };

        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD");

        Assert.Null(match);
    }

    // M1: Three or more ambiguous ConIds should throw (not return the 3rd).
    [Fact]
    public void FindUniqueMatch_ThreeRequestedExchangeConIds_ThrowsAmbiguity()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 101 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 102 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 103 } },
        };

        var requested = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE" };
        var ex = Assert.Throws<SymbolTranslationException>(() =>
            InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD", requested));

        Assert.Equal("AAPL", ex.Symbol);
        Assert.Contains("101", ex.Message);
        Assert.Contains("102", ex.Message);
        Assert.Contains("103", ex.Message);
    }

    [Fact]
    public void FindUniqueMatch_ThreeSmartConIds_ThrowsAmbiguity()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 101 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 102 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 103 } },
        };

        var ex = Assert.Throws<SymbolTranslationException>(() =>
            InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD"));

        Assert.Equal("AAPL", ex.Symbol);
        Assert.Contains("SMART", ex.Message);
        Assert.Contains("101", ex.Message);
        Assert.Contains("102", ex.Message);
        Assert.Contains("103", ex.Message);
    }

    [Fact]
    public void FindUniqueMatch_ThreeMatchingSymbolConIds_ThrowsAmbiguity()
    {
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 101 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "ARCA", ConId = 102 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "BATS", ConId = 103 } },
        };

        var ex = Assert.Throws<SymbolTranslationException>(() =>
            InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD"));

        Assert.Equal("AAPL", ex.Symbol);
        Assert.Contains("101", ex.Message);
        Assert.Contains("102", ex.Message);
        Assert.Contains("103", ex.Message);
    }

    [Fact]
    public void FindUniqueMatch_CaseInsensitiveSmartExchange_RecognizedAsSmartTier()
    {
        // "smart" (lowercase) should be recognized as SMART tier and selected over NYSE.
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "smart", ConId = 201 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 202 } },
        };

        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD");

        Assert.NotNull(match);
        Assert.Equal(201, match.ConId);
        Assert.Equal("smart", match.Exchange);
    }

    [Fact]
    public void FindUniqueMatch_RequestedExchangeNoMatch_FallsBackToSmart()
    {
        // No contracts on requested exchange; should fall back to SMART.
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 201 } },
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART", ConId = 202 } },
        };

        var requested = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "ARCA" };
        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD", requested);

        Assert.NotNull(match);
        Assert.Equal(202, match.ConId);
        Assert.Equal("SMART", match.Exchange);
    }

    [Fact]
    public void FindUniqueMatch_RequestedExchangeNoMatchNoSmart_ReturnsFallback()
    {
        // No contracts on requested exchange and no SMART; falls through to other exact-symbol matches.
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 201 } },
        };

        var requested = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "ARCA" };
        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "AAPL", "STK", "USD", requested);

        Assert.NotNull(match);
        Assert.Equal(201, match.ConId);
    }

    // M2: Expiry date matching fixes.
    [Fact]
    public void FindUniqueMatch_ExactDayExpiry_PrefersExactOverMonthOnly()
    {
        // Requested 8-char expiry; should prefer exact 8-char match over month-only.
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "SPX", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 201, Strike = 150, Right = "C", LastTradeDateOrContractMonth = "20270618" } },
            new() { Contract = new Contract { Symbol = "SPX", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 202, Strike = 150, Right = "C", LastTradeDateOrContractMonth = "202706" } },
        };

        var requested = new Contract { Symbol = "SPX", SecType = "OPT", Currency = "USD", Exchange = "SMART", Strike = 150, Right = "C", LastTradeDateOrContractMonth = "20270618" };
        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "SPX", "OPT", "USD", requested);

        Assert.NotNull(match);
        Assert.Equal(201, match.ConId);
    }

    [Fact]
    public void FindUniqueMatch_ExactDayExpiry_MonthOnlyFallback_Matches()
    {
        // Requested 8-char expiry "20270618" but only a 6-char contract "202706" exists → matches via month fallback.
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "SPX", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 201, Strike = 150, Right = "C", LastTradeDateOrContractMonth = "202706" } },
        };

        var requested = new Contract { Symbol = "SPX", SecType = "OPT", Currency = "USD", Exchange = "SMART", Strike = 150, Right = "C", LastTradeDateOrContractMonth = "20270618" };
        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "SPX", "OPT", "USD", requested);

        Assert.NotNull(match);
        Assert.Equal(201, match.ConId);
    }

    [Fact]
    public void FindUniqueMatch_ExactDayExpiry_DifferentMonths_ReturnsNull()
    {
        // Two 8-char expirities in month 202706, requested day is in month 202707 → no match.
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "SPX", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 201, Strike = 150, Right = "C", LastTradeDateOrContractMonth = "20270618" } },
            new() { Contract = new Contract { Symbol = "SPX", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 202, Strike = 150, Right = "C", LastTradeDateOrContractMonth = "20270625" } },
        };

        var requested = new Contract { Symbol = "SPX", SecType = "OPT", Currency = "USD", Exchange = "SMART", Strike = 150, Right = "C", LastTradeDateOrContractMonth = "20270715" };
        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "SPX", "OPT", "USD", requested);

        // Neither matches the requested day, and both are in month 202706 which doesn't match 202707 → filtered empty.
        Assert.Null(match);
    }

    [Fact]
    public void FindUniqueMatch_ExactDayExpiry_OneExactMatch_ReturnsExact()
    {
        // Two 8-char expirities, only one matches requested day → returns the exact match.
        var details = new List<ContractDetails>
        {
            new() { Contract = new Contract { Symbol = "SPX", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 201, Strike = 150, Right = "C", LastTradeDateOrContractMonth = "20270618" } },
            new() { Contract = new Contract { Symbol = "SPX", SecType = "OPT", Currency = "USD", Exchange = "SMART", ConId = 202, Strike = 150, Right = "C", LastTradeDateOrContractMonth = "20270625" } },
        };

        var requested = new Contract { Symbol = "SPX", SecType = "OPT", Currency = "USD", Exchange = "SMART", Strike = 150, Right = "C", LastTradeDateOrContractMonth = "20270618" };
        Contract? match = InteractiveBrokersClient.FindUniqueMatch(details, "SPX", "OPT", "USD", requested);

        Assert.NotNull(match);
        Assert.Equal(201, match.ConId);
    }

    [Fact]
    public async Task Connect_ToClosedPort_ThrowsInvalidOperationException()
    {
        int port = FindClosedPort();
        using var client = new InteractiveBrokersClient(TimeSpan.FromSeconds(2));
        var connection = new IbConnectionInfo { Host = "127.0.0.1", Port = port, ClientId = 1 };

        InvalidOperationException exception =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => client.GetOpenOrdersAsync(connection));

        Assert.Contains("Failed to connect", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EnsureConnectedAsync_HonorsTimeout()
    {
        // Verify that EnsureConnectedAsync respects the connect timeout when IsSocketConnected()
        // returns false (simulating a socket that never completes the connection).
        // Use a test subclass that overrides IsSocketConnected to return false.
        using var client = new HangingConnectInteractiveBrokersClient(TimeSpan.FromMilliseconds(300));
        var connection = new IbConnectionInfo { Host = "127.0.0.1", Port = 7496, ClientId = 1 };

        var sw = System.Diagnostics.Stopwatch.StartNew();

        InvalidOperationException exception =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => client.EnsureConnectedAsync(connection, CancellationToken.None));

        sw.Stop();

        Assert.Contains("Failed to connect", exception.Message, StringComparison.Ordinal);
        Assert.True(
            sw.Elapsed >= TimeSpan.FromMilliseconds(250),
            $"Connection attempt completed too quickly ({sw.Elapsed.TotalMilliseconds:F0}ms) instead of waiting for the {TimeSpan.FromMilliseconds(300).TotalMilliseconds:F0}ms timeout");
        Assert.True(
            sw.Elapsed < TimeSpan.FromSeconds(5),
            $"Connection attempt hung for {sw.Elapsed.TotalMilliseconds:F0}ms instead of respecting the timeout");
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

    [Fact]
    public async Task ResolveContractAsync_ConcurrentMatchingSymbolsFallbacks_SucceedIndependently()
    {
        // Two concurrent ResolveContractAsync calls should each succeed
        // with their own matching contracts, even when completed out of order.
        using var client = new SeamedInteractiveBrokersClient();

        var contractA = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART" };
        var contractB = new Contract { Symbol = "MSFT", SecType = "STK", Currency = "USD", Exchange = "SMART" };

        var taskA = client.ResolveContractAsync(DummyConnection, contractA, CancellationToken.None);
        var taskB = client.ResolveContractAsync(DummyConnection, contractB, CancellationToken.None);

        // Both should have sent reqContractDetails. Complete them with empty results to trigger fallback.
        Assert.True(client.RecordedContractDetailsRequests.TryDequeue(out var cdA));
        Assert.True(client.RecordedContractDetailsRequests.TryDequeue(out var cdB));
        client.Wrapper.contractDetailsEnd(cdA.reqId);
        client.Wrapper.contractDetailsEnd(cdB.reqId);

        // Wait for both matching symbols requests to be registered.
        await client.WaitForMatchingSymbolsSent(2, TestTimeout);

        // Match reqIds to tasks by pattern.
        var allSyms = new List<(int reqId, string pattern)>();
        Assert.True(client.RecordedMatchingSymbolsRequests.TryDequeue(out var s1));
        Assert.True(client.RecordedMatchingSymbolsRequests.TryDequeue(out var s2));
        allSyms.Add(s1);
        allSyms.Add(s2);

        var symA = allSyms.First(s => s.pattern == "AAPL").reqId;
        var symB = allSyms.First(s => s.pattern == "MSFT").reqId;

        var descA = new[] { new ContractDescription { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", ConId = 265598 } } };
        var descB = new[] { new ContractDescription { Contract = new Contract { Symbol = "MSFT", SecType = "STK", Currency = "USD", ConId = 272093 } } };

        // Complete out of order: B first, then A.
        client.Wrapper.symbolSamples(symB, descB);
        client.Wrapper.symbolSamples(symA, descA);

        var resolvedA = await taskA.WaitAsync(TestTimeout);
        var resolvedB = await taskB.WaitAsync(TestTimeout);

        Assert.Equal(265598, resolvedA.ConId);
        Assert.Equal("AAPL", resolvedA.Symbol);
        Assert.Equal(272093, resolvedB.ConId);
        Assert.Equal("MSFT", resolvedB.Symbol);
    }

    [Fact]
    public async Task ResolveContractAsync_TwsError200_ThrowsIbApiErrorException()
    {
        using var client = new SeamedInteractiveBrokersClient();

        var contractA = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART" };
        var taskA = client.ResolveContractAsync(DummyConnection, contractA, CancellationToken.None);

        // Complete reqContractDetails with empty → triggers fallback.
        Assert.True(client.RecordedContractDetailsRequests.TryDequeue(out var cd));
        client.Wrapper.contractDetailsEnd(cd.reqId);

        // Wait for fallback reqMatchingSymbols.
        await client.WaitForMatchingSymbolsSent(1, TestTimeout);
        Assert.True(client.RecordedMatchingSymbolsRequests.TryDequeue(out var sym));

        // TWS error 200 on the fallback request.
        client.Wrapper.error(sym.reqId, 200, "No security definition has been found");

        var ex = await Assert.ThrowsAsync<IbApiErrorException>(() => taskA.WaitAsync(TestTimeout));
        Assert.Equal(200, ex.ErrorCode);
    }

    [Fact]
    public async Task ResolveContractAsync_LateCallbackOnAbandonedReqId_DoesNotComplete()
    {
        // Verify that abandoned reqIds do not leak to later requests.
        // Simulate SendMatchingSymbolsRequest throwing (production calls AbandonSymbolSamplesRequest then rethrows),
        // then verify taskA faults and taskB is unaffected by a stale callback on the old reqId.
        using var client = new SeamedInteractiveBrokersClient();

        var contractA = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART" };
        var contractB = new Contract { Symbol = "MSFT", SecType = "STK", Currency = "USD", Exchange = "SMART" };

        client.ThrowOnMatchingSymbolsSend = true;

        var taskA = client.ResolveContractAsync(DummyConnection, contractA, CancellationToken.None);

        // Complete reqContractDetails with empty → triggers fallback.
        Assert.True(client.RecordedContractDetailsRequests.TryDequeue(out var cd1));
        client.Wrapper.contractDetailsEnd(cd1.reqId);

        // Wait for fallback reqMatchingSymbols.
        await client.WaitForMatchingSymbolsSent(1, TestTimeout);
        Assert.True(client.RecordedMatchingSymbolsRequests.TryDequeue(out var sym1));

        // sym1.reqId is the abandoned reqId; production threw after recording it.

        // taskA should fault with the InvalidOperationException from SendMatchingSymbolsRequest.
        var ex1 = await Assert.ThrowsAsync<InvalidOperationException>(() => taskA.WaitAsync(TestTimeout));
        Assert.Contains("Simulated", ex1.Message, StringComparison.Ordinal);

        // Verify the abandoned reqId no longer has a pending symbol samples request.
        Assert.False(client.Wrapper.HasPendingSymbolSamplesRequest(sym1.reqId));

        // Now set ThrowOnMatchingSymbolsSend = false and start taskB.
        client.ThrowOnMatchingSymbolsSend = false;

        var taskB = client.ResolveContractAsync(DummyConnection, contractB, CancellationToken.None);

        // Complete reqContractDetails with empty → triggers fallback.
        Assert.True(client.RecordedContractDetailsRequests.TryDequeue(out var cd2));
        client.Wrapper.contractDetailsEnd(cd2.reqId);

        // Wait for fallback reqMatchingSymbols.
        await client.WaitForMatchingSymbolsSent(1, TestTimeout);
        Assert.True(client.RecordedMatchingSymbolsRequests.TryDequeue(out var sym2));
        var reqId2 = sym2.reqId;

        // Deliver a LATE stale callback on the OLD abandoned reqId1.
        var staleDesc = new[] { new ContractDescription { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", ConId = 111111 } } };
        client.Wrapper.symbolSamples(sym1.reqId, staleDesc);

        // taskB should NOT be completed by the stale callback.
        Assert.False(taskB.IsCompleted);

        // Deliver matching descriptions on reqId2.
        var correctDescB = new[] { new ContractDescription { Contract = new Contract { Symbol = "MSFT", SecType = "STK", Currency = "USD", ConId = 272093 } } };
        client.Wrapper.symbolSamples(reqId2, correctDescB);

        var resolvedB = await taskB.WaitAsync(TestTimeout);
        Assert.Equal(272093, resolvedB.ConId);
        Assert.Equal("MSFT", resolvedB.Symbol);
    }

    [Fact]
    public async Task ResolveContractAsync_RequestedExchangeAmbiguity_ThrowsWithSymbol()
    {
        using var client = new SeamedInteractiveBrokersClient();

        var contractA = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE" };
        var taskA = client.ResolveContractAsync(DummyConnection, contractA, CancellationToken.None);

        // Provide two distinct ConIds on the requested exchange.
        var contractDetailsArray = new[]
        {
            new ContractDetails { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 101 } },
            new ContractDetails { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "NYSE", ConId = 102 } },
        };

        Assert.True(client.RecordedContractDetailsRequests.TryDequeue(out var cd));
        client.Wrapper.contractDetails(cd.reqId, contractDetailsArray[0]);
        client.Wrapper.contractDetails(cd.reqId, contractDetailsArray[1]);
        client.Wrapper.contractDetailsEnd(cd.reqId);

        var ex = await Assert.ThrowsAsync<SymbolTranslationException>(() => taskA.WaitAsync(TestTimeout));
        Assert.Equal("AAPL", ex.Symbol);
    }

    [Fact]
    public async Task ResolveContractAsync_MatchingSymbolsAmbiguity_ThrowsWithSymbol()
    {
        using var client = new SeamedInteractiveBrokersClient();

        var contractA = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", Exchange = "SMART" };
        var taskA = client.ResolveContractAsync(DummyConnection, contractA, CancellationToken.None);

        // Empty contract details → triggers fallback.
        Assert.True(client.RecordedContractDetailsRequests.TryDequeue(out var cd));
        client.Wrapper.contractDetailsEnd(cd.reqId);

        await client.WaitForMatchingSymbolsSent(1, TestTimeout);
        Assert.True(client.RecordedMatchingSymbolsRequests.TryDequeue(out var sym));

        // Two distinct ConIds via symbolSamples → ambiguity.
        var ambiguityDescs = new[] { new ContractDescription { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", ConId = 101 } }, new ContractDescription { Contract = new Contract { Symbol = "AAPL", SecType = "STK", Currency = "USD", ConId = 102 } } };
        client.Wrapper.symbolSamples(sym.reqId, ambiguityDescs);

        var ex = await Assert.ThrowsAsync<SymbolTranslationException>(() => taskA.WaitAsync(TestTimeout));
        Assert.Equal("AAPL", ex.Symbol);
    }

    [Fact]
    public async Task ResolveContractAsync_MatchingSymbolsNoMatch_ThrowsWithSymbol()
    {
        using var client = new SeamedInteractiveBrokersClient();

        var contractA = new Contract { Symbol = "UNKNOWN", SecType = "STK", Currency = "USD", Exchange = "SMART" };
        var taskA = client.ResolveContractAsync(DummyConnection, contractA, CancellationToken.None);

        // Empty contract details → triggers fallback.
        Assert.True(client.RecordedContractDetailsRequests.TryDequeue(out var cd));
        client.Wrapper.contractDetailsEnd(cd.reqId);

        await client.WaitForMatchingSymbolsSent(1, TestTimeout);
        Assert.True(client.RecordedMatchingSymbolsRequests.TryDequeue(out var sym));

        // Empty symbol samples → no match.
        client.Wrapper.symbolSamples(sym.reqId, Array.Empty<ContractDescription>());

        var ex = await Assert.ThrowsAsync<SymbolTranslationException>(() => taskA.WaitAsync(TestTimeout));
        Assert.Equal("UNKNOWN", ex.Symbol);
    }

    [Fact]
    public async Task ResolveContractAsync_OptionContractDetailsMatch_PreservesStrikeRightExpiryAndMultiplier()
    {
        using var client = new SeamedInteractiveBrokersClient();

        var candidate = new Contract
        {
            Symbol = "SPY",
            SecType = "OPT",
            Currency = "USD",
            Exchange = "SMART",
            Strike = 500,
            Right = "C",
            LastTradeDateOrContractMonth = "20270618",
            Multiplier = "100",
        };
        var task = client.ResolveContractAsync(DummyConnection, candidate, CancellationToken.None);

        Assert.True(client.RecordedContractDetailsRequests.TryDequeue(out var cd));
        var detailsArray = new[]
        {
            new ContractDetails
            {
                Contract = new Contract
                {
                    ConId = 5001,
                    Symbol = "SPY",
                    SecType = "OPT",
                    Currency = "USD",
                    Exchange = "SMART",
                    Strike = 500,
                    Right = "C",
                    LastTradeDateOrContractMonth = "20270618",
                    Multiplier = "100",
                    TradingClass = "SPY",
                },
            },
        };
        client.Wrapper.contractDetails(cd.reqId, detailsArray[0]);
        client.Wrapper.contractDetailsEnd(cd.reqId);

        Contract resolved = await task.WaitAsync(TestTimeout);

        Assert.Equal(5001, resolved.ConId);
        Assert.Equal(500d, resolved.Strike);
        Assert.Equal("C", resolved.Right);
        Assert.Equal("20270618", resolved.LastTradeDateOrContractMonth);
        Assert.Equal("100", resolved.Multiplier);
        Assert.Equal("SPY", resolved.TradingClass);
    }

    [Fact]
    public async Task ResolveContractAsync_OptionMatchingSymbolsFallback_PreservesStrikeRightExpiryAndMultiplier()
    {
        using var client = new SeamedInteractiveBrokersClient();

        var candidate = new Contract
        {
            Symbol = "SPY",
            SecType = "OPT",
            Currency = "USD",
            Exchange = "SMART",
            Strike = 500,
            Right = "P",
            LastTradeDateOrContractMonth = "20270618",
            Multiplier = "100",
        };
        var task = client.ResolveContractAsync(DummyConnection, candidate, CancellationToken.None);

        Assert.True(client.RecordedContractDetailsRequests.TryDequeue(out var cd));
        client.Wrapper.contractDetailsEnd(cd.reqId);

        await client.WaitForMatchingSymbolsSent(1, TestTimeout);
        Assert.True(client.RecordedMatchingSymbolsRequests.TryDequeue(out var sym));

        var descriptions = new[]
        {
            new ContractDescription
            {
                Contract = new Contract
                {
                    ConId = 5002,
                    Symbol = "SPY",
                    SecType = "OPT",
                    Currency = "USD",
                    Exchange = "SMART",
                },
            },
        };
        client.Wrapper.symbolSamples(sym.reqId, descriptions);

        Contract resolved = await task.WaitAsync(TestTimeout);

        // When the matching-symbols description omits derivative terms, fall back to the candidate's terms.
        Assert.Equal(5002, resolved.ConId);
        Assert.Equal(500d, resolved.Strike);
        Assert.Equal("P", resolved.Right);
        Assert.Equal("20270618", resolved.LastTradeDateOrContractMonth);
        Assert.Equal("100", resolved.Multiplier);
    }

    [Fact]
    public async Task ResolveContractAsync_FutureContractDetailsMatch_PreservesContractMonth()
    {
        using var client = new SeamedInteractiveBrokersClient();

        var candidate = new Contract
        {
            Symbol = "ES",
            SecType = "FUT",
            Currency = "USD",
            Exchange = "CME",
            LastTradeDateOrContractMonth = "20270618",
        };
        var task = client.ResolveContractAsync(DummyConnection, candidate, CancellationToken.None);

        Assert.True(client.RecordedContractDetailsRequests.TryDequeue(out var cd));
        var futureDetail = new ContractDetails
        {
            Contract = new Contract
            {
                ConId = 6001,
                Symbol = "ES",
                SecType = "FUT",
                Currency = "USD",
                Exchange = "CME",
                LastTradeDateOrContractMonth = "20270618",
            },
        };
        client.Wrapper.contractDetails(cd.reqId, futureDetail);
        client.Wrapper.contractDetailsEnd(cd.reqId);

        Contract resolved = await task.WaitAsync(TestTimeout);

        Assert.Equal(6001, resolved.ConId);
        Assert.Equal("ES", resolved.Symbol);
        Assert.Equal("20270618", resolved.LastTradeDateOrContractMonth);
        Assert.Equal("CME", resolved.Exchange);
    }

    [Fact]
    public async Task ResolveContractAsync_NullCandidate_ThrowsArgumentNullExceptionWithoutSending()
    {
        using var client = new SeamedInteractiveBrokersClient();

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => client.ResolveContractAsync(DummyConnection, null!, CancellationToken.None));

        Assert.True(client.RecordedContractDetailsRequests.IsEmpty);
    }

    [Fact]
    public async Task ResolveContractAsync_InvalidCandidateFields_ThrowArgumentExceptionWithoutSending()
    {
        using var client = new SeamedInteractiveBrokersClient();
        var nullSecType = new Contract { Symbol = "AAPL", SecType = null!, Currency = "USD" };
        var blankCurrency = new Contract { Symbol = "AAPL", SecType = "STK", Currency = " " };
        var nullSymbol = new Contract { Symbol = null!, SecType = "STK", Currency = "USD" };

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => client.ResolveContractAsync(DummyConnection, nullSecType, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(
            () => client.ResolveContractAsync(DummyConnection, blankCurrency, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => client.ResolveContractAsync(DummyConnection, nullSymbol, CancellationToken.None));

        Assert.True(client.RecordedContractDetailsRequests.IsEmpty);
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

    /// <summary>
    /// A test subclass that provides test seams for <c>ResolveContractAsync</c> by intercepting
    /// socket requests and exposing the wrapper for driving callbacks.
    /// </summary>
    private sealed class SeamedInteractiveBrokersClient : InteractiveBrokersClient
    {
        private readonly ConcurrentQueue<(int reqId, Contract contract)> _contractDetailsRequests = new();
        private readonly ConcurrentQueue<(int reqId, string pattern)> _matchingSymbolsRequests = new();
        private readonly SemaphoreSlim _matchingSymbolsSemaphore = new(0, int.MaxValue);

        public SeamedInteractiveBrokersClient()
            : base(TimeSpan.FromSeconds(5))
        {
        }

        public ConcurrentQueue<(int reqId, Contract contract)> RecordedContractDetailsRequests => _contractDetailsRequests;

        public ConcurrentQueue<(int reqId, string pattern)> RecordedMatchingSymbolsRequests => _matchingSymbolsRequests;

        public bool ThrowOnMatchingSymbolsSend { get; set; }

        public async Task WaitForMatchingSymbolsSent(int count, TimeSpan timeout)
        {
            for (var i = 0; i < count; i++)
            {
                if (!await _matchingSymbolsSemaphore.WaitAsync(timeout).ConfigureAwait(false))
                {
                    throw new TimeoutException($"Timed out waiting for matching symbols request #{i + 1}");
                }
            }
        }

        internal override Task EnsureConnectedAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken)
            => Task.CompletedTask;

        internal override void SendContractDetailsRequest(int reqId, Contract contract)
        {
            _contractDetailsRequests.Enqueue((reqId, contract));
        }

        internal override void SendMatchingSymbolsRequest(int reqId, string pattern)
        {
            _matchingSymbolsRequests.Enqueue((reqId, pattern));
            _matchingSymbolsSemaphore.Release();

            if (ThrowOnMatchingSymbolsSend)
            {
                throw new InvalidOperationException("Simulated reqMatchingSymbols send failure.");
            }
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

    /// <summary>
    /// A test subclass that simulates a hanging connection by making <c>eConnect</c> a no-op,
    /// <c>IsSocketConnected</c> always return <c>false</c>, and disconnect a no-op.
    /// </summary>
    private sealed class HangingConnectInteractiveBrokersClient : InteractiveBrokersClient
    {
        public HangingConnectInteractiveBrokersClient(TimeSpan connectTimeout)
            : base(connectTimeout)
        {
        }

        internal override void ConnectSocket(string host, int port, int clientId)
        {
            // No-op — avoid opening a real socket.
        }

        internal override bool IsSocketConnected() => false;

        internal override void DisconnectSocket()
        {
            // No-op — safe cleanup.
        }
    }
}
}
