using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Infrastructure;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;
using Xunit;

namespace OpenQuant.Tests.Providers.InteractiveBrokers.Integration;

/// <summary>
/// Live opt-in integration tests for Interactive Brokers option premium retrieval via
/// <see cref="IOptionsProvider"/> and <see cref="IInteractiveBrokersClient"/>. They run only when
/// <c>interactive-brokers.local.json</c> exists in the test output folder with <c>"enabled": true</c>.
/// Option snapshots use delayed-frozen market data (<c>reqMarketDataType(4)</c>) so that real bid/ask
/// prices are returned even on TWS accounts without a live options market-data subscription; on
/// subscribed accounts delayed-frozen snapshots also return valid prices. Tests use narrow strike
/// and DTE bands to keep live snapshot fan-out fast.
/// </summary>
[Trait("Category", "Integration")]
[Collection(IbIntegrationFixture.CollectionName)]
public sealed class IbOptionsIntegrationTests
{
    private readonly IbIntegrationFixture _fixture;

    /// <summary>
    /// Initializes a new instance of the <see cref="IbOptionsIntegrationTests"/> class.
    /// </summary>
    /// <param name="fixture">The shared Interactive Brokers integration fixture.</param>
    public IbOptionsIntegrationTests(IbIntegrationFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>
    /// Scoped retrieval by strike band and DTE window returns valid, in-scope, sorted quotes.
    /// </summary>
    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_ScopedStrikeAndDte_ReturnsValidSortedQuotes()
    {
        IbConnectionInfo connection = Connection(20);
        using var client = CreateDelayedClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        double center = await GetAaplCenterPriceAsync(client, connection, cts.Token);

        double minStrike = Math.Floor(center) - 5;
        double maxStrike = Math.Ceiling(center) + 5;
        var scope = new OptionScope
        {
            MinStrike = minStrike,
            MaxStrike = maxStrike,
            MinExpiryDays = 3,
            MaxExpiryDays = 7,
            Right = OptionRights.All,
        };

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(connection, "AAPL", scope, cts.Token);

        Assert.NotEmpty(quotes);
        foreach (OptionQuote quote in quotes)
        {
            AssertBasicInvariants(quote, "AAPL");
            Assert.InRange(quote.Strike, minStrike, maxStrike);
            Assert.InRange(CalendarDte(quote.Expiry), 3, 7);
        }

        AssertSorted(quotes);
    }

    /// <summary>
    /// Setting MinExpiryDays == MaxExpiryDays selects exactly that single expiry date.
    /// </summary>
    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_ExactExpiry_MinEqualsMaxDte_ReturnsOnlyThatExpiry()
    {
        IbConnectionInfo connection = Connection(21);
        using var client = CreateDelayedClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        double center = await GetAaplCenterPriceAsync(client, connection, cts.Token);

        double minStrike = Math.Floor(center) - 5;
        double maxStrike = Math.Ceiling(center) + 5;
        var wideScope = new OptionScope { MinStrike = minStrike, MaxStrike = maxStrike, MinExpiryDays = 3, MaxExpiryDays = 10 };
        IReadOnlyList<OptionQuote> wideQuotes = await client.GetOptionPricesAsync(connection, "AAPL", wideScope, cts.Token);
        Assert.NotEmpty(wideQuotes);

        OptionQuote anchor = wideQuotes[wideQuotes.Count / 2];
        int targetDte = CalendarDte(anchor.Expiry);
        DateTime targetDate = anchor.Expiry.Date;
        var exactScope = new OptionScope { MinStrike = minStrike, MaxStrike = maxStrike, MinExpiryDays = targetDte, MaxExpiryDays = targetDte };

        IReadOnlyList<OptionQuote> exactQuotes = await client.GetOptionPricesAsync(connection, "AAPL", exactScope, cts.Token);

        Assert.NotEmpty(exactQuotes);
        Assert.All(exactQuotes, q => Assert.Equal(targetDate, q.Expiry.Date));
    }

    /// <summary>
    /// Strike bounds are inclusive: MinStrike == MaxStrike returns only that exact strike.
    /// </summary>
    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_SingleStrikeInclusiveBounds_ReturnsOnlyThatStrike()
    {
        IbConnectionInfo connection = Connection(22);
        using var client = CreateDelayedClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        double center = await GetAaplCenterPriceAsync(client, connection, cts.Token);

        var seedScope = new OptionScope { MinStrike = Math.Floor(center) - 5, MaxStrike = Math.Ceiling(center) + 5, MinExpiryDays = 3, MaxExpiryDays = 10 };
        IReadOnlyList<OptionQuote> seed = await client.GetOptionPricesAsync(connection, "AAPL", seedScope, cts.Token);
        Assert.NotEmpty(seed);

        double targetStrike = seed[seed.Count / 2].Strike;
        var singleStrikeScope = new OptionScope
        {
            MinStrike = targetStrike,
            MaxStrike = targetStrike,
            MinExpiryDays = 3,
            MaxExpiryDays = 7,
        };

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(connection, "AAPL", singleStrikeScope, cts.Token);

        Assert.NotEmpty(quotes);
        Assert.All(quotes, q => Assert.Equal(targetStrike, q.Strike));
    }

    /// <summary>
    /// Call-only filter returns only Call options in scope.
    /// </summary>
    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_CallOnlyFilter_ReturnsOnlyCalls()
    {
        IbConnectionInfo connection = Connection(23);
        using var client = CreateDelayedClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        double center = await GetAaplCenterPriceAsync(client, connection, cts.Token);

        var scope = new OptionScope
        {
            MinStrike = Math.Floor(center) - 5,
            MaxStrike = Math.Ceiling(center) + 5,
            MinExpiryDays = 3,
            MaxExpiryDays = 7,
            Right = OptionRights.Calls,
        };

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(connection, "AAPL", scope, cts.Token);

        Assert.NotEmpty(quotes);
        Assert.All(quotes, q =>
        {
            AssertBasicInvariants(q, "AAPL");
            Assert.Equal(OptionRight.Call, q.Right);
        });
    }

    /// <summary>
    /// Put-only filter returns only Put options in scope.
    /// </summary>
    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_PutOnlyFilter_ReturnsOnlyPuts()
    {
        IbConnectionInfo connection = Connection(24);
        using var client = CreateDelayedClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        double center = await GetAaplCenterPriceAsync(client, connection, cts.Token);

        var scope = new OptionScope
        {
            MinStrike = Math.Floor(center) - 5,
            MaxStrike = Math.Ceiling(center) + 5,
            MinExpiryDays = 3,
            MaxExpiryDays = 7,
            Right = OptionRights.Puts,
        };

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(connection, "AAPL", scope, cts.Token);

        Assert.NotEmpty(quotes);
        Assert.All(quotes, q =>
        {
            AssertBasicInvariants(q, "AAPL");
            Assert.Equal(OptionRight.Put, q.Right);
        });
    }

    /// <summary>
    /// OptionRights.None selects neither side and returns an empty list.
    /// </summary>
    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_RightNone_ReturnsEmpty()
    {
        IbConnectionInfo connection = Connection(25);
        using var client = CreateDelayedClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var scope = new OptionScope { MinExpiryDays = 3, MaxExpiryDays = 7, Right = OptionRights.None };

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(connection, "AAPL", scope, cts.Token);

        Assert.Empty(quotes);
    }

    /// <summary>
    /// Impossible DTE window returns empty quickly (expiries pre-filtered before details requests).
    /// </summary>
    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_ImpossibleDteWindow_ReturnsEmptyQuickly()
    {
        IbConnectionInfo connection = Connection(26);
        using var client = CreateDelayedClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var scope = new OptionScope { MinExpiryDays = 10_000, MaxExpiryDays = 10_000 };
        var sw = Stopwatch.StartNew();

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(connection, "AAPL", scope, cts.Token);

        sw.Stop();
        Assert.Empty(quotes);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(25), $"Expected quick return, took {sw.Elapsed.TotalSeconds:F1}s.");
    }

