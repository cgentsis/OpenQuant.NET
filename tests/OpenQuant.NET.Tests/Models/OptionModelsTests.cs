using OpenQuant.Models;

namespace OpenQuant.Tests.Models;

public sealed class OptionModelsTests
{
    [Fact]
    public void OptionRights_All_Equals_Calls_Or_Puts()
    {
        Assert.Equal(OptionRights.Calls | OptionRights.Puts, OptionRights.All);
    }

    [Fact]
    public void OptionRights_None_HasZeroValue()
    {
        Assert.Equal(0, (int)OptionRights.None);
    }

    [Fact]
    public void OptionRights_Calls_And_Puts_Are_Mutually_Exclusive()
    {
        Assert.Equal(OptionRights.None, OptionRights.Calls & OptionRights.Puts);
    }

    [Fact]
    public void OptionScope_DefaultRight_Is_All()
    {
        var scope = new OptionScope();
        Assert.Equal(OptionRights.All, scope.Right);
    }

    [Fact]
    public void OptionScope_InitOnlyProperties_Are_Immutable()
    {
        var scope = new OptionScope { MinStrike = 100.0 };
        Assert.Equal(100.0, scope.MinStrike);

        var updated = scope with { MaxStrike = 200.0 };
        Assert.Equal(100.0, updated.MinStrike);
        Assert.Equal(200.0, updated.MaxStrike);
    }

    [Fact]
    public void OptionQuote_Constructs_With_Null_Prices()
    {
        var quote = new OptionQuote(
            symbol: "AAPL",
            contractId: "29398425",
            strike: 190.0,
            expiry: new DateTime(2027, 1, 15, 6, 0, 0, DateTimeKind.Utc),
            right: OptionRight.Call,
            bid: null,
            ask: null,
            last: null);

        Assert.Equal("AAPL", quote.Symbol);
        Assert.Equal("29398425", quote.ContractId);
        Assert.Equal(190.0, quote.Strike);
        Assert.Equal(new DateTime(2027, 1, 15, 6, 0, 0, DateTimeKind.Utc), quote.Expiry);
        Assert.Equal(OptionRight.Call, quote.Right);
        Assert.Null(quote.Bid);
        Assert.Null(quote.Ask);
        Assert.Null(quote.Last);
    }

    [Fact]
    public void OptionQuote_Constructs_With_Full_Prices()
    {
        var quote = new OptionQuote(
            symbol: "SPY",
            contractId: "567890",
            strike: 450.0,
            expiry: new DateTime(2026, 6, 18, 6, 0, 0, DateTimeKind.Utc),
            right: OptionRight.Put,
            bid: 12.30,
            ask: 12.50,
            last: 12.40);

        Assert.Equal("SPY", quote.Symbol);
        Assert.Equal("567890", quote.ContractId);
        Assert.Equal(450.0, quote.Strike);
        Assert.Equal(new DateTime(2026, 6, 18, 6, 0, 0, DateTimeKind.Utc), quote.Expiry);
        Assert.Equal(OptionRight.Put, quote.Right);
        Assert.Equal(12.30, quote.Bid);
        Assert.Equal(12.50, quote.Ask);
        Assert.Equal(12.40, quote.Last);
    }

    [Fact]
    public void OptionQuote_Record_Equality_Works()
    {
        var q1 = new OptionQuote("AAPL", "1", 100.0, new DateTime(2027, 1, 15, 6, 0, 0, DateTimeKind.Utc), OptionRight.Call, 5.0, 5.2, 5.1);
        var q2 = new OptionQuote("AAPL", "1", 100.0, new DateTime(2027, 1, 15, 6, 0, 0, DateTimeKind.Utc), OptionRight.Call, 5.0, 5.2, 5.1);
        var q3 = new OptionQuote("AAPL", "2", 100.0, new DateTime(2027, 1, 15, 6, 0, 0, DateTimeKind.Utc), OptionRight.Call, 5.0, 5.2, 5.1);

        Assert.Equal(q1, q2);
        Assert.NotEqual(q1, q3);
    }
}
