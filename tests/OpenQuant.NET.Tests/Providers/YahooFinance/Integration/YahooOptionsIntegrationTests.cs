using OpenQuant;
using OpenQuant.Models;
using OpenQuant.Providers.YahooFinance;

namespace OpenQuant.Tests.Providers.YahooFinance.Integration;

[Trait("Category", "Integration")]
[Collection("YahooFinance")]
public sealed class YahooOptionsIntegrationTests
{
    private readonly IOptionsProvider _provider;

    public YahooOptionsIntegrationTests(YahooFinanceFixture fixture)
    {
        _provider = fixture.Provider;
    }

    [Fact]
    public async Task GetOptionPricesAsync_Unscoped_ReturnsValidQuotes()
    {
        var quotes = await _provider.GetOptionPricesAsync("AAPL");

        Assert.NotEmpty(quotes);

        var now = DateTime.UtcNow;

        foreach (var quote in quotes)
        {
            Assert.False(
                string.IsNullOrWhiteSpace(quote.ContractId),
                $"ContractId must not be empty or whitespace for strike {quote.Strike}.");
            Assert.True(
                quote.Strike > 0,
                $"Strike must be positive, got {quote.Strike}.");
            Assert.True(
                quote.Expiry.Date >= now.Date,
                $"Expiry date must not be before today, got {quote.Expiry}.");
            Assert.True(
                quote.Bid is not null || quote.Ask is not null || quote.Last is not null,
                $"At least one of Bid/Ask/Last must be non-null for {quote.ContractId}.");
        }
    }

    [Fact]
    public async Task GetOptionPricesAsync_Scoped_ReturnsQuotesWithinWindow()
    {
        // Step 1: fetch the unscoped chain to pick a resilient strike band.
        var allQuotes = await _provider.GetOptionPricesAsync("AAPL");

        Assert.NotEmpty(allQuotes);

        var now = DateTime.UtcNow;

        // Find a middle strike from the unscoped results and check if any quote
        // falls within the 1–10 DTE window.
        var strikes = allQuotes.Select(q => q.Strike).Distinct().OrderBy(s => s).ToList();
        var midStrike = strikes[strikes.Count / 2];
        var minStrike = midStrike - 5;
        var maxStrike = midStrike + 5;

        // Determine whether the unscoped chain has any quotes in the target DTE window.
        var inWindowQuotes = allQuotes
            .Where(q =>
            {
                var dte = (q.Expiry.Date - now.Date).Days;
                return dte >= 1 && dte <= 10
                    && q.Strike >= minStrike
                    && q.Strike <= maxStrike;
            })
            .ToList();

        // Only assert non-empty when the unscoped chain actually contains matching quotes.
        if (inWindowQuotes.Count == 0)
        {
            // No contracts in this narrow DTE window right now — nothing to assert.
            return;
        }

        // Step 2: call with the scoped filter.
        var scope = new OptionScope
        {
            MinStrike = minStrike,
            MaxStrike = maxStrike,
            MinExpiryDays = 1,
            MaxExpiryDays = 10,
        };

        var scopedQuotes = await _provider.GetOptionPricesAsync("AAPL", scope);

        Assert.NotEmpty(scopedQuotes);

        foreach (var quote in scopedQuotes)
        {
            var dte = (quote.Expiry.Date - now.Date).Days;

            Assert.True(
                quote.Strike >= minStrike && quote.Strike <= maxStrike,
                $"Strike {quote.Strike} must be in [{minStrike}, {maxStrike}].");
            Assert.True(
                dte >= 1 && dte <= 10,
                $"DTE {dte} must be in [1, 10].");
            Assert.False(
                string.IsNullOrWhiteSpace(quote.ContractId),
                $"ContractId must not be empty or whitespace for strike {quote.Strike}.");
            Assert.True(
                quote.Strike > 0,
                $"Strike must be positive, got {quote.Strike}.");
            Assert.True(
                quote.Bid is not null || quote.Ask is not null || quote.Last is not null,
                $"At least one of Bid/Ask/Last must be non-null for {quote.ContractId}.");
        }
    }

    [Fact]
    public async Task GetOptionPricesAsync_ImpossibleScope_ReturnsEmptyList()
    {
        var scope = new OptionScope
        {
            MinExpiryDays = 10000,
        };

        var quotes = await _provider.GetOptionPricesAsync("AAPL", scope);

        Assert.Empty(quotes);
    }
}