    /// <summary>
    /// Unknown underlying symbol (TWS error 200) returns an empty list without throwing or retrying.
    /// </summary>
    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_UnknownSymbol_ReturnsEmptyWithoutThrowing()
    {
        IbConnectionInfo connection = Connection(27);
        using var client = CreateDelayedClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var sw = Stopwatch.StartNew();

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(connection, "ZZZNOTREAL999", null, cts.Token);

        sw.Stop();
        Assert.Empty(quotes);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(30), $"Expected fast return without retry storm, took {sw.Elapsed.TotalSeconds:F1}s.");
    }

    /// <summary>
    /// Low-level <see cref="IInteractiveBrokersClient"/> interface call returns in-scope option quotes.
    /// </summary>
    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_ViaIInteractiveBrokersClient_ReturnsQuotes()
    {
        IbConnectionInfo connection = Connection(28);
        using var concrete = CreateDelayedClient();
        IInteractiveBrokersClient client = concrete;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        double center = await GetAaplCenterPriceAsync(concrete, connection, cts.Token);

        var scope = new OptionScope
        {
            MinStrike = Math.Floor(center) - 5,
            MaxStrike = Math.Ceiling(center) + 5,
            MinExpiryDays = 3,
            MaxExpiryDays = 7,
            Right = OptionRights.Calls,
        };

        IReadOnlyList<OptionQuote> quotes = await client.GetOptionPricesAsync(connection, "AAPL", scope, cts.Token);

        Assert.NotEmpty(quotes);
        Assert.All(quotes, q => Assert.Equal(OptionRight.Call, q.Right));
    }

    /// <summary>
    /// Owning-constructor <see cref="InteractiveBrokersProvider"/> retrieves quotes via
    /// <see cref="IOptionsProvider"/>, forwards market-data type, and disposes its own client.
    /// </summary>
    [IbIntegrationFact]
    public async Task InteractiveBrokersProvider_OwningCtor_RetrievesQuotesAndDisposes()
    {
        IbConnectionInfo providerConnection = Connection(40);
        IbConnectionInfo discoveryConnection = Connection(41);
        var provider = new InteractiveBrokersProvider(providerConnection)
        {
            OptionSnapshotMarketDataType = 4,
        };

        IReadOnlyList<OptionQuote> quotes;
        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90)))
        {
            using var discoveryClient = CreateDelayedClient();
            double center = await GetAaplCenterPriceAsync(discoveryClient, discoveryConnection, cts.Token);

            IOptionsProvider optionsProvider = provider;
            var scope = new OptionScope
            {
                MinStrike = Math.Floor(center) - 5,
                MaxStrike = Math.Ceiling(center) + 5,
                MinExpiryDays = 3,
                MaxExpiryDays = 7,
            };

            quotes = await optionsProvider.GetOptionPricesAsync("AAPL", scope, cts.Token);
        }

        Assert.NotEmpty(quotes);
        Assert.All(quotes, q => AssertBasicInvariants(q, "AAPL"));

        provider.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => provider.GetOptionPricesAsync("AAPL", new OptionScope { MinExpiryDays = 3, MaxExpiryDays = 10 }));
    }

    /// <summary>
    /// A pre-cancelled cancellation token aborts retrieval promptly with OperationCanceledException.
    /// </summary>
    [IbIntegrationFact]
    public async Task GetOptionPricesAsync_PreCancelledToken_ThrowsOperationCanceled()
    {
        IbConnectionInfo connection = Connection(29);
        using var client = CreateDelayedClient();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetOptionPricesAsync(connection, "AAPL", new OptionScope { MinExpiryDays = 3, MaxExpiryDays = 10 }, cts.Token));
    }

    /// <summary>
    /// Legacy constructor rejects option retrieval with InvalidOperationException (no live connection needed).
    /// </summary>
    [IbIntegrationFact]
    public async Task InteractiveBrokersProvider_LegacyCtor_ThrowsInvalidOperationException()
    {
        using var stub = new InteractiveBrokersClient();
        var provider = new InteractiveBrokersProvider(stub);

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetOptionPricesAsync("AAPL"));
    }

    private static int CalendarDte(DateTime expiry) => (expiry.Date - DateTime.UtcNow.Date).Days;

    private static void AssertBasicInvariants(OptionQuote quote, string symbol)
    {
        Assert.Equal(symbol, quote.Symbol);
        Assert.False(string.IsNullOrWhiteSpace(quote.ContractId));
        Assert.Matches("^[0-9]+$", quote.ContractId);
        Assert.True(quote.Strike > 0, $"Strike must be positive, was {quote.Strike}.");
        Assert.True(quote.Expiry.Date >= DateTime.UtcNow.Date, $"Expiry must not be in the past, was {quote.Expiry}.");
        Assert.True(
            quote.Bid is not null || quote.Ask is not null || quote.Last is not null,
            "At least one of Bid, Ask, Last must be non-null.");
        if (quote.Bid is not null)
        {
            Assert.True(quote.Bid >= 0, "Bid must never be negative.");
        }

        if (quote.Ask is not null)
        {
            Assert.True(quote.Ask >= 0, "Ask must never be negative.");
        }

        if (quote.Last is not null)
        {
            Assert.True(quote.Last >= 0, "Last must never be negative.");
        }
    }

    private static void AssertSorted(IReadOnlyList<OptionQuote> quotes)
    {
        for (int i = 1; i < quotes.Count; i++)
        {
            OptionQuote a = quotes[i - 1];
            OptionQuote b = quotes[i];
            int comparison = a.Expiry.CompareTo(b.Expiry);
            if (comparison == 0)
            {
                comparison = a.Strike.CompareTo(b.Strike);
            }

            if (comparison == 0)
            {
                comparison = a.Right.CompareTo(b.Right);
            }

            Assert.True(comparison <= 0, $"Quotes are not sorted at index {i}.");
        }
    }

    private IbConnectionInfo Connection(int clientIdOffset)
    {
        IbConnectionInfo info = _fixture.Config.ToConnectionInfo();
        return info with { ClientId = _fixture.Config.ClientId + clientIdOffset };
    }

    private InteractiveBrokersClient CreateDelayedClient()
    {
        return new InteractiveBrokersClient(_fixture.Config.ConnectTimeout)
        {
            OptionSnapshotMarketDataType = 4,
            SnapshotTimeoutMs = 8000,
            MaxConcurrentSnapshots = 12,
        };
    }

    private async Task<double> GetAaplCenterPriceAsync(InteractiveBrokersClient client, IbConnectionInfo connection, CancellationToken ct)
    {
        var stock = new Contract { Symbol = "AAPL", SecType = "STK", Exchange = "SMART", Currency = "USD" };

        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                IReadOnlyList<Candle> candles = await client.GetHistoricalCandlesAsync(connection, stock, DateTimeOffset.UtcNow.AddDays(-20), DateTimeOffset.UtcNow, ct);
                if (candles.Count > 0)
                {
                    return (double)candles[candles.Count - 1].Close;
                }

                await client.EnsureConnectedAsync(connection, ct);
                OptionSnapshot snap = await client.RequestOptionSnapshotAsync(950000 + attempt, stock, ct);
                double? snapPrice = snap.bid is { } b && snap.ask is { } a ? (b + a) / 2.0 : snap.bid ?? snap.ask ?? snap.last;
                if (snapPrice is > 0)
                {
                    return snapPrice.Value;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Transient connectivity or farm blip — retry below unless attempts exhausted.
            }

            if (attempt < 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }

        Assert.Fail("Could not determine an AAPL reference price after 3 attempts.");
        return 0;
    }
}
