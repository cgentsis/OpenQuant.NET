using System;
using OpenQuant.Models;

using Xunit;

namespace OpenQuant.Tests.Models;

public class OptionQuoteComparerTests
{
    private static readonly OptionQuoteComparer Comparer = OptionQuoteComparer.Default;

    [Fact]
    public void Compare_ExpiryOrdering_ReturnsCorrectOrder()
    {
        var earlier = CreateQuote(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), 100, OptionRight.Call);
        var later = CreateQuote(new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), 100, OptionRight.Call);

        Assert.True(Comparer.Compare(earlier, later) < 0);
        Assert.True(Comparer.Compare(later, earlier) > 0);
    }

    [Fact]
    public void Compare_StrikeTiebreak_ReturnsCorrectOrder()
    {
        var lowerStrike = CreateQuote(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), 95, OptionRight.Call);
        var higherStrike = CreateQuote(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), 105, OptionRight.Call);

        Assert.True(Comparer.Compare(lowerStrike, higherStrike) < 0);
        Assert.True(Comparer.Compare(higherStrike, lowerStrike) > 0);
    }

    [Fact]
    public void Compare_RightTiebreak_CallBeforePut()
    {
        var call = CreateQuote(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), 100, OptionRight.Call);
        var put = CreateQuote(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), 100, OptionRight.Put);

        Assert.True(Comparer.Compare(call, put) < 0);
        Assert.True(Comparer.Compare(put, call) > 0);
    }

    [Fact]
    public void Compare_EqualQuotes_ReturnsZero()
    {
        var a = CreateQuote(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), 100, OptionRight.Call);
        var b = CreateQuote(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), 100, OptionRight.Call);

        Assert.Equal(0, Comparer.Compare(a, b));
    }

    [Fact]
    public void Compare_NullFirst_ReturnsNegative()
    {
        var b = CreateQuote(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), 100, OptionRight.Call);
        Assert.True(Comparer.Compare(null!, b) < 0);
    }

    [Fact]
    public void Compare_NullSecond_ReturnsPositive()
    {
        var a = CreateQuote(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), 100, OptionRight.Call);
        Assert.True(Comparer.Compare(a, null!) > 0);
    }

    [Fact]
    public void Compare_BothNull_ReturnsZero()
    {
        Assert.Equal(0, Comparer.Compare(null!, null!));
    }

    [Fact]
    public void Compare_FullChain_ExpiryThenStrikeThenRight()
    {
        var quotes = new[]
        {
            CreateQuote(new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), 105, OptionRight.Put),
            CreateQuote(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), 100, OptionRight.Put),
            CreateQuote(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), 100, OptionRight.Call),
            CreateQuote(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), 95, OptionRight.Call),
            CreateQuote(new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), 105, OptionRight.Call),
        };

        Array.Sort(quotes, Comparer);

        // Expected order:
        // 1. 2026-01-02, strike 95, Call
        // 2. 2026-01-02, strike 100, Call
        // 3. 2026-01-02, strike 100, Put
        // 4. 2026-01-15, strike 105, Call
        // 5. 2026-01-15, strike 105, Put
        Assert.Equal(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), quotes[0].Expiry);
        Assert.Equal(95.0, quotes[0].Strike);
        Assert.Equal(OptionRight.Call, quotes[0].Right);

        Assert.Equal(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), quotes[1].Expiry);
        Assert.Equal(100.0, quotes[1].Strike);
        Assert.Equal(OptionRight.Call, quotes[1].Right);

        Assert.Equal(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), quotes[2].Expiry);
        Assert.Equal(100.0, quotes[2].Strike);
        Assert.Equal(OptionRight.Put, quotes[2].Right);

        Assert.Equal(new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), quotes[3].Expiry);
        Assert.Equal(105.0, quotes[3].Strike);
        Assert.Equal(OptionRight.Call, quotes[3].Right);

        Assert.Equal(new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), quotes[4].Expiry);
        Assert.Equal(105.0, quotes[4].Strike);
        Assert.Equal(OptionRight.Put, quotes[4].Right);
    }

    private static OptionQuote CreateQuote(
        DateTime expiry,
        double strike,
        OptionRight right,
        string symbol = "AAPL")
    {
        return new OptionQuote(symbol, "0", strike, expiry, right, 1.0, 1.2, 1.1);
    }
}
