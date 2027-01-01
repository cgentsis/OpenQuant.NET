using OpenQuant.Models;
using OpenQuant.Symbols;

namespace OpenQuant.Tests.Symbols;

public class CanonicalSymbolTests
{
    private const string TestExpiration = "20260620";

    private static DateOnly Expiration => DateOnly.ParseExact(TestExpiration, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void Constructor_TrimsAndUppercasesRoot()
    {
        var symbol = new CanonicalSymbol("  brk.b  ");

        Assert.Equal("BRK.B", symbol.Root);
    }

    [Fact]
    public void Constructor_PreservesDotForClassShares()
    {
        var symbol = new CanonicalSymbol("brk.b");

        Assert.Equal("BRK.B", symbol.Root);
    }

    [Fact]
    public void Constructor_RootWithMixedCase_IsNormalized()
    {
        var symbol = new CanonicalSymbol("aApL");

        Assert.Equal("AAPL", symbol.Root);
    }

    // Root validation
    [Fact]
    public void Constructor_NullRoot_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new CanonicalSymbol(null!));
    }

    [Fact]
    public void Constructor_EmptyRoot_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol(string.Empty));
    }

    [Fact]
    public void Constructor_WhitespaceRoot_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("   "));
    }

    [Fact]
    public void Constructor_RootWithInternalWhitespace_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("AB CD"));
    }

    [Fact]
    public void Constructor_RootWithTabs_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("AB\tCD"));
    }

    [Fact]
    public void Constructor_RootWithNewlines_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("AB\nCD"));
    }

    // Currency validation
    [Fact]
    public void Constructor_NormalizesCurrency()
    {
        var symbol = new CanonicalSymbol("AAPL", currency: " usd ");

        Assert.Equal("USD", symbol.Currency);
    }

    [Fact]
    public void Constructor_InvalidCurrency_TooShort_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("AAPL", currency: "US"));
    }

    [Fact]
    public void Constructor_InvalidCurrency_TooLong_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("AAPL", currency: "USDX"));
    }

    [Fact]
    public void Constructor_InvalidCurrency_NonLetters_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("AAPL", currency: "US1"));
    }

    [Fact]
    public void Constructor_InvalidCurrency_DigitsOnly_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("AAPL", currency: "123"));
    }

    [Fact]
    public void Constructor_ValidCurrency_IsAccepted()
    {
        var symbol = new CanonicalSymbol("AAPL", currency: "USD");

        Assert.Equal("USD", symbol.Currency);
    }

    // Exchange MIC validation
    [Fact]
    public void Constructor_NormalizesExchangeMic()
    {
        var symbol = new CanonicalSymbol("AAPL", exchangeMic: " xnys ");

        Assert.Equal("XNYS", symbol.ExchangeMic);
    }

    [Fact]
    public void Constructor_InvalidMic_TooShort_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("AAPL", exchangeMic: "XNY"));
    }

    [Fact]
    public void Constructor_InvalidMic_TooLong_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("AAPL", exchangeMic: "XNYSX"));
    }

    [Fact]
    public void Constructor_InvalidMic_NonAlphanumeric_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("AAPL", exchangeMic: "XY!S"));
    }

    [Fact]
    public void Constructor_ValidMic_IsAccepted()
    {
        var symbol = new CanonicalSymbol("AAPL", exchangeMic: "XNYS");

        Assert.Equal("XNYS", symbol.ExchangeMic);
    }

    [Fact]
    public void Constructor_ValidMicWithDigits_IsAccepted()
    {
        var symbol = new CanonicalSymbol("AAPL", exchangeMic: "X1NS");

        Assert.Equal("X1NS", symbol.ExchangeMic);
    }

    // Option requirements
    [Fact]
    public void Constructor_OptionWithoutExpiration_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", AssetClass.Option, strike: 150m, right: OptionRight.Call));
    }

    [Fact]
    public void Constructor_OptionWithoutStrike_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, right: OptionRight.Call));
    }

    [Fact]
    public void Constructor_OptionWithZeroStrike_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: 0m, right: OptionRight.Call));
    }

    [Fact]
    public void Constructor_OptionWithNegativeStrike_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: -1m, right: OptionRight.Call));
    }

    [Fact]
    public void Constructor_OptionWithoutRight_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m));
    }

    [Fact]
    public void Constructor_OptionWithAllRequiredFields_Succeeds()
    {
        var symbol = new CanonicalSymbol(
            "AAPL",
            AssetClass.Option,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Call);

        Assert.Equal("AAPL", symbol.Root);
        Assert.Equal(AssetClass.Option, symbol.AssetClass);
        Assert.Equal(Expiration, symbol.Expiration);
        Assert.Equal(150m, symbol.Strike);
        Assert.Equal(OptionRight.Call, symbol.Right);
    }

    [Fact]
    public void Constructor_OptionWithOptionalMultiplier_Succeeds()
    {
        var symbol = new CanonicalSymbol(
            "AAPL",
            AssetClass.Option,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Put,
            multiplier: "200");

        Assert.Equal("AAPL", symbol.Root);
        Assert.Equal(AssetClass.Option, symbol.AssetClass);
        Assert.Equal(Expiration, symbol.Expiration);
        Assert.Equal(150m, symbol.Strike);
        Assert.Equal(OptionRight.Put, symbol.Right);
        Assert.Equal("200", symbol.Multiplier);
    }

    [Fact]
    public void Constructor_OptionWithDefaultCurrency_Succeeds()
    {
        var symbol = new CanonicalSymbol(
            "AAPL",
            AssetClass.Option,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Call,
            currency: "USD");

        Assert.Equal("USD", symbol.Currency);
    }

    // Future requirements
    [Fact]
    public void Constructor_FutureWithoutExpiration_Succeeds()
    {
        var symbol = new CanonicalSymbol("ES", AssetClass.Future);

        Assert.Equal("ES", symbol.Root);
        Assert.Equal(AssetClass.Future, symbol.AssetClass);
        Assert.Null(symbol.Expiration);
    }

    [Fact]
    public void Constructor_FutureWithExpiration_Succeeds()
    {
        var symbol = new CanonicalSymbol(
            "ES",
            AssetClass.Future,
            expiration: Expiration);

        Assert.Equal("ES", symbol.Root);
        Assert.Equal(AssetClass.Future, symbol.AssetClass);
        Assert.Equal(Expiration, symbol.Expiration);
    }

    [Fact]
    public void Constructor_FutureWithCurrency_Succeeds()
    {
        var symbol = new CanonicalSymbol(
            "ES",
            AssetClass.Future,
            expiration: Expiration,
            currency: "USD");

        Assert.Equal("USD", symbol.Currency);
    }

    // Non-derivative rejection
    [Fact]
    public void Constructor_StockWithExpiration_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", expiration: Expiration));
    }

    [Fact]
    public void Constructor_StockWithStrike_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", strike: 150m));
    }

    [Fact]
    public void Constructor_StockWithRight_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", right: OptionRight.Call));
    }

    [Fact]
    public void Constructor_StockWithMultiplier_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", multiplier: "100"));
    }

    [Fact]
    public void Constructor_IndexWithExpiration_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("SPX", AssetClass.Index, expiration: Expiration));
    }

    [Fact]
    public void Constructor_ForexWithStrike_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("EUR.USD", AssetClass.Forex, strike: 1.1m));
    }

    [Fact]
    public void Constructor_CryptoWithRight_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("BTC.USD", AssetClass.Crypto, right: OptionRight.Call));
    }

    // Undefined enum values
    [Fact]
    public void Constructor_UndefinedAssetClass_ThrowsArgumentException()
    {
        var invalidAssetClass = (AssetClass)99;

        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", invalidAssetClass));
    }

    [Fact]
    public void Constructor_UndefinedOptionRight_ThrowsArgumentException()
    {
        var invalidRight = (OptionRight)99;

        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: invalidRight));
    }

    // Record value equality
    [Fact]
    public void Constructor_EqualSymbols_EvaluateEqual()
    {
        var s1 = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
        var s2 = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");

        Assert.Equal(s1, s2);
        Assert.True(s1 == s2);
        Assert.False(s1 != s2);
    }

    [Fact]
    public void Constructor_DifferentRoots_EvaluateNotEqual()
    {
        var s1 = new CanonicalSymbol("AAPL");
        var s2 = new CanonicalSymbol("GOOG");

        Assert.NotEqual(s1, s2);
    }

    [Fact]
    public void Constructor_DifferentAssetClasses_EvaluateNotEqual()
    {
        var s1 = new CanonicalSymbol("SPX", AssetClass.Index);
        var s2 = new CanonicalSymbol("SPX", AssetClass.Stock);

        Assert.NotEqual(s1, s2);
    }

    [Fact]
    public void Constructor_DifferentCurrencies_EvaluateNotEqual()
    {
        var s1 = new CanonicalSymbol("AAPL", currency: "USD");
        var s2 = new CanonicalSymbol("AAPL", currency: "EUR");

        Assert.NotEqual(s1, s2);
    }

    [Fact]
    public void Constructor_DifferentExchangeMics_EvaluateNotEqual()
    {
        var s1 = new CanonicalSymbol("AAPL", exchangeMic: "XNYS");
        var s2 = new CanonicalSymbol("AAPL", exchangeMic: "XNAS");

        Assert.NotEqual(s1, s2);
    }

    [Fact]
    public void Constructor_DifferentExpirations_EvaluateNotEqual()
    {
        var s1 = new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call);
        var s2 = new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration.AddDays(1), strike: 150m, right: OptionRight.Call);

        Assert.NotEqual(s1, s2);
    }

    [Fact]
    public void Constructor_DifferentStrikes_EvaluateNotEqual()
    {
        var s1 = new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call);
        var s2 = new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: 160m, right: OptionRight.Call);

        Assert.NotEqual(s1, s2);
    }

    [Fact]
    public void Constructor_DifferentRights_EvaluateNotEqual()
    {
        var s1 = new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call);
        var s2 = new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Put);

        Assert.NotEqual(s1, s2);
    }

    [Fact]
    public void Constructor_NullAndNonNullProperties_EvaluateNotEqual()
    {
        var s1 = new CanonicalSymbol("AAPL", currency: "USD");
        var s2 = new CanonicalSymbol("AAPL");

        Assert.NotEqual(s1, s2);
    }

    [Fact]
    public void Constructor_HashCodeConsistentWithEquality()
    {
        var s1 = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");
        var s2 = new CanonicalSymbol("AAPL", AssetClass.Stock, "USD", "XNYS");

        Assert.Equal(s1.GetHashCode(), s2.GetHashCode());
    }

    // SymbolTranslationException
    [Fact]
    public void SymbolTranslationException_DefaultSymbol_IsNull()
    {
        var ex = new SymbolTranslationException("test message");

        Assert.Null(ex.Symbol);
    }

    [Fact]
    public void SymbolTranslationException_WithSymbol_ReturnsSymbol()
    {
        var ex = new SymbolTranslationException("test message", "AAPL");

        Assert.Equal("AAPL", ex.Symbol);
    }

    [Fact]
    public void SymbolTranslationException_WithInnerException_ReturnsInnerException()
    {
        var inner = new InvalidOperationException("inner");
        var ex = new SymbolTranslationException("test message", innerException: inner);

        Assert.Same(inner, ex.InnerException);
    }

    [Fact]
    public void SymbolTranslationException_Message_IsSet()
    {
        var ex = new SymbolTranslationException("test message");

        Assert.Equal("test message", ex.Message);
    }

    [Fact]
    public void SymbolTranslationException_AllParametersSet_ReturnsAllProperties()
    {
        var inner = new InvalidOperationException("inner");
        var ex = new SymbolTranslationException("translation failed", "AAPL", inner);

        Assert.Equal("translation failed", ex.Message);
        Assert.Equal("AAPL", ex.Symbol);
        Assert.Same(inner, ex.InnerException);
    }

    // Finding 12: Multiplier validation
    [Fact]
    public void Constructor_Option_Multiplier_ValidNumber_IsAccepted()
    {
        var symbol = new CanonicalSymbol(
            "AAPL",
            AssetClass.Option,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Call,
            multiplier: "50");

        Assert.Equal("50", symbol.Multiplier);
    }

    [Fact]
    public void Constructor_Option_Multiplier_Whitespace_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call, multiplier: " "));
    }

    [Fact]
    public void Constructor_Option_Multiplier_NonNumeric_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call, multiplier: "abc"));
    }

    [Fact]
    public void Constructor_Option_Multiplier_Zero_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call, multiplier: "0"));
    }

    [Fact]
    public void Constructor_Option_Multiplier_Negative_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call, multiplier: "-5"));
    }

    [Fact]
    public void Constructor_Option_Multiplier_WhitespaceTrimmed()
    {
        var symbol = new CanonicalSymbol(
            "AAPL",
            AssetClass.Option,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Call,
            multiplier: " 100 ");

        Assert.Equal("100", symbol.Multiplier);
    }

    [Fact]
    public void Constructor_Option_Multiplier_ThousandsSeparator_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("AAPL", AssetClass.Option, expiration: Expiration, strike: 150m, right: OptionRight.Call, multiplier: "1,000"));
    }

    [Fact]
    public void Constructor_Option_Multiplier_Decimal_Works()
    {
        var symbol = new CanonicalSymbol(
            "AAPL",
            AssetClass.Option,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Call,
            multiplier: "100.5");

        Assert.Equal("100.5", symbol.Multiplier);
    }

    [Fact]
    public void Constructor_Future_Multiplier_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("ES", AssetClass.Future, multiplier: "50"));
    }

    // Finding 6: Forex/Crypto root validation
    [Fact]
    public void Constructor_Forex_DefaultCurrency_FromRootQuote()
    {
        var symbol = new CanonicalSymbol("EUR.USD", AssetClass.Forex);

        Assert.Equal("EUR.USD", symbol.Root);
        Assert.Equal("USD", symbol.Currency);
    }

    [Fact]
    public void Constructor_Crypto_DefaultCurrency_FromRootQuote()
    {
        var symbol = new CanonicalSymbol("BTC.USD", AssetClass.Crypto);

        Assert.Equal("BTC.USD", symbol.Root);
        Assert.Equal("USD", symbol.Currency);
    }

    [Fact]
    public void Constructor_Forex_ExplicitMatchingCurrency_Accepted()
    {
        var symbol = new CanonicalSymbol("EUR.USD", AssetClass.Forex, "USD");

        Assert.Equal("USD", symbol.Currency);
    }

    [Fact]
    public void Constructor_Forex_MismatchedCurrency_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("EUR.USD", AssetClass.Forex, "JPY"));
    }

    [Fact]
    public void Constructor_Crypto_MismatchedCurrency_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new CanonicalSymbol("BTC.USD", AssetClass.Crypto, "EUR"));
    }

    [Fact]
    public void Constructor_Forex_MalformedRoot_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("EURUSD", AssetClass.Forex));
    }

    [Fact]
    public void Constructor_Forex_RootTrailingDot_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("EUR.", AssetClass.Forex));
    }

    [Fact]
    public void Constructor_Forex_RootLeadingDot_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol(".USD", AssetClass.Forex));
    }

    [Fact]
    public void Constructor_Forex_RootInvalidQuoteLength_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("EURO.USD", AssetClass.Forex));
    }

    [Fact]
    public void Constructor_Crypto_MalformedRoot_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("BTCUSD", AssetClass.Crypto));
    }

    [Fact]
    public void Constructor_Crypto_RootTrailingDot_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("BTC.", AssetClass.Crypto));
    }

    [Fact]
    public void Constructor_Crypto_RootLeadingDot_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol(".USD", AssetClass.Crypto));
    }

    [Fact]
    public void Constructor_Crypto_RootInvalidQuoteLength_Throws()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalSymbol("ETHEREUM.USD", AssetClass.Crypto));
    }

    // L2: Forex/Crypto currency normalization with case/whitespace
    [Fact]
    public void Constructor_Forex_LowercaseCurrency_Normalized()
    {
        var symbol = new CanonicalSymbol("EUR.USD", AssetClass.Forex, "usd");

        Assert.Equal("USD", symbol.Currency);
    }

    [Fact]
    public void Constructor_Forex_WhitespaceCurrency_Normalized()
    {
        var symbol = new CanonicalSymbol("EUR.USD", AssetClass.Forex, " USD ");

        Assert.Equal("USD", symbol.Currency);
    }

    [Fact]
    public void Constructor_Crypto_LowercaseCurrency_Normalized()
    {
        var symbol = new CanonicalSymbol("BTC.USD", AssetClass.Crypto, "usd");

        Assert.Equal("USD", symbol.Currency);
    }

    [Fact]
    public void Constructor_Crypto_WhitespaceCurrency_Normalized()
    {
        var symbol = new CanonicalSymbol("BTC.USD", AssetClass.Crypto, " USD ");

        Assert.Equal("USD", symbol.Currency);
    }
}
