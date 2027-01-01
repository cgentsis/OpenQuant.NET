using OpenQuant.Models;
using OpenQuant.Symbols;

namespace OpenQuant.Tests.Symbols;

public class CanonicalInstrumentTests
{
    private const string TestExpiration = "20260620";

    private static DateOnly Expiration => DateOnly.ParseExact(TestExpiration, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);

    // --- Null argument tests (must cast to avoid CS0122) ---
    [Fact]
    public void Constructor_Convenience_NullRoot_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new CanonicalInstrument((string)null!));
    }

    [Fact]
    public void Constructor_Composition_NullSymbol_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new CanonicalInstrument((CanonicalSymbol)null!));
    }

    // --- Convenience ctor tests (mirrors old CanonicalSymbol signature) ---
    [Fact]
    public void Constructor_Convenience_Stock_Defaults()
    {
        var instrument = new CanonicalInstrument("AAPL");

        Assert.Equal("AAPL", instrument.Root);
        Assert.Equal("AAPL", instrument.Symbol.Root);
        Assert.Equal(AssetClass.Stock, instrument.AssetClass);
        Assert.Null(instrument.Currency);
        Assert.Null(instrument.ExchangeMic);
        Assert.Null(instrument.Expiration);
        Assert.Null(instrument.Strike);
        Assert.Null(instrument.Right);
        Assert.Null(instrument.Multiplier);
    }

    [Fact]
    public void Constructor_Convenience_Stock_WithCurrencyAndMic()
    {
        var instrument = new CanonicalInstrument("AAPL", AssetClass.Stock, "USD", "XNYS");

        Assert.Equal("AAPL", instrument.Root);
        Assert.Equal("USD", instrument.Currency);
        Assert.Equal("XNYS", instrument.ExchangeMic);
        Assert.Equal(AssetClass.Stock, instrument.AssetClass);
    }

    [Fact]
    public void Constructor_Convenience_CrossCtor_Equality()
    {
        var a = new CanonicalInstrument(new CanonicalSymbol("AAPL", "USD", "XNYS"));
        var b = new CanonicalInstrument("AAPL", AssetClass.Stock, "USD", "XNYS");

        Assert.Equal(a, b);
    }

    // --- Composition ctor tests ---
    [Fact]
    public void Constructor_Composition_SymbolMatched()
    {
        var inputSymbol = new CanonicalSymbol("AAPL", "USD", "XNYS");
        var instrument = new CanonicalInstrument(inputSymbol);

        Assert.Same(inputSymbol, instrument.Symbol);
        Assert.Equal("AAPL", instrument.Root);
        Assert.Equal("USD", instrument.Currency);
        Assert.Equal("XNYS", instrument.ExchangeMic);
    }

    [Fact]
    public void Constructor_Composition_WithAssetClass()
    {
        var symbol = new CanonicalSymbol("AAPL", "USD", "XNYS");
        var instrument = new CanonicalInstrument(symbol, AssetClass.Stock);

        Assert.Equal(AssetClass.Stock, instrument.AssetClass);
    }

    [Fact]
    public void TickerSymbol_SharedAcrossInstruments_InstrumentsDifferByTerms()
    {
        var msft = new CanonicalSymbol("MSFT", "USD");

        var callInstrument = new CanonicalInstrument(
            msft,
            AssetClass.Option,
            Expiration,
            400m,
            OptionRight.Call);

        var putInstrument = new CanonicalInstrument(
            msft,
            AssetClass.Option,
            Expiration,
            400m,
            OptionRight.Put);

        Assert.Same(msft, callInstrument.Symbol);
        Assert.Same(msft, putInstrument.Symbol);
        Assert.NotEqual(callInstrument, putInstrument);
    }

    [Fact]
    public void Constructor_Composition_DifferentSymbol_EvaluateNotEqual()
    {
        var a = new CanonicalInstrument(new CanonicalSymbol("AAPL", "USD", "XNYS"));
        var b = new CanonicalInstrument(new CanonicalSymbol("AAPL", "EUR", "XNYS"));

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Constructor_Composition_DifferentAssetClass_EvaluateNotEqual()
    {
        var symbol = new CanonicalSymbol("AAPL", "USD", "XNYS");
        var a = new CanonicalInstrument(symbol, AssetClass.Stock);
        var b = new CanonicalInstrument(symbol, AssetClass.Index);

        Assert.NotEqual(a, b);
    }

    // --- Option validation ---
    [Fact]
    public void Constructor_OptionWithoutExpiration_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", AssetClass.Option, strike: 150m, right: OptionRight.Call));
    }

    [Fact]
    public void Constructor_OptionWithoutStrike_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, right: OptionRight.Call));
    }

    [Fact]
    public void Constructor_OptionWithZeroStrike_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 0m, right: OptionRight.Call));
    }

    [Fact]
    public void Constructor_OptionWithNegativeStrike_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: -1m, right: OptionRight.Call));
    }

    [Fact]
    public void Constructor_OptionWithoutRight_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m));
    }

    [Fact]
    public void Constructor_OptionWithAllRequiredFields_Succeeds()
    {
        var instrument = new CanonicalInstrument(
            "AAPL",
            AssetClass.Option,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Call);

        Assert.Equal("AAPL", instrument.Root);
        Assert.Equal(AssetClass.Option, instrument.AssetClass);
        Assert.Equal(Expiration, instrument.Expiration);
        Assert.Equal(150m, instrument.Strike);
        Assert.Equal(OptionRight.Call, instrument.Right);
    }

    [Fact]
    public void Constructor_OptionWithOptionalMultiplier_Succeeds()
    {
        var instrument = new CanonicalInstrument(
            "AAPL",
            AssetClass.Option,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Put,
            multiplier: "200");

        Assert.Equal("AAPL", instrument.Root);
        Assert.Equal(AssetClass.Option, instrument.AssetClass);
        Assert.Equal(Expiration, instrument.Expiration);
        Assert.Equal(150m, instrument.Strike);
        Assert.Equal(OptionRight.Put, instrument.Right);
        Assert.Equal("200", instrument.Multiplier);
    }

    [Fact]
    public void Constructor_OptionWithDefaultCurrency_Succeeds()
    {
        var instrument = new CanonicalInstrument(
            "AAPL",
            AssetClass.Option,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Call,
            currency: "USD");

        Assert.Equal("USD", instrument.Currency);
    }

    [Fact]
    public void Constructor_Option_Multiplier_ValidNumber_IsAccepted()
    {
        var instrument = new CanonicalInstrument(
            "AAPL",
            AssetClass.Option,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Call,
            multiplier: "50");

        Assert.Equal("50", instrument.Multiplier);
    }

    [Fact]
    public void Constructor_Option_Multiplier_Whitespace_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call, multiplier: " "));
    }

    [Fact]
    public void Constructor_Option_Multiplier_NonNumeric_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call, multiplier: "abc"));
    }

    [Fact]
    public void Constructor_Option_Multiplier_Zero_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call, multiplier: "0"));
    }

    [Fact]
    public void Constructor_Option_Multiplier_Negative_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call, multiplier: "-5"));
    }

    [Fact]
    public void Constructor_Option_Multiplier_WhitespaceTrimmed()
    {
        var instrument = new CanonicalInstrument(
            "AAPL",
            AssetClass.Option,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Call,
            multiplier: " 100 ");

        Assert.Equal("100", instrument.Multiplier);
    }

    [Fact]
    public void Constructor_Option_Multiplier_ThousandsSeparator_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call, multiplier: "1,000"));
    }

    [Fact]
    public void Constructor_Option_Multiplier_Decimal_Works()
    {
        var instrument = new CanonicalInstrument(
            "AAPL",
            AssetClass.Option,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Call,
            multiplier: "100.5");

        Assert.Equal("100.5", instrument.Multiplier);
    }

    // --- Future validation ---
    [Fact]
    public void Constructor_FutureWithoutExpiration_Succeeds()
    {
        var instrument = new CanonicalInstrument("ES", AssetClass.Future);

        Assert.Equal("ES", instrument.Root);
        Assert.Equal(AssetClass.Future, instrument.AssetClass);
        Assert.Null(instrument.Expiration);
    }

    [Fact]
    public void Constructor_FutureWithExpiration_Succeeds()
    {
        var instrument = new CanonicalInstrument(
            "ES",
            AssetClass.Future,
            expiration: Expiration);

        Assert.Equal("ES", instrument.Root);
        Assert.Equal(AssetClass.Future, instrument.AssetClass);
        Assert.Equal(Expiration, instrument.Expiration);
    }

    [Fact]
    public void Constructor_FutureWithCurrency_Succeeds()
    {
        var instrument = new CanonicalInstrument(
            "ES",
            AssetClass.Future,
            expiration: Expiration,
            currency: "USD");

        Assert.Equal("USD", instrument.Currency);
    }

    [Fact]
    public void Constructor_Future_Multiplier_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("ES", AssetClass.Future, multiplier: "50"));
    }

    [Fact]
    public void Constructor_Future_Strike_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("ES", AssetClass.Future, strike: 500m));
    }

    [Fact]
    public void Constructor_Future_Right_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("ES", AssetClass.Future, right: OptionRight.Call));
    }

    // --- Non-derivative rejection (Stock / Index) ---
    [Fact]
    public void Constructor_StockWithExpiration_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", expiration: Expiration));
    }

    [Fact]
    public void Constructor_StockWithStrike_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", strike: 150m));
    }

    [Fact]
    public void Constructor_StockWithRight_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", right: OptionRight.Call));
    }

    [Fact]
    public void Constructor_StockWithMultiplier_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", multiplier: "100"));
    }

    [Fact]
    public void Constructor_IndexWithExpiration_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("SPX", AssetClass.Index, expiration: Expiration));
    }

    // --- Forex validation ---
    [Fact]
    public void Constructor_Forex_DefaultCurrency_FromRootQuote()
    {
        var instrument = new CanonicalInstrument("EUR.USD", AssetClass.Forex);

        Assert.Equal("EUR.USD", instrument.Root);
        Assert.Equal("USD", instrument.Currency);
    }

    [Fact]
    public void Constructor_Crypto_DefaultCurrency_FromRootQuote()
    {
        var instrument = new CanonicalInstrument("BTC.USD", AssetClass.Crypto);

        Assert.Equal("BTC.USD", instrument.Root);
        Assert.Equal("USD", instrument.Currency);
    }

    [Fact]
    public void Constructor_Forex_ExplicitMatchingCurrency_Accepted()
    {
        var instrument = new CanonicalInstrument("EUR.USD", AssetClass.Forex, "USD");

        Assert.Equal("USD", instrument.Currency);
    }

    [Fact]
    public void Constructor_Forex_MismatchedCurrency_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("EUR.USD", AssetClass.Forex, "JPY"));
    }

    [Fact]
    public void Constructor_Crypto_MismatchedCurrency_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("BTC.USD", AssetClass.Crypto, "EUR"));
    }

    [Fact]
    public void Constructor_Forex_MalformedRoot_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalInstrument("EURUSD", AssetClass.Forex));
    }

    [Fact]
    public void Constructor_Forex_RootTrailingDot_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalInstrument("EUR.", AssetClass.Forex));
    }

    [Fact]
    public void Constructor_Forex_RootLeadingDot_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalInstrument(".USD", AssetClass.Forex));
    }

    [Fact]
    public void Constructor_Forex_RootInvalidQuoteLength_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalInstrument("EURO.USD", AssetClass.Forex));
    }

    [Fact]
    public void Constructor_Crypto_MalformedRoot_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalInstrument("BTCUSD", AssetClass.Crypto));
    }

    [Fact]
    public void Constructor_Crypto_RootTrailingDot_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalInstrument("BTC.", AssetClass.Crypto));
    }

    [Fact]
    public void Constructor_Crypto_RootLeadingDot_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalInstrument(".USD", AssetClass.Crypto));
    }

    [Fact]
    public void Constructor_Crypto_RootInvalidQuoteLength_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalInstrument("BTC.USDD", AssetClass.Crypto));
    }

    [Theory]
    [InlineData("DOGE.USD")]
    [InlineData("AVAX.USD")]
    [InlineData("MATIC.USD")]
    [InlineData("LINK.USD")]
    [InlineData("SHIB.USD")]
    public void Constructor_Crypto_MultiCharacterBase_IsAccepted(string root)
    {
        var instrument = new CanonicalInstrument(root, AssetClass.Crypto);

        Assert.Equal(AssetClass.Crypto, instrument.AssetClass);
        Assert.Equal(root, instrument.Root);
        Assert.Equal("USD", instrument.Currency);
        Assert.Equal("USD", instrument.Symbol.Currency);
    }

    [Fact]
    public void Constructor_Crypto_RootBaseTooLong_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalInstrument("ETHEREUM.USD", AssetClass.Crypto));
    }

    [Fact]
    public void Constructor_Crypto_RootBaseTooShort_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalInstrument("B.USD", AssetClass.Crypto));
    }

    [Fact]
    public void Constructor_Forex_ThreeLetterBaseRequired_ThrowsOnFourLetterBase()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalInstrument("DOGE.USD", AssetClass.Forex));
    }

    // Forex/Crypto currency normalization with case/whitespace
    [Fact]
    public void Constructor_Forex_LowercaseCurrency_Normalized()
    {
        var instrument = new CanonicalInstrument("EUR.USD", AssetClass.Forex, "usd");

        Assert.Equal("USD", instrument.Currency);
    }

    [Fact]
    public void Constructor_Forex_WhitespaceCurrency_Normalized()
    {
        var instrument = new CanonicalInstrument("EUR.USD", AssetClass.Forex, " USD ");

        Assert.Equal("USD", instrument.Currency);
    }

    [Fact]
    public void Constructor_Crypto_LowercaseCurrency_Normalized()
    {
        var instrument = new CanonicalInstrument("BTC.USD", AssetClass.Crypto, "usd");

        Assert.Equal("USD", instrument.Currency);
    }

    [Fact]
    public void Constructor_Crypto_WhitespaceCurrency_Normalized()
    {
        var instrument = new CanonicalInstrument("BTC.USD", AssetClass.Crypto, " USD ");

        Assert.Equal("USD", instrument.Currency);
    }

    // Forex/Crypto derivative rejection
    [Fact]
    public void Constructor_ForexWithStrike_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("EUR.USD", AssetClass.Forex, strike: 1.1m));
    }

    [Fact]
    public void Constructor_CryptoWithRight_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("BTC.USD", AssetClass.Crypto, right: OptionRight.Call));
    }

    [Fact]
    public void Constructor_ForexWithExpiration_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("EUR.USD", AssetClass.Forex, expiration: Expiration));
    }

    [Fact]
    public void Constructor_CryptoWithExpiration_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("BTC.USD", AssetClass.Crypto, expiration: Expiration));
    }

    [Fact]
    public void Constructor_ForexWithMultiplier_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("EUR.USD", AssetClass.Forex, multiplier: "100"));
    }

    [Fact]
    public void Constructor_CryptoWithMultiplier_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("BTC.USD", AssetClass.Crypto, multiplier: "100"));
    }

    // --- Undefined enum rejection ---
    [Fact]
    public void Constructor_UndefinedAssetClass_ThrowsArgumentException()
    {
        var invalidAssetClass = (AssetClass)99;

        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", invalidAssetClass));
    }

    [Fact]
    public void Constructor_UndefinedOptionRight_ThrowsArgumentException()
    {
        var invalidRight = (OptionRight)99;

        Assert.Throws<ArgumentException>(() =>
            new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: invalidRight));
    }

    // --- Composition & pass-through tests ---
    [Fact]
    public void Constructor_Composition_PassThroughRoot()
    {
        var symbol = new CanonicalSymbol("AAPL", "USD", "XNYS");
        var instrument = new CanonicalInstrument(symbol);

        Assert.Equal("AAPL", instrument.Root);
        Assert.Equal("AAPL", instrument.Symbol.Root);
    }

    [Fact]
    public void Constructor_Composition_PassThroughCurrency()
    {
        var symbol = new CanonicalSymbol("AAPL", "USD", "XNYS");
        var instrument = new CanonicalInstrument(symbol);

        Assert.Equal("USD", instrument.Currency);
        Assert.Equal("USD", instrument.Symbol.Currency);
    }

    [Fact]
    public void Constructor_Composition_PassThroughExchangeMic()
    {
        var symbol = new CanonicalSymbol("AAPL", "USD", "XNYS");
        var instrument = new CanonicalInstrument(symbol);

        Assert.Equal("XNYS", instrument.ExchangeMic);
        Assert.Equal("XNYS", instrument.Symbol.ExchangeMic);
    }

    [Fact]
    public void Constructor_Composition_ForexSymbolDefaultsCurrency()
    {
        var symbol = new CanonicalSymbol("EUR.USD");
        var instrument = new CanonicalInstrument(symbol, AssetClass.Forex);

        // Symbol.Currency should be defaulted to quote ("USD") by the composition ctor.
        Assert.Equal("USD", instrument.Symbol.Currency);
        Assert.Equal("USD", instrument.Currency);
    }

    // --- Record value equality ---
    [Fact]
    public void Constructor_EqualInstruments_EvaluateEqual()
    {
        var s1 = new CanonicalInstrument("AAPL", AssetClass.Stock, "USD", "XNYS");
        var s2 = new CanonicalInstrument("AAPL", AssetClass.Stock, "USD", "XNYS");

        Assert.Equal(s1, s2);
        Assert.True(s1 == s2);
        Assert.False(s1 != s2);
    }

    [Fact]
    public void Constructor_DifferentStrikes_EvaluateNotEqual()
    {
        var s1 = new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call);
        var s2 = new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 160m, right: OptionRight.Call);

        Assert.NotEqual(s1, s2);
    }

    [Fact]
    public void Constructor_DifferentExpirations_EvaluateNotEqual()
    {
        var s1 = new CanonicalInstrument("AAPL", AssetClass.Option, expiration: new DateOnly(2027, 6, 18), strike: 150m, right: OptionRight.Call);
        var s2 = new CanonicalInstrument("AAPL", AssetClass.Option, expiration: new DateOnly(2027, 6, 25), strike: 150m, right: OptionRight.Call);

        Assert.NotEqual(s1, s2);
    }

    [Fact]
    public void Constructor_DifferentMultipliers_EvaluateNotEqual()
    {
        var s1 = new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call, multiplier: "100");
        var s2 = new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call, multiplier: "50");

        Assert.NotEqual(s1, s2);
    }

    [Fact]
    public void Constructor_DifferentRights_EvaluateNotEqual()
    {
        var s1 = new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call);
        var s2 = new CanonicalInstrument("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Put);

        Assert.NotEqual(s1, s2);
    }

    [Fact]
    public void Constructor_HashCodeConsistentWithEquality()
    {
        var s1 = new CanonicalInstrument("AAPL", AssetClass.Stock, "USD", "XNYS");
        var s2 = new CanonicalInstrument("AAPL", AssetClass.Stock, "USD", "XNYS");

        Assert.Equal(s1.GetHashCode(), s2.GetHashCode());
    }
}
