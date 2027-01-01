using IBApi;
using OpenQuant.Models;
using OpenQuant.Symbols;

namespace OpenQuant.Tests.Symbols;

public class DefaultSymbolTranslatorTests
{
    private const string TestExpiration = "20260620";

    private readonly DefaultSymbolTranslator _translator = DefaultSymbolTranslator.Instance;

    private static DateOnly Expiration => DateOnly.ParseExact(TestExpiration, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);

    // Singleton
    [Fact]
    public void Instance_ReturnsSameInstance()
    {
        var instance1 = DefaultSymbolTranslator.Instance;
        var instance2 = DefaultSymbolTranslator.Instance;

        Assert.Same(instance1, instance2);
    }

    [Fact]
    public void Constructor_CreatesNewInstance()
    {
        var instance = new DefaultSymbolTranslator();

        Assert.NotNull(instance);
    }

    // Null argument handling
    [Fact]
    public void ToYahooSymbol_NullInstrument_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => _translator.ToYahooSymbol(null!));
    }

    [Fact]
    public void FromYahooSymbol_NullSymbol_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => _translator.FromYahooSymbol(null!));
    }

    [Fact]
    public void ToIbContract_NullInstrument_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => _translator.ToIbContract(null!));
    }

    [Fact]
    public void FromIbContract_NullContract_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => _translator.FromIbContract(null!));
    }

    // US Stocks - ToYahooSymbol
    [Theory]
    [InlineData("AAPL", "AAPL")]
    [InlineData("BRK.B", "BRK-B")]
    [InlineData("GOOGL", "GOOGL")]
    [InlineData("MSFT", "MSFT")]
    public void ToYahooSymbol_Stock_ReturnsCorrectTicker(string root, string expectedYahoo)
    {
        var symbol = new CanonicalInstrument(root);

        var result = _translator.ToYahooSymbol(symbol);

        Assert.Equal(expectedYahoo, result);
    }

    [Fact]
    public void ToYahooSymbol_Stock_ClassShare_DashSeparated()
    {
        var symbol = new CanonicalInstrument("BRK.B");

        var result = _translator.ToYahooSymbol(symbol);

        Assert.Equal("BRK-B", result);
    }

    [Fact]
    public void ToYahooSymbol_Stock_ClassShareMultipleDots()
    {
        var symbol = new CanonicalInstrument("A.B.C");

        var result = _translator.ToYahooSymbol(symbol);

        Assert.Equal("A-B-C", result);
    }

    // US Stocks - FromYahooSymbol
    [Theory]
    [InlineData("AAPL", "AAPL")]
    [InlineData("GOOGL", "GOOGL")]
    [InlineData("MSFT", "MSFT")]
    [InlineData("BRK-B", "BRK.B")]
    [InlineData("A-B-C", "A.B.C")]
    [InlineData("BRKB", "BRKB")]
    [InlineData("ABC", "ABC")]
    public void FromYahooSymbol_Stock_ReturnsCanonicalSymbol(string yahooTicker, string expectedRoot)
    {
        var result = _translator.FromYahooSymbol(yahooTicker);

        Assert.Equal(expectedRoot, result.Root);
        Assert.Equal(AssetClass.Stock, result.AssetClass);
    }

    [Fact]
    public void FromYahooSymbol_Stock_ClassShareTrailingLowercase_ParsesToCanonicalRoot()
    {
        var result = _translator.FromYahooSymbol("BRK-b");

        Assert.Equal(AssetClass.Stock, result.AssetClass);
        Assert.Equal("BRK.B", result.Root);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public void FromYahooSymbol_Stock_ClassShareMultiLetterTrailing_Throws()
    {
        Assert.Throws<SymbolTranslationException>(() => _translator.FromYahooSymbol("BRK-AB"));
    }

    // US Stocks - Round-trip
    [Theory]
    [InlineData("AAPL")]
    [InlineData("BRK.B")]
    [InlineData("GOOGL")]
    [InlineData("MSFT")]
    public void RoundTrip_Stock_Yahoo(string root)
    {
        var canonical = new CanonicalInstrument(root, currency: "USD", exchangeMic: null);
        var yahoo = _translator.ToYahooSymbol(canonical);
        var restored = _translator.FromYahooSymbol(yahoo);

        Assert.Equal(canonical, restored);
    }

    [Theory]
    [InlineData("AAPL")]
    [InlineData("BRK.B")]
    public void RoundTrip_Stock_IB(string root)
    {
        var canonical = new CanonicalInstrument(root, currency: "USD", exchangeMic: null);
        var contract = _translator.ToIbContract(canonical);
        var restored = _translator.FromIbContract(contract);

        Assert.Equal(canonical, restored);
    }

    // US Stocks - IB Contract
    [Theory]
    [InlineData("AAPL", "AAPL", "AAPL", "STK", "USD", "SMART")]
    [InlineData("BRK.B", "BRK B", "BRK.B", "STK", "USD", "SMART")]
    public void ToIbContract_Stock(string root, string expectedSymbol, string expectedRoot, string expectedSecType, string expectedCurrency, string expectedExchange)
    {
        var symbol = new CanonicalInstrument(root);

        var contract = _translator.ToIbContract(symbol);

        Assert.Equal(expectedSymbol, contract.Symbol);
        Assert.Equal(expectedSecType, contract.SecType);
        Assert.Equal(expectedCurrency, contract.Currency);
        Assert.Equal(expectedExchange, contract.Exchange);
        Assert.Equal(expectedRoot, _translator.FromIbContract(contract).Root);
    }

    [Fact]
    public void ToIbContract_Stock_ClassShare_SymbolHasSpace()
    {
        var symbol = new CanonicalInstrument("BRK.B");

        var contract = _translator.ToIbContract(symbol);

        Assert.Equal("BRK B", contract.Symbol);
    }

    [Fact]
    public void FromIbContract_Stock_ClassShare_ReturnsDotInRoot()
    {
        var contract = new Contract
        {
            Symbol = "BRK B",
            SecType = "STK",
            Currency = "USD",
            Exchange = "SMART",
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal("BRK.B", result.Root);
        Assert.Equal(AssetClass.Stock, result.AssetClass);
    }

    [Fact]
    public void FromIbContract_Stock_MultiDotClassShare()
    {
        var contract = new Contract
        {
            Symbol = "A B C",
            SecType = "STK",
            Currency = "USD",
            Exchange = "SMART",
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal("A.B.C", result.Root);
    }

    [Fact]
    public void FromIbContract_Stock_MultiTokenSpace_Throws()
    {
        var contract = new Contract
        {
            Symbol = "ABC DEF GHI",
            SecType = "STK",
            Currency = "USD",
            Exchange = "SMART",
        };

        Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
    }

    [Fact]
    public void FromIbContract_Stock_ClassShareWithTrailingSpace_ReturnsCanonicalDot()
    {
        var contract = new Contract
        {
            Symbol = "BRK B ",
            SecType = "STK",
            Currency = "USD",
            Exchange = "SMART",
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal("BRK.B", result.Root);
        Assert.Equal(AssetClass.Stock, result.AssetClass);
    }

    // International Equities - ToYahooSymbol
    [Theory]
    [InlineData("7203", "XTKS", "7203.T")]
    [InlineData("SAP", "XETR", "SAP.DE")]
    [InlineData("BP", "XLON", "BP.L")]
    [InlineData("CNQ", "XTOR", "CNQ.TO")]
    [InlineData("BHP", "XASX", "BHP.AX")]
    [InlineData("005930", "XHKG", "005930.HK")]
    [InlineData("OR", "XPAR", "OR.PA")]
    [InlineData("NESN", "XSWX", "NESN.SW")]
    [InlineData("ASML", "XAMS", "ASML.AS")]
    public void ToYahooSymbol_InternationalEquity(string root, string mic, string expectedYahoo)
    {
        var symbol = new CanonicalInstrument(root, AssetClass.Stock, null, mic);

        var result = _translator.ToYahooSymbol(symbol);

        Assert.Equal(expectedYahoo, result);
    }

    // International Equities - FromYahooSymbol
    [Theory]
    [InlineData("7203.T", "7203", "XTKS")]
    [InlineData("SAP.DE", "SAP", "XETR")]
    [InlineData("BP.L", "BP", "XLON")]
    [InlineData("CNQ.TO", "CNQ", "XTOR")]
    [InlineData("BHP.AX", "BHP", "XASX")]
    [InlineData("005930.HK", "005930", "XHKG")]
    [InlineData("OR.PA", "OR", "XPAR")]
    [InlineData("NESN.SW", "NESN", "XSWX")]
    [InlineData("ASML.AS", "ASML", "XAMS")]
    public void FromYahooSymbol_InternationalEquity(string yahooTicker, string expectedRoot, string expectedMic)
    {
        var result = _translator.FromYahooSymbol(yahooTicker);

        Assert.Equal(expectedRoot, result.Root);
        Assert.Equal(AssetClass.Stock, result.AssetClass);
        Assert.Equal(expectedMic, result.ExchangeMic);
    }

    [Fact]
    public void FromYahooSymbol_InternationalEquity_UnknownSuffix_Throws()
    {
        Assert.Throws<SymbolTranslationException>(() => _translator.FromYahooSymbol("XYZ.XX"));
    }

    // International Equities - ToIbContract
    [Theory]
    [InlineData("7203", "XTKS", "7203", "JPY", "TYO")]
    [InlineData("SAP", "XETR", "SAP", "EUR", "IBIS")]
    [InlineData("BP", "XLON", "BP", "GBP", "LSE")]
    [InlineData("CNQ", "XTOR", "CNQ", "CAD", "TSX")]
    [InlineData("BHP", "XASX", "BHP", "AUD", "ASX")]
    [InlineData("005930", "XHKG", "005930", "HKD", "HKEX")]
    [InlineData("OR", "XPAR", "OR", "EUR", "SBF")]
    [InlineData("NESN", "XSWX", "NESN", "CHF", "SWX")]
    [InlineData("ASML", "XAMS", "ASML", "EUR", "AEB")]
    public void ToIbContract_InternationalEquity(string root, string mic, string expectedSymbol, string expectedCurrency, string expectedExchange)
    {
        var symbol = new CanonicalInstrument(root, AssetClass.Stock, null, mic);

        var contract = _translator.ToIbContract(symbol);

        Assert.Equal(expectedSymbol, contract.Symbol);
        Assert.Equal("STK", contract.SecType);
        Assert.Equal(expectedCurrency, contract.Currency);
        Assert.Equal(expectedExchange, contract.Exchange);
    }

    // International Equities - FromIbContract
    [Theory]
    [InlineData("7203", "TYO", "7203", "XTKS", "JPY")]
    [InlineData("SAP", "IBIS", "SAP", "XETR", "EUR")]
    [InlineData("BP", "LSE", "BP", "XLON", "GBP")]
    [InlineData("CNQ", "TSX", "CNQ", "XTOR", "CAD")]
    [InlineData("BHP", "ASX", "BHP", "XASX", "AUD")]
    [InlineData("005930", "HKEX", "005930", "XHKG", "HKD")]
    [InlineData("OR", "SBF", "OR", "XPAR", "EUR")]
    [InlineData("NESN", "SWX", "NESN", "XSWX", "CHF")]
    [InlineData("ASML", "AEB", "ASML", "XAMS", "EUR")]
    public void FromIbContract_InternationalEquity(string symbol, string exchange, string expectedRoot, string expectedMic, string expectedCurrency)
    {
        var contract = new Contract
        {
            Symbol = symbol,
            SecType = "STK",
            Currency = expectedCurrency,
            Exchange = exchange,
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal(expectedRoot, result.Root);
        Assert.Equal(AssetClass.Stock, result.AssetClass);
        Assert.Equal(expectedMic, result.ExchangeMic);
        Assert.Equal(expectedCurrency, result.Currency);
    }

    [Fact]
    public void FromIbContract_InternationalEquity_UnknownExchange_Throws()
    {
        var contract = new Contract
        {
            Symbol = "XYZ",
            SecType = "STK",
            Currency = "USD",
            Exchange = "UNKNOWN",
        };

        Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
    }

    // International Equities - Round-trip
    [Theory]
    [InlineData("7203", "XTKS", "JPY")]
    [InlineData("SAP", "XETR", "EUR")]
    [InlineData("BP", "XLON", "GBP")]
    [InlineData("CNQ", "XTOR", "CAD")]
    [InlineData("BHP", "XASX", "AUD")]
    [InlineData("005930", "XHKG", "HKD")]
    [InlineData("OR", "XPAR", "EUR")]
    [InlineData("NESN", "XSWX", "CHF")]
    [InlineData("ASML", "XAMS", "EUR")]
    public void RoundTrip_InternationalEquity_Yahoo(string root, string mic, string expectedCurrency)
    {
        var canonical = new CanonicalInstrument(root, AssetClass.Stock, expectedCurrency, mic);
        var yahoo = _translator.ToYahooSymbol(canonical);
        var restored = _translator.FromYahooSymbol(yahoo);

        Assert.Equal(canonical, restored);
    }

    [Theory]
    [InlineData("7203", "XTKS", "JPY")]
    [InlineData("SAP", "XETR", "EUR")]
    [InlineData("BP", "XLON", "GBP")]
    [InlineData("CNQ", "XTOR", "CAD")]
    [InlineData("BHP", "XASX", "AUD")]
    [InlineData("005930", "XHKG", "HKD")]
    [InlineData("OR", "XPAR", "EUR")]
    [InlineData("NESN", "XSWX", "CHF")]
    [InlineData("ASML", "XAMS", "EUR")]
    public void RoundTrip_InternationalEquity_IB(string root, string mic, string expectedCurrency)
    {
        var canonical = new CanonicalInstrument(root, AssetClass.Stock, expectedCurrency, mic);
        var contract = _translator.ToIbContract(canonical);
        var restored = _translator.FromIbContract(contract);

        Assert.Equal(canonical, restored);
    }

    // Indices - ToYahooSymbol
    [Theory]
    [InlineData("SPX", "^GSPC")]
    [InlineData("NDX", "^NDX")]
    [InlineData("DJI", "^DJI")]
    [InlineData("RUT", "^RUT")]
    [InlineData("VIX", "^VIX")]
    public void ToYahooSymbol_Index(string root, string expectedYahoo)
    {
        var symbol = new CanonicalInstrument(root, AssetClass.Index);

        var result = _translator.ToYahooSymbol(symbol);

        Assert.Equal(expectedYahoo, result);
    }

    [Fact]
    public void ToYahooSymbol_Index_UnmappedRoot_Throws()
    {
        var symbol = new CanonicalInstrument("XXX", AssetClass.Index);

        Assert.Throws<SymbolTranslationException>(() => _translator.ToYahooSymbol(symbol));
    }

    // Indices - FromYahooSymbol
    [Theory]
    [InlineData("^GSPC", "SPX")]
    [InlineData("^NDX", "NDX")]
    [InlineData("^DJI", "DJI")]
    [InlineData("^RUT", "RUT")]
    [InlineData("^VIX", "VIX")]
    public void FromYahooSymbol_Index(string yahooTicker, string expectedRoot)
    {
        var result = _translator.FromYahooSymbol(yahooTicker);

        Assert.Equal(expectedRoot, result.Root);
        Assert.Equal(AssetClass.Index, result.AssetClass);
    }

    [Fact]
    public void FromYahooSymbol_Index_UnmappedTicker_Throws()
    {
        Assert.Throws<SymbolTranslationException>(() => _translator.FromYahooSymbol("^XXX"));
    }

    // Indices - ToIbContract
    [Theory]
    [InlineData("SPX", "CBOE")]
    [InlineData("NDX", "NASDAQ")]
    [InlineData("DJI", "NYSE")]
    [InlineData("RUT", "CBOE")]
    [InlineData("VIX", "CBOE")]
    public void ToIbContract_Index(string root, string expectedExchange)
    {
        var symbol = new CanonicalInstrument(root, AssetClass.Index);

        var contract = _translator.ToIbContract(symbol);

        Assert.Equal(root, contract.Symbol);
        Assert.Equal("IND", contract.SecType);
        Assert.Equal("USD", contract.Currency);
        Assert.Equal(expectedExchange, contract.Exchange);
    }

    // Indices - FromIbContract
    [Theory]
    [InlineData("SPX", "CBOE", "SPX")]
    [InlineData("NDX", "NASDAQ", "NDX")]
    [InlineData("DJI", "NYSE", "DJI")]
    [InlineData("RUT", "CBOE", "RUT")]
    [InlineData("VIX", "CBOE", "VIX")]
    public void FromIbContract_Index(string symbol, string exchange, string expectedRoot)
    {
        var contract = new Contract
        {
            Symbol = symbol,
            SecType = "IND",
            Currency = "USD",
            Exchange = exchange,
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal(expectedRoot, result.Root);
        Assert.Equal(AssetClass.Index, result.AssetClass);
    }

    [Fact]
    public void FromIbContract_Index_UnmappedSymbol_Throws()
    {
        var contract = new Contract
        {
            Symbol = "XXX",
            SecType = "IND",
            Currency = "USD",
            Exchange = "CBOE",
        };

        Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
    }

    // Indices - Round-trip
    [Theory]
    [InlineData("SPX")]
    [InlineData("NDX")]
    [InlineData("DJI")]
    [InlineData("RUT")]
    [InlineData("VIX")]
    public void RoundTrip_Index_Yahoo(string root)
    {
        var canonical = new CanonicalInstrument(root, AssetClass.Index, "USD", null);
        var yahoo = _translator.ToYahooSymbol(canonical);
        var restored = _translator.FromYahooSymbol(yahoo);

        Assert.Equal(canonical, restored);
    }

    [Theory]
    [InlineData("SPX")]
    [InlineData("NDX")]
    [InlineData("DJI")]
    [InlineData("RUT")]
    [InlineData("VIX")]
    public void RoundTrip_Index_IB(string root)
    {
        var canonical = new CanonicalInstrument(root, AssetClass.Index, "USD", null);
        var contract = _translator.ToIbContract(canonical);
        var restored = _translator.FromIbContract(contract);

        Assert.Equal(canonical, restored);
    }

    // FX - ToYahooSymbol
    [Theory]
    [InlineData("EUR.USD", "USD", "EURUSD=X")]
    [InlineData("GBP.USD", "USD", "GBPUSD=X")]
    [InlineData("USD.JPY", "JPY", "USDJPY=X")]
    [InlineData("AUD.CAD", "CAD", "AUDCAD=X")]
    public void ToYahooSymbol_Forex(string root, string currency, string expectedYahoo)
    {
        var symbol = new CanonicalInstrument(root, AssetClass.Forex, currency);

        var result = _translator.ToYahooSymbol(symbol);

        Assert.Equal(expectedYahoo, result);
    }

    [Fact]
    public void ToYahooSymbol_Forex_NoCurrency_DefaultsToQuote()
    {
        var symbol = new CanonicalInstrument("EUR.USD", AssetClass.Forex);

        Assert.Equal("USD", symbol.Currency);

        var result = _translator.ToYahooSymbol(symbol);

        Assert.Equal("EURUSD=X", result);
    }

    // FX - FromYahooSymbol
    [Theory]
    [InlineData("EURUSD=X", "EUR.USD", "USD")]
    [InlineData("GBPUSD=X", "GBP.USD", "USD")]
    [InlineData("USDJPY=X", "USD.JPY", "JPY")]
    [InlineData("AUDCAD=X", "AUD.CAD", "CAD")]
    public void FromYahooSymbol_Forex(string yahooTicker, string expectedRoot, string expectedCurrency)
    {
        var result = _translator.FromYahooSymbol(yahooTicker);

        Assert.Equal(expectedRoot, result.Root);
        Assert.Equal(AssetClass.Forex, result.AssetClass);
        Assert.Equal(expectedCurrency, result.Currency);
    }

    [Fact]
    public void FromYahooSymbol_Forex_TooShort_Throws()
    {
        Assert.Throws<SymbolTranslationException>(() => _translator.FromYahooSymbol("EUR=X"));
    }

    // FX - ToIbContract
    [Theory]
    [InlineData("EUR.USD", "EUR.USD", "USD", "IDEALPRO")]
    [InlineData("GBP.USD", "GBP.USD", "USD", "IDEALPRO")]
    [InlineData("USD.JPY", "USD.JPY", "JPY", "IDEALPRO")]
    public void ToIbContract_Forex(string root, string expectedSymbol, string expectedCurrency, string expectedExchange)
    {
        var symbol = new CanonicalInstrument(root, AssetClass.Forex, expectedCurrency);

        var contract = _translator.ToIbContract(symbol);

        Assert.Equal(expectedSymbol, contract.Symbol);
        Assert.Equal("CASH", contract.SecType);
        Assert.Equal(expectedCurrency, contract.Currency);
        Assert.Equal(expectedExchange, contract.Exchange);
    }

    // FX - FromIbContract
    [Theory]
    [InlineData("EUR.USD", "USD", "EUR.USD", "USD")]
    [InlineData("GBP.USD", "USD", "GBP.USD", "USD")]
    [InlineData("USD.JPY", "JPY", "USD.JPY", "JPY")]
    public void FromIbContract_Forex(string symbol, string currency, string expectedRoot, string expectedCurrency)
    {
        var contract = new Contract
        {
            Symbol = symbol,
            SecType = "CASH",
            Currency = currency,
            Exchange = "IDEALPRO",
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal(expectedRoot, result.Root);
        Assert.Equal(AssetClass.Forex, result.AssetClass);
        Assert.Equal(expectedCurrency, result.Currency);
    }

    [Fact]
    public void FromIbContract_Forex_MissingExchange_ReturnsForexSymbol()
    {
        var contract = new Contract
        {
            Symbol = "EUR.USD",
            SecType = "CASH",
            Currency = "USD",
            Exchange = string.Empty,
        };

        // Should still work as forex since SecType is CASH
        var result = _translator.FromIbContract(contract);

        Assert.Equal("EUR.USD", result.Root);
        Assert.Equal(AssetClass.Forex, result.AssetClass);
    }

    // FX - Round-trip
    [Theory]
    [InlineData("EUR.USD", "USD")]
    [InlineData("GBP.USD", "USD")]
    [InlineData("USD.JPY", "JPY")]
    public void RoundTrip_Forex_Yahoo(string root, string currency)
    {
        var canonical = new CanonicalInstrument(root, AssetClass.Forex, currency);
        var yahoo = _translator.ToYahooSymbol(canonical);
        var restored = _translator.FromYahooSymbol(yahoo);

        Assert.Equal(canonical, restored);
    }

    [Theory]
    [InlineData("EUR.USD", "USD")]
    [InlineData("GBP.USD", "USD")]
    [InlineData("USD.JPY", "JPY")]
    public void RoundTrip_Forex_IB(string root, string currency)
    {
        var canonical = new CanonicalInstrument(root, AssetClass.Forex, currency);
        var contract = _translator.ToIbContract(canonical);
        var restored = _translator.FromIbContract(contract);

        Assert.Equal(canonical, restored);
    }

    // Crypto - ToYahooSymbol
    [Theory]
    [InlineData("BTC.USD", "USD", "BTC-USD")]
    [InlineData("ETH.USD", "USD", "ETH-USD")]
    [InlineData("BTC.EUR", "EUR", "BTC-EUR")]
    public void ToYahooSymbol_Crypto(string root, string currency, string expectedYahoo)
    {
        var symbol = new CanonicalInstrument(root, AssetClass.Crypto, currency);

        var result = _translator.ToYahooSymbol(symbol);

        Assert.Equal(expectedYahoo, result);
    }

    [Fact]
    public void ToYahooSymbol_Crypto_NoCurrency_DefaultsToQuote()
    {
        var symbol = new CanonicalInstrument("BTC.USD", AssetClass.Crypto);

        Assert.Equal("USD", symbol.Currency);

        var result = _translator.ToYahooSymbol(symbol);

        Assert.Equal("BTC-USD", result);
    }

    // Crypto - FromYahooSymbol
    [Theory]
    [InlineData("BTC-USD", "BTC.USD", "USD")]
    [InlineData("ETH-USD", "ETH.USD", "USD")]
    [InlineData("BTC-EUR", "BTC.EUR", "EUR")]
    public void FromYahooSymbol_Crypto(string yahooTicker, string expectedRoot, string expectedCurrency)
    {
        var result = _translator.FromYahooSymbol(yahooTicker);

        Assert.Equal(expectedRoot, result.Root);
        Assert.Equal(AssetClass.Crypto, result.AssetClass);
        Assert.Equal(expectedCurrency, result.Currency);
    }

    [Fact]
    public void FromYahooSymbol_Crypto_MissingQuote_ReturnsStock()
    {
        // "BTC" alone is treated as a plain US stock ticker, not crypto
        var result = _translator.FromYahooSymbol("BTC");

        Assert.Equal("BTC", result.Root);
        Assert.Equal(AssetClass.Stock, result.AssetClass);
    }

    // Crypto - ToIbContract
    [Theory]
    [InlineData("BTC.USD", "BTC", "USD", "PAXOS")]
    [InlineData("ETH.USD", "ETH", "USD", "PAXOS")]
    public void ToIbContract_Crypto(string root, string expectedSymbol, string expectedCurrency, string expectedExchange)
    {
        var symbol = new CanonicalInstrument(root, AssetClass.Crypto, expectedCurrency);

        var contract = _translator.ToIbContract(symbol);

        Assert.Equal(expectedSymbol, contract.Symbol);
        Assert.Equal("CRYPTO", contract.SecType);
        Assert.Equal(expectedCurrency, contract.Currency);
        Assert.Equal(expectedExchange, contract.Exchange);
    }

    // Crypto - FromIbContract
    [Theory]
    [InlineData("BTC", "USD", "BTC.USD", "USD")]
    [InlineData("ETH", "USD", "ETH.USD", "USD")]
    public void FromIbContract_Crypto(string symbol, string currency, string expectedRoot, string expectedCurrency)
    {
        var contract = new Contract
        {
            Symbol = symbol,
            SecType = "CRYPTO",
            Currency = currency,
            Exchange = "PAXOS",
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal(expectedRoot, result.Root);
        Assert.Equal(AssetClass.Crypto, result.AssetClass);
        Assert.Equal(expectedCurrency, result.Currency);
    }

    // Crypto - Round-trip
    [Theory]
    [InlineData("BTC.USD", "USD")]
    [InlineData("ETH.USD", "USD")]
    [InlineData("BTC.EUR", "EUR")]
    public void RoundTrip_Crypto_Yahoo(string root, string currency)
    {
        var canonical = new CanonicalInstrument(root, AssetClass.Crypto, currency);
        var yahoo = _translator.ToYahooSymbol(canonical);
        var restored = _translator.FromYahooSymbol(yahoo);

        Assert.Equal(canonical, restored);
    }

    [Theory]
    [InlineData("BTC.USD", "USD")]
    [InlineData("ETH.USD", "USD")]
    [InlineData("BTC.EUR", "EUR")]
    public void RoundTrip_Crypto_IB(string root, string currency)
    {
        var canonical = new CanonicalInstrument(root, AssetClass.Crypto, currency);
        var contract = _translator.ToIbContract(canonical);
        var restored = _translator.FromIbContract(contract);

        Assert.Equal(canonical, restored);
    }

    // Options - ToYahooSymbol
    [Fact]
    public void ToYahooSymbol_Option_AlwaysThrows()
    {
        var symbol = new CanonicalInstrument(
            "AAPL",
            AssetClass.Option,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Call);

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.ToYahooSymbol(symbol));

        Assert.Equal("AAPL", ex.Symbol);
    }

    [Fact]
    public void ToYahooSymbol_Option_Put_AlwaysThrows()
    {
        var symbol = new CanonicalInstrument(
            "MSFT",
            AssetClass.Option,
            expiration: Expiration,
            strike: 400m,
            right: OptionRight.Put);

        Assert.Throws<SymbolTranslationException>(() => _translator.ToYahooSymbol(symbol));
    }

    // Options - ToIbContract
    [Fact]
    public void ToIbContract_Option_Call_SetsAllFields()
    {
        var symbol = new CanonicalInstrument(
            "AAPL",
            AssetClass.Option,
            "USD",
            null,
            Expiration,
            150m,
            OptionRight.Call);

        var contract = _translator.ToIbContract(symbol);

        Assert.Equal("AAPL", contract.Symbol);
        Assert.Equal("OPT", contract.SecType);
        Assert.Equal("USD", contract.Currency);
        Assert.Equal("SMART", contract.Exchange);
        Assert.Equal("20260620", contract.LastTradeDateOrContractMonth);
        Assert.Equal(150d, contract.Strike);
        Assert.Equal("C", contract.Right);
        Assert.Equal("100", contract.Multiplier);
    }

    [Fact]
    public void ToIbContract_Option_Put_SetsRightToP()
    {
        var symbol = new CanonicalInstrument(
            "AAPL",
            AssetClass.Option,
            "USD",
            null,
            Expiration,
            150m,
            OptionRight.Put);

        var contract = _translator.ToIbContract(symbol);

        Assert.Equal("P", contract.Right);
    }

    [Fact]
    public void ToIbContract_Option_CustomMultiplier_SetsMultiplier()
    {
        var symbol = new CanonicalInstrument(
            "AAPL",
            AssetClass.Option,
            "USD",
            null,
            Expiration,
            150m,
            OptionRight.Call,
            "200");

        var contract = _translator.ToIbContract(symbol);

        Assert.Equal("200", contract.Multiplier);
    }

    [Fact]
    public void ToIbContract_Option_DefaultCurrency_UsesUSD()
    {
        var symbol = new CanonicalInstrument(
            "AAPL",
            AssetClass.Option,
            currency: null,
            expiration: Expiration,
            strike: 150m,
            right: OptionRight.Call);

        var contract = _translator.ToIbContract(symbol);

        Assert.Equal("USD", contract.Currency);
    }

    // Options - FromIbContract
    [Fact]
    public void FromIbContract_Option_Call_ReturnsCanonicalSymbol()
    {
        var contract = new Contract
        {
            Symbol = "AAPL",
            SecType = "OPT",
            Currency = "USD",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = "20260620",
            Strike = 150d,
            Right = "C",
            Multiplier = "100",
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal("AAPL", result.Root);
        Assert.Equal(AssetClass.Option, result.AssetClass);
        Assert.Equal("USD", result.Currency);
        Assert.Equal(Expiration, result.Expiration);
        Assert.Equal(150m, result.Strike);
        Assert.Equal(OptionRight.Call, result.Right);
        Assert.Equal("100", result.Multiplier);
    }

    [Fact]
    public void FromIbContract_Option_Put_ReturnsCanonicalSymbol()
    {
        var contract = new Contract
        {
            Symbol = "MSFT",
            SecType = "OPT",
            Currency = "USD",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = "20260620",
            Strike = 400d,
            Right = "P",
            Multiplier = "100",
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal("MSFT", result.Root);
        Assert.Equal(OptionRight.Put, result.Right);
    }

    [Fact]
    public void FromIbContract_Option_InvalidRight_Throws()
    {
        var contract = new Contract
        {
            Symbol = "AAPL",
            SecType = "OPT",
            Currency = "USD",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = "20260620",
            Strike = 150d,
            Right = "X",
            Multiplier = "100",
        };

        Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
    }

    [Fact]
    public void FromIbContract_Option_InvalidExpiration_Throws()
    {
        var contract = new Contract
        {
            Symbol = "AAPL",
            SecType = "OPT",
            Currency = "USD",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = "invalid",
            Strike = 150d,
            Right = "C",
            Multiplier = "100",
        };

        Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
    }

    // Options - Round-trip
    [Fact]
    public void RoundTrip_Option_IB()
    {
        var canonical = new CanonicalInstrument(
            "AAPL",
            AssetClass.Option,
            "USD",
            null,
            Expiration,
            150m,
            OptionRight.Call,
            "100");

        var contract = _translator.ToIbContract(canonical);
        var restored = _translator.FromIbContract(contract);

        Assert.Equal(canonical, restored);
    }

    // Futures - ToYahooSymbol
    [Theory]
    [InlineData("ES", "ES=F")]
    [InlineData("NQ", "NQ=F")]
    [InlineData("YM", "YM=F")]
    [InlineData("CL", "CL=F")]
    [InlineData("GC", "GC=F")]
    public void ToYahooSymbol_Future(string root, string expectedYahoo)
    {
        var symbol = new CanonicalInstrument(root, AssetClass.Future, "USD", null, Expiration);

        var result = _translator.ToYahooSymbol(symbol);

        Assert.Equal(expectedYahoo, result);
    }

    [Fact]
    public void ToYahooSymbol_Future_UnmappedRoot_Throws()
    {
        var symbol = new CanonicalInstrument("XXX", AssetClass.Future, "USD", null, Expiration);

        Assert.Throws<SymbolTranslationException>(() => _translator.ToYahooSymbol(symbol));
    }

    // Futures - FromYahooSymbol
    [Theory]
    [InlineData("ES=F", "ES")]
    [InlineData("NQ=F", "NQ")]
    [InlineData("YM=F", "YM")]
    [InlineData("CL=F", "CL")]
    [InlineData("GC=F", "GC")]
    public void FromYahooSymbol_Future(string yahooTicker, string expectedRoot)
    {
        var result = _translator.FromYahooSymbol(yahooTicker);

        Assert.Equal(expectedRoot, result.Root);
        Assert.Equal(AssetClass.Future, result.AssetClass);
    }

    [Fact]
    public void FromYahooSymbol_Future_UnmappedTicker_Throws()
    {
        Assert.Throws<SymbolTranslationException>(() => _translator.FromYahooSymbol("XXX=F"));
    }

    // Futures - ToIbContract
    [Theory]
    [InlineData("ES", "CME")]
    [InlineData("NQ", "CME")]
    [InlineData("YM", "CBOT")]
    [InlineData("CL", "NYMEX")]
    [InlineData("GC", "COMEX")]
    public void ToIbContract_Future(string root, string expectedExchange)
    {
        var symbol = new CanonicalInstrument(root, AssetClass.Future, "USD", null, Expiration);

        var contract = _translator.ToIbContract(symbol);

        Assert.Equal(root, contract.Symbol);
        Assert.Equal("FUT", contract.SecType);
        Assert.Equal("USD", contract.Currency);
        Assert.Equal(expectedExchange, contract.Exchange);
        Assert.Equal("20260620", contract.LastTradeDateOrContractMonth);
    }

    // Futures - FromIbContract
    [Theory]
    [InlineData("ES", "CME", "ES")]
    [InlineData("NQ", "CME", "NQ")]
    [InlineData("YM", "CBOT", "YM")]
    [InlineData("CL", "NYMEX", "CL")]
    [InlineData("GC", "COMEX", "GC")]
    public void FromIbContract_Future(string symbol, string exchange, string expectedRoot)
    {
        var contract = new Contract
        {
            Symbol = symbol,
            SecType = "FUT",
            Currency = "USD",
            Exchange = exchange,
            LastTradeDateOrContractMonth = "20260620",
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal(expectedRoot, result.Root);
        Assert.Equal(AssetClass.Future, result.AssetClass);
    }

    [Fact]
    public void FromIbContract_Future_UnmappedSymbol_Throws()
    {
        var contract = new Contract
        {
            Symbol = "XXX",
            SecType = "FUT",
            Currency = "USD",
            Exchange = "CME",
            LastTradeDateOrContractMonth = "20260620",
        };

        Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
    }

    // Futures - Round-trip
    [Theory]
    [InlineData("ES")]
    [InlineData("NQ")]
    [InlineData("YM")]
    [InlineData("CL")]
    [InlineData("GC")]
    public void RoundTrip_Future_Yahoo(string root)
    {
        var canonical = new CanonicalInstrument(root, AssetClass.Future, "USD", null, expiration: null);
        var yahoo = _translator.ToYahooSymbol(canonical);
        var restored = _translator.FromYahooSymbol(yahoo);

        Assert.Equal(canonical, restored);
    }

    [Theory]
    [InlineData("ES")]
    [InlineData("NQ")]
    [InlineData("YM")]
    [InlineData("CL")]
    [InlineData("GC")]
    public void RoundTrip_Future_IB(string root)
    {
        var canonical = new CanonicalInstrument(root, AssetClass.Future, "USD", null, Expiration);
        var contract = _translator.ToIbContract(canonical);
        var restored = _translator.FromIbContract(contract);

        Assert.Equal(canonical, restored);
    }

    [Fact]
    public void ToIbContract_FutureWithoutExpiration_ThrowsSymbolTranslationException()
    {
        var symbol = new CanonicalInstrument("ES", AssetClass.Future, "USD");

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.ToIbContract(symbol));

        Assert.Equal("ES", ex.Symbol);
    }

    [Fact]
    public void ToYahooSymbol_FutureWithoutExpiration_ReturnsCorrectTicker()
    {
        var symbol = new CanonicalInstrument("ES", AssetClass.Future, "USD");

        var result = _translator.ToYahooSymbol(symbol);

        Assert.Equal("ES=F", result);
    }

    // Unsupported / Error cases
    [Fact]
    public void FromYahooSymbol_UnmappedTicker_ReturnsStock()
    {
        // "XXXXX" is not in any lookup table, but is treated as a plain US stock ticker
        var result = _translator.FromYahooSymbol("XXXXX");

        Assert.Equal("XXXXX", result.Root);
        Assert.Equal(AssetClass.Stock, result.AssetClass);
    }

    [Fact]
    public void ToIbContract_Stock_SetsAllRequiredFields()
    {
        var symbol = new CanonicalInstrument("AAPL");

        var contract = _translator.ToIbContract(symbol);

        Assert.NotEmpty(contract.Symbol);
        Assert.NotEmpty(contract.SecType);
        Assert.NotEmpty(contract.Currency);
        Assert.NotEmpty(contract.Exchange);
    }

    [Fact]
    public void ToIbContract_Index_SetsAllRequiredFields()
    {
        var symbol = new CanonicalInstrument("SPX", AssetClass.Index);

        var contract = _translator.ToIbContract(symbol);

        Assert.NotEmpty(contract.Symbol);
        Assert.NotEmpty(contract.SecType);
        Assert.NotEmpty(contract.Currency);
        Assert.NotEmpty(contract.Exchange);
    }

    [Fact]
    public void ToIbContract_Forex_SetsAllRequiredFields()
    {
        var symbol = new CanonicalInstrument("EUR.USD", AssetClass.Forex, "USD");

        var contract = _translator.ToIbContract(symbol);

        Assert.NotEmpty(contract.Symbol);
        Assert.NotEmpty(contract.SecType);
        Assert.NotEmpty(contract.Currency);
        Assert.NotEmpty(contract.Exchange);
    }

    [Fact]
    public void ToIbContract_Crypto_SetsAllRequiredFields()
    {
        var symbol = new CanonicalInstrument("BTC.USD", AssetClass.Crypto, "USD");

        var contract = _translator.ToIbContract(symbol);

        Assert.NotEmpty(contract.Symbol);
        Assert.NotEmpty(contract.SecType);
        Assert.NotEmpty(contract.Currency);
        Assert.NotEmpty(contract.Exchange);
    }

    [Fact]
    public void ToIbContract_Future_SetsAllRequiredFields()
    {
        var symbol = new CanonicalInstrument("ES", AssetClass.Future, "USD", null, Expiration);

        var contract = _translator.ToIbContract(symbol);

        Assert.NotEmpty(contract.Symbol);
        Assert.NotEmpty(contract.SecType);
        Assert.NotEmpty(contract.Currency);
        Assert.NotEmpty(contract.Exchange);
    }

    // Yahoo forward: index with no ExchangeMic
    [Fact]
    public void ToYahooSymbol_Index_NoExchangeMic_ReturnsYahooTicker()
    {
        var symbol = new CanonicalInstrument("SPX", AssetClass.Index);

        var result = _translator.ToYahooSymbol(symbol);

        Assert.Equal("^GSPC", result);
    }

    // Yahoo forward: future with no ExchangeMic
    [Fact]
    public void ToYahooSymbol_Future_NoExchangeMic_ReturnsYahooTicker()
    {
        var symbol = new CanonicalInstrument("ES", AssetClass.Future, "USD", null, Expiration);

        var result = _translator.ToYahooSymbol(symbol);

        Assert.Equal("ES=F", result);
    }

    // IB reverse: international equity with unknown exchange
    [Fact]
    public void FromIbContract_Stock_UnknownExchange_Throws()
    {
        var contract = new Contract
        {
            Symbol = "XYZ",
            SecType = "STK",
            Currency = "USD",
            Exchange = "FOO",
        };

        Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
    }

    // IB reverse: unsupported security type
    [Fact]
    public void FromIbContract_WrongSecType_Throws()
    {
        var contract = new Contract
        {
            Symbol = "AAPL",
            SecType = "WAR",
            Currency = "USD",
            Exchange = "SMART",
        };

        Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
    }

    // Edge cases
    [Fact]
    public void FromYahooSymbol_ForexWithExtraEquals_Throws()
    {
        Assert.Throws<SymbolTranslationException>(() => _translator.FromYahooSymbol("EURUSD=X=EXTRA"));
    }

    [Fact]
    public void FromYahooSymbol_FutureWithExtraEquals_Throws()
    {
        // "=F" at end matches, but "ES=F=EXTRA" doesn't end with "=F"
        Assert.Throws<SymbolTranslationException>(() => _translator.FromYahooSymbol("ES=F=EXTRA"));
    }

    [Fact]
    public void FromYahooSymbol_CryptoWithShortQuote_Throws()
    {
        // "BTC-U" has quote of length 1, not 3
        Assert.Throws<SymbolTranslationException>(() => _translator.FromYahooSymbol("BTC-U"));
    }

    [Fact]
    public void FromYahooSymbol_CryptoWithNumericQuote_Throws()
    {
        // "BTC-123" has numeric quote, not letters
        Assert.Throws<SymbolTranslationException>(() => _translator.FromYahooSymbol("BTC-123"));
    }

    [Fact]
    public void FromYahooSymbol_IndexCaseInsensitive()
    {
        // Yahoo tickers are uppercase, but test case insensitivity of reverse lookup
        var result = _translator.FromYahooSymbol("^gspc");
        Assert.Equal("SPX", result.Root);
    }

    [Fact]
    public void FromYahooSymbol_FutureCaseInsensitive()
    {
        var result = _translator.FromYahooSymbol("es=f");
        Assert.Equal("ES", result.Root);
    }

    [Fact]
    public void ToYahooSymbol_Stock_UnknownExchangeMic_Throws()
    {
        var symbol = new CanonicalInstrument("AAPL", AssetClass.Stock, "USD", "XYZW");

        Assert.Throws<SymbolTranslationException>(() => _translator.ToYahooSymbol(symbol));
    }

    [Fact]
    public void ToIbContract_Stock_UnknownExchangeMic_Throws()
    {
        var symbol = new CanonicalInstrument("AAPL", AssetClass.Stock, "USD", "XYZW");

        Assert.Throws<SymbolTranslationException>(() => _translator.ToIbContract(symbol));
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(-150d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void FromIbContract_Option_InvalidStrike_Throws(double strike)
    {
        var contract = new Contract
        {
            Symbol = "AAPL",
            SecType = "OPT",
            Currency = "USD",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = "20261218",
            Right = "C",
            Strike = strike,
            Multiplier = "100",
        };

        Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
    }

    [Fact]
    public void FromYahooSymbol_Forex_NonLetterCurrency_Throws()
    {
        Assert.Throws<SymbolTranslationException>(() => _translator.FromYahooSymbol("123456=X"));
    }

    // Finding 3: Futures IB exchange validation — CL/NYMEX, ES/CME, wrong exchange throws
    [Fact]
    public void FromIbContract_Future_CL_NYMEX_ReturnsFutureWithNullMic()
    {
        var contract = new Contract
        {
            Symbol = "CL",
            SecType = "FUT",
            Currency = "USD",
            Exchange = "NYMEX",
            LastTradeDateOrContractMonth = "20260620",
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal("CL", result.Root);
        Assert.Equal(AssetClass.Future, result.AssetClass);
        Assert.Equal("USD", result.Currency);
        Assert.Null(result.ExchangeMic);
    }

    [Fact]
    public void FromIbContract_Future_ES_CME_ReturnsFutureWithNullMic()
    {
        var contract = new Contract
        {
            Symbol = "ES",
            SecType = "FUT",
            Currency = "USD",
            Exchange = "CME",
            LastTradeDateOrContractMonth = "20260620",
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal("ES", result.Root);
        Assert.Equal(AssetClass.Future, result.AssetClass);
        Assert.Null(result.ExchangeMic);
    }

    [Fact]
    public void FromIbContract_Future_WrongExchange_Throws()
    {
        var contract = new Contract
        {
            Symbol = "CL",
            SecType = "FUT",
            Currency = "USD",
            Exchange = "CME",
            LastTradeDateOrContractMonth = "20260620",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));

        Assert.Equal("CL", ex.Symbol);
    }

    // Finding 4: US IB exchange mapping (NYSE, NASDAQ, AMEX)
    [Theory]
    [InlineData("AAPL", "NYSE", "AAPL", "XNYS")]
    [InlineData("AAPL", "NASDAQ", "AAPL", "XNAS")]
    [InlineData("AAPL", "AMEX", "AAPL", "ARCX")]
    [InlineData("AAPL", "nyse", "AAPL", "XNYS")]
    [InlineData("AAPL", "Nasdaq", "AAPL", "XNAS")]
    public void FromIbContract_Stock_UsIbExchange_ReturnsMappedMic(string symbol, string exchange, string expectedRoot, string expectedMic)
    {
        var contract = new Contract
        {
            Symbol = symbol,
            SecType = "STK",
            Currency = "USD",
            Exchange = exchange,
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal(expectedRoot, result.Root);
        Assert.Equal(AssetClass.Stock, result.AssetClass);
        Assert.Equal("USD", result.Currency);
        Assert.Equal(expectedMic, result.ExchangeMic);
    }

    // M7: Class-share normalization on explicit US exchanges
    [Theory]
    [InlineData("BRK B", "NYSE", "BRK.B", "XNYS")]
    [InlineData("BRK B", "NASDAQ", "BRK.B", "XNAS")]
    [InlineData("BRK B", "AMEX", "BRK.B", "ARCX")]
    [InlineData("BRK B", "nyse", "BRK.B", "XNYS")]
    [InlineData("A B C", "NYSE", "A.B.C", "XNYS")]
    public void FromIbContract_Stock_ClassShareOnExplicitUsExchange(string symbol, string exchange, string expectedRoot, string expectedMic)
    {
        var contract = new Contract
        {
            Symbol = symbol,
            SecType = "STK",
            Currency = "USD",
            Exchange = exchange,
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal(expectedRoot, result.Root);
        Assert.Equal(AssetClass.Stock, result.AssetClass);
        Assert.Equal("USD", result.Currency);
        Assert.Equal(expectedMic, result.ExchangeMic);

        // Verify the symbol was normalized (class-share or multi-token) correctly.
        Assert.Equal(symbol, contract.Symbol);
    }

    [Fact]
    public void FromIbContract_Stock_InvalidMultiToken_Throws()
    {
        var contract = new Contract
        {
            Symbol = "A BC",
            SecType = "STK",
            Currency = "USD",
            Exchange = "NYSE",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
        Assert.Equal("A BC", ex.Symbol);
    }

    // Finding 3: International equity from IB — SAP/IBIS/EUR
    [Fact]
    public void FromIbContract_Stock_SAP_IBIS_ReturnsInternationalEquity()
    {
        var contract = new Contract
        {
            Symbol = "SAP",
            SecType = "STK",
            Currency = "EUR",
            Exchange = "IBIS",
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal("SAP", result.Root);
        Assert.Equal(AssetClass.Stock, result.AssetClass);
        Assert.Equal("EUR", result.Currency);
        Assert.Equal("XETR", result.ExchangeMic);
    }

    // Finding 3: Class-share pattern not misapplied on non-US exchange
    [Fact]
    public void FromIbContract_Stock_ClassShareOnNonUsExchange_Throws()
    {
        var contract = new Contract
        {
            Symbol = "BRK B",
            SecType = "STK",
            Currency = "JPY",
            Exchange = "TYO",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));

        Assert.Equal("BRK B", ex.Symbol);
    }

    // Finding 5: Yahoo case-insensitive =F suffix
    [Fact]
    public void FromYahooSymbol_FutureCaseInsensitiveLowercase()
    {
        var result = _translator.FromYahooSymbol("es=f");

        Assert.Equal("ES", result.Root);
        Assert.Equal(AssetClass.Future, result.AssetClass);
    }

    // Finding 5: Yahoo malformed ticker validation
    [Theory]
    [InlineData("SAP.")]
    [InlineData("BTC-")]
    [InlineData(".")]
    [InlineData("-")]
    public void FromYahooSymbol_MalformedTicker_Throws(string symbol)
    {
        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromYahooSymbol(symbol));

        Assert.Equal(symbol, ex.Symbol);
    }

    // Finding 5: Yahoo forex case-insensitive =X
    [Fact]
    public void FromYahooSymbol_ForexLowercase()
    {
        var result = _translator.FromYahooSymbol("eurusd=x");

        Assert.Equal("EUR.USD", result.Root);
        Assert.Equal(AssetClass.Forex, result.AssetClass);
        Assert.Equal("USD", result.Currency);
    }

    // Finding 10: Null LastTradeDate on option/future
    [Fact]
    public void FromIbContract_Option_NullLastTradeDate_Throws()
    {
        var contract = new Contract
        {
            Symbol = "AAPL",
            SecType = "OPT",
            Currency = "USD",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = null,
            Strike = 150d,
            Right = "C",
            Multiplier = "100",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));

        Assert.Equal("AAPL", ex.Symbol);
    }

    [Fact]
    public void FromIbContract_Future_NullLastTradeDate_Throws()
    {
        var contract = new Contract
        {
            Symbol = "ES",
            SecType = "FUT",
            Currency = "USD",
            Exchange = "CME",
            LastTradeDateOrContractMonth = null,
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));

        Assert.Equal("ES", ex.Symbol);
    }

    // Finding 10: Invalid currency on crypto/forex
    [Fact]
    public void FromIbContract_Crypto_InvalidCurrency_Throws()
    {
        var contract = new Contract
        {
            Symbol = "BTC",
            SecType = "CRYPTO",
            Currency = "U$D",
            Exchange = "PAXOS",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));

        Assert.Equal("BTC", ex.Symbol);
    }

    [Fact]
    public void FromIbContract_Forex_InvalidCurrency_Throws()
    {
        var contract = new Contract
        {
            Symbol = "EUR.USD",
            SecType = "CASH",
            Currency = "US$",
            Exchange = "IDEALPRO",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));

        Assert.Equal("EUR.USD", ex.Symbol);
    }

    // Finding 16: Lowercase option right
    [Fact]
    public void FromIbContract_Option_LowercaseRight_CaseInsensitive()
    {
        var contract = new Contract
        {
            Symbol = "AAPL",
            SecType = "OPT",
            Currency = "USD",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = "20260620",
            Strike = 150d,
            Right = "c",
            Multiplier = "100",
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal(OptionRight.Call, result.Right);
    }

    [Fact]
    public void FromIbContract_Option_LowercasePutRight_CaseInsensitive()
    {
        var contract = new Contract
        {
            Symbol = "AAPL",
            SecType = "OPT",
            Currency = "USD",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = "20260620",
            Strike = 150d,
            Right = "p",
            Multiplier = "100",
        };

        var result = _translator.FromIbContract(contract);

        Assert.Equal(OptionRight.Put, result.Right);
    }

    // M4: SymbolTranslationException wrapping for ArgumentException from CanonicalInstrument ctor
    [Fact]
    public void FromIbContract_Option_InvalidCurrency_ThrowsSymbolTranslationException()
    {
        var contract = new Contract
        {
            Symbol = "AAPL",
            SecType = "OPT",
            Currency = "US$",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = "20260620",
            Strike = 150d,
            Right = "C",
            Multiplier = "100",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
        Assert.Equal("AAPL", ex.Symbol);
    }

    [Fact]
    public void FromIbContract_Option_InvalidMultiplier_ThrowsSymbolTranslationException()
    {
        var contract = new Contract
        {
            Symbol = "AAPL",
            SecType = "OPT",
            Currency = "USD",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = "20260620",
            Strike = 150d,
            Right = "C",
            Multiplier = "abc",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
        Assert.Equal("AAPL", ex.Symbol);
    }

    [Fact]
    public void FromIbContract_Option_EmptyMultiplier_NormalizedToNull()
    {
        var contract = new Contract
        {
            Symbol = "AAPL",
            SecType = "OPT",
            Currency = "USD",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = "20260620",
            Strike = 150d,
            Right = "C",
            Multiplier = "  ",
        };

        var result = _translator.FromIbContract(contract);
        Assert.Equal("AAPL", result.Root);
        Assert.Null(result.Multiplier);
    }

    [Fact]
    public void FromIbContract_Option_EmptySymbol_ThrowsSymbolTranslationException()
    {
        var contract = new Contract
        {
            Symbol = string.Empty,
            SecType = "OPT",
            Currency = "USD",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = "20260620",
            Strike = 150d,
            Right = "C",
            Multiplier = "100",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
        Assert.Equal(string.Empty, ex.Symbol);
    }

    [Fact]
    public void FromIbContract_Future_InvalidCurrency_ThrowsSymbolTranslationException()
    {
        var contract = new Contract
        {
            Symbol = "ES",
            SecType = "FUT",
            Currency = "US$",
            Exchange = "CME",
            LastTradeDateOrContractMonth = "20260620",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
        Assert.Equal("ES", ex.Symbol);
    }

    [Fact]
    public void FromIbContract_Future_EmptyCurrency_DefaultsToUsd()
    {
        var contract = new Contract
        {
            Symbol = "ES",
            SecType = "FUT",
            Currency = string.Empty,
            Exchange = "CME",
            LastTradeDateOrContractMonth = "20260620",
        };

        var result = _translator.FromIbContract(contract);
        Assert.Equal("ES", result.Root);
        Assert.Equal("USD", result.Currency);
    }

    // M6: Forex/Crypto embedded quote mismatch
    [Fact]
    public void FromIbContract_Forex_MismatchedEmbeddedQuote_Throws()
    {
        var contract = new Contract
        {
            Symbol = "EUR.GBP",
            SecType = "CASH",
            Currency = "USD",
            Exchange = "IDEALPRO",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
        Assert.Equal("EUR.GBP", ex.Symbol);
    }

    [Fact]
    public void FromIbContract_Crypto_MismatchedEmbeddedQuote_Dot_Throws()
    {
        var contract = new Contract
        {
            Symbol = "BTC.ETH",
            SecType = "CRYPTO",
            Currency = "USD",
            Exchange = "PAXOS",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
        Assert.Equal("BTC.ETH", ex.Symbol);
    }

    [Fact]
    public void FromIbContract_Crypto_MismatchedEmbeddedQuote_Dash_Throws()
    {
        var contract = new Contract
        {
            Symbol = "BTC-ETH",
            SecType = "CRYPTO",
            Currency = "USD",
            Exchange = "PAXOS",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
        Assert.Equal("BTC-ETH", ex.Symbol);
    }

    [Fact]
    public void FromIbContract_Forex_ExtraSegments_Throws()
    {
        var contract = new Contract
        {
            Symbol = "EUR.USD.EXTRA",
            SecType = "CASH",
            Currency = "USD",
            Exchange = "IDEALPRO",
        };

        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromIbContract(contract));
        Assert.Equal("EUR.USD.EXTRA", ex.Symbol);
    }

    [Fact]
    public void FromIbContract_Forex_MatchingEmbeddedQuote_Works()
    {
        var contract = new Contract
        {
            Symbol = "EUR.USD",
            SecType = "CASH",
            Currency = "USD",
            Exchange = "IDEALPRO",
        };

        var result = _translator.FromIbContract(contract);
        Assert.Equal("EUR.USD", result.Root);
        Assert.Equal(AssetClass.Forex, result.AssetClass);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public void FromIbContract_Crypto_MatchingEmbeddedQuote_Dot_Works()
    {
        var contract = new Contract
        {
            Symbol = "BTC.USD",
            SecType = "CRYPTO",
            Currency = "USD",
            Exchange = "PAXOS",
        };

        var result = _translator.FromIbContract(contract);
        Assert.Equal("BTC.USD", result.Root);
        Assert.Equal(AssetClass.Crypto, result.AssetClass);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public void FromIbContract_Crypto_MatchingEmbeddedQuote_Dash_Works()
    {
        var contract = new Contract
        {
            Symbol = "BTC-USD",
            SecType = "CRYPTO",
            Currency = "USD",
            Exchange = "PAXOS",
        };

        var result = _translator.FromIbContract(contract);
        Assert.Equal("BTC.USD", result.Root);
        Assert.Equal(AssetClass.Crypto, result.AssetClass);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public void FromIbContract_Forex_BareBase_Works()
    {
        var contract = new Contract
        {
            Symbol = "EUR",
            SecType = "CASH",
            Currency = "USD",
            Exchange = "IDEALPRO",
        };

        var result = _translator.FromIbContract(contract);
        Assert.Equal("EUR.USD", result.Root);
        Assert.Equal(AssetClass.Forex, result.AssetClass);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public void FromIbContract_Crypto_BareBase_Works()
    {
        var contract = new Contract
        {
            Symbol = "BTC",
            SecType = "CRYPTO",
            Currency = "USD",
            Exchange = "PAXOS",
        };

        var result = _translator.FromIbContract(contract);
        Assert.Equal("BTC.USD", result.Root);
        Assert.Equal(AssetClass.Crypto, result.AssetClass);
        Assert.Equal("USD", result.Currency);
    }

    // .Symbol ticker-extraction tests (CanonicalSymbol vs CanonicalInstrument split)
    [Fact]
    public void FromYahooSymbol_ReturnsInstrument_WhoseSymbolIsTickerOnly()
    {
        var instrument = _translator.FromYahooSymbol("BRK-B");

        Assert.Equal(AssetClass.Stock, instrument.AssetClass);
        Assert.Null(instrument.Strike);
        CanonicalSymbol symbol = instrument.Symbol;
        Assert.Equal(new CanonicalSymbol("BRK.B", "USD", null), symbol);
    }

    [Fact]
    public void FromIbContract_ReturnsInstrument_WhoseSymbolIsTickerOnly()
    {
        var contract = new Contract
        {
            Symbol = "AAPL",
            SecType = "STK",
            Currency = "USD",
            Exchange = "NYSE",
        };

        var instrument = _translator.FromIbContract(contract);

        Assert.Equal(AssetClass.Stock, instrument.AssetClass);
        Assert.Null(instrument.Strike);
        CanonicalSymbol symbol = instrument.Symbol;
        Assert.Equal(new CanonicalSymbol("AAPL", "USD", "XNYS"), symbol);
    }

    [Fact]
    public void OptionInstrument_ExposesUnderlyingTickerOnSymbol()
    {
        var msft = new CanonicalSymbol("MSFT", "USD");
        var expectedExpiration = new DateOnly(2027, 6, 18);
        var instrument = new CanonicalInstrument(
            msft,
            AssetClass.Option,
            expiration: expectedExpiration,
            strike: 200m,
            right: OptionRight.Call);

        var contract = _translator.ToIbContract(instrument);
        var restored = _translator.FromIbContract(contract);

        CanonicalSymbol underlying = restored.Symbol;
        Assert.Equal(new CanonicalSymbol("MSFT", "USD"), underlying);
        Assert.Equal(200m, restored.Strike);
        Assert.Equal(OptionRight.Call, restored.Right);
        Assert.Equal(expectedExpiration, restored.Expiration);
    }

    [Theory]
    [InlineData("DOGE-USD", "DOGE.USD")]
    [InlineData("AVAX-USD", "AVAX.USD")]
    [InlineData("MATIC-USD", "MATIC.USD")]
    [InlineData("LINK-USD", "LINK.USD")]
    public void FromYahooSymbol_MultiCharacterCryptoBases_ParseAndRoundTrip(string yahooTicker, string expectedRoot)
    {
        var instrument = _translator.FromYahooSymbol(yahooTicker);

        Assert.Equal(AssetClass.Crypto, instrument.AssetClass);
        Assert.Equal(expectedRoot, instrument.Root);
        Assert.Equal("USD", instrument.Currency);
        Assert.Equal(yahooTicker, _translator.ToYahooSymbol(instrument));
    }

    [Theory]
    [InlineData("brk-b", AssetClass.Stock, "BRK.B")]
    [InlineData("BF-b", AssetClass.Stock, "BF.B")]
    [InlineData("btc-usd", AssetClass.Crypto, "BTC.USD")]
    [InlineData("BTC-usd", AssetClass.Crypto, "BTC.USD")]
    [InlineData("doge-usd", AssetClass.Crypto, "DOGE.USD")]
    public void FromYahooSymbol_LowercaseCryptoAndClassShares_ParseCaseInsensitively(
        string yahooTicker,
        AssetClass expectedAssetClass,
        string expectedRoot)
    {
        var instrument = _translator.FromYahooSymbol(yahooTicker);

        Assert.Equal(expectedAssetClass, instrument.AssetClass);
        Assert.Equal(expectedRoot, instrument.Root);
        Assert.Equal("USD", instrument.Currency);
    }

    [Fact]
    public void FromIbContract_CryptoMultiCharacterBareBase_Parses()
    {
        var contract = new Contract
        {
            Symbol = "DOGE",
            SecType = "CRYPTO",
            Currency = "USD",
            Exchange = "PAXOS",
        };

        var instrument = _translator.FromIbContract(contract);

        Assert.Equal(AssetClass.Crypto, instrument.AssetClass);
        Assert.Equal("DOGE.USD", instrument.Root);
        Assert.Equal("USD", instrument.Currency);
    }

    [Fact]
    public void FromIbContract_FutureMonthOnlyContractMonth_NormalizesToFirstOfMonth()
    {
        var contract = new Contract
        {
            Symbol = "ES",
            SecType = "FUT",
            Currency = "USD",
            Exchange = "CME",
            LastTradeDateOrContractMonth = "202706",
        };

        var instrument = _translator.FromIbContract(contract);

        Assert.Equal(AssetClass.Future, instrument.AssetClass);
        Assert.Equal("ES", instrument.Root);
        Assert.Equal(new DateOnly(2027, 6, 1), instrument.Expiration);
    }

    [Fact]
    public void ToIbContract_InternationalStock_DoesNotReplaceDotsWithSpaces()
    {
        var instrument = new CanonicalInstrument("ABC.D", AssetClass.Stock, "EUR", "XETR");

        var contract = _translator.ToIbContract(instrument);

        Assert.Equal("ABC.D", contract.Symbol);
        Assert.Equal("STK", contract.SecType);
        Assert.Equal("EUR", contract.Currency);
        Assert.Equal("IBIS", contract.Exchange);
    }

    [Theory]
    [InlineData("DOGE-U")]
    [InlineData("DOGE-12")]
    [InlineData(".DE")]
    [InlineData("BRK-")]
    [InlineData("ES=F=X")]
    [InlineData("ABCDEFGHI-USD")]
    public void FromYahooSymbol_MalformedInputs_ThrowSymbolTranslationExceptionNotArgumentException(string input)
    {
        var ex = Assert.Throws<SymbolTranslationException>(() => _translator.FromYahooSymbol(input));

        Assert.Equal(input, ex.Symbol);
    }
}
