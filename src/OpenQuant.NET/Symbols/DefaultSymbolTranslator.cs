using System.Globalization;
using System.Text.RegularExpressions;
using IBApi;
using OpenQuant.Models;

namespace OpenQuant.Symbols;

/// <summary>
/// Default implementation of <see cref="ISymbolTranslator"/> that provides deterministic,
/// offline translation between <see cref="CanonicalInstrument"/> values and Yahoo Finance tickers
/// and Interactive Brokers <see cref="Contract"/> objects.
/// </summary>
public sealed class DefaultSymbolTranslator : ISymbolTranslator
{
    /// <summary>
    /// Regex for detecting single-character class-share format in IB stock symbols
    /// (e.g., "BRK B" → "BRK.B"). Includes a timeout to satisfy S6444.
    /// </summary>
    private static readonly Regex ClassSharePattern = new(
        "^(?<root>[A-Za-z0-9]+) (?<class>[A-Z])$",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    /// <summary>US stock exchange MIC codes supported for canonical stock symbols.</summary>
    private static readonly HashSet<string> UsStockExchanges = new(StringComparer.OrdinalIgnoreCase)
    {
        "XNYS",
        "XNAS",
        "ARCX",
    };

    /// <summary>
    /// Mapping from IB exchange names to MIC codes for US stock exchanges.
    /// Case-insensitive lookup.
    /// </summary>
    private static readonly Dictionary<string, string> UsIbExchangeToMic = new(StringComparer.OrdinalIgnoreCase)
    {
        { "NYSE", "XNYS" },
        { "NASDAQ", "XNAS" },
        { "AMEX", "ARCX" },
    };

    /// <summary>
    /// Regex for validating a syntactically valid unadorned US stock ticker symbol.
    /// Must be one or more dot-separated alphanumeric tokens.
    /// Compiled with timeout to satisfy S6444.
    /// </summary>
    private static readonly Regex UsStockTickerPattern = new(
        "^[A-Z0-9]+(\\.[A-Z0-9]+)*$",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// Regex for validating a Forex BASE.QUOTE currency root (e.g., "EUR.USD").
    /// Compiled with timeout to satisfy S6444.
    /// </summary>
    private static readonly Regex ForexRootPattern = new(
        "^[A-Z]{3}\\.[A-Z]{3}$",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// Regex for validating a Crypto BASE.QUOTE root with a 2-6 character alphanumeric base and
    /// 3-letter currency quote (e.g., "BTC.USD", "DOGE.USD", "MATIC.USD"). Assumes uppercase input.
    /// Compiled with timeout to satisfy S6444.
    /// </summary>
    private static readonly Regex CryptoRootPattern = new(
        "^[A-Z0-9]{2,6}\\.[A-Z]{3}$",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    /// <summary>Curated mapping from ISO 10383 MIC code to Yahoo suffix, IB exchange, and currency.</summary>
    private static readonly Dictionary<string, (string YahooSuffix, string IbExchange, string Currency)> InternationalEquityTable = new(StringComparer.OrdinalIgnoreCase)
    {
        { "XTKS", (".T", "TYO", "JPY") },
        { "XETR", (".DE", "IBIS", "EUR") },
        { "XLON", (".L", "LSE", "GBP") },
        { "XTOR", (".TO", "TSX", "CAD") },
        { "XASX", (".AX", "ASX", "AUD") },
        { "XHKG", (".HK", "HKEX", "HKD") },
        { "XPAR", (".PA", "SBF", "EUR") },
        { "XSWX", (".SW", "SWX", "CHF") },
        { "XAMS", (".AS", "AEB", "EUR") },
    };

    /// <summary>Reverse lookup: IB exchange name → MIC code.</summary>
    private static readonly Dictionary<string, string> IbExchangeToMic = InternationalEquityTable.ToDictionary(
        pair => pair.Value.IbExchange,
        pair => pair.Key,
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Canonical index root → (Yahoo ticker, IB exchange).</summary>
    private static readonly Dictionary<string, (string YahooTicker, string IbExchange)> IndexTable = new(StringComparer.OrdinalIgnoreCase)
    {
        { "SPX", ("^GSPC", "CBOE") },
        { "NDX", ("^NDX", "NASDAQ") },
        { "DJI", ("^DJI", "NYSE") },
        { "RUT", ("^RUT", "CBOE") },
        { "VIX", ("^VIX", "CBOE") },
    };

    /// <summary>Yahoo index ticker → canonical root.</summary>
    private static readonly Dictionary<string, string> YahooIndexToRoot = IndexTable.ToDictionary(
        pair => pair.Value.YahooTicker,
        pair => pair.Key,
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Canonical futures root → (Yahoo ticker, IB exchange).</summary>
    private static readonly Dictionary<string, (string YahooTicker, string IbExchange)> FuturesTable = new(StringComparer.OrdinalIgnoreCase)
    {
        { "ES", ("ES=F", "CME") },
        { "NQ", ("NQ=F", "CME") },
        { "YM", ("YM=F", "CBOT") },
        { "CL", ("CL=F", "NYMEX") },
        { "GC", ("GC=F", "COMEX") },
    };

    /// <summary>Yahoo futures ticker → canonical root.</summary>
    private static readonly Dictionary<string, string> YahooFutureToRoot = FuturesTable.ToDictionary(
        pair => pair.Value.YahooTicker,
        pair => pair.Key,
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Known crypto base currencies used to distinguish invalid crypto tickers
    /// (e.g. "BTC-U") from class-share stocks (e.g. "BRK-B").
    /// </summary>
    private static readonly HashSet<string> KnownCryptoBases = new(StringComparer.OrdinalIgnoreCase)
    {
        "BTC", "ETH", "XRP", "LTC", "BCH", "BNB", "SOL", "ADA", "DOGE", "DOT",
        "AVAX", "LINK", "MATIC", "UNI", "ATOM", "XLM", "ETC", "FIL", "TRX", "APT",
        "ARB", "OP", "NEAR", "ICP", "HBAR", "VET", "ALGO", "QNT", "AAVE", "MKR",
    };

    /// <summary>Gets the singleton instance.</summary>
    public static DefaultSymbolTranslator Instance { get; } = new();

    /// <inheritdoc />
    public string ToYahooSymbol(CanonicalInstrument instrument)
    {
        ArgumentNullException.ThrowIfNull(instrument);

        var result = instrument.AssetClass switch
        {
            AssetClass.Stock => ToYahooStock(instrument),
            AssetClass.Index => ToYahooIndex(instrument),
            AssetClass.Option => throw new SymbolTranslationException(
                "Yahoo Finance does not support option-chain history via its chart API.",
                instrument.Root),
            AssetClass.Future => ToYahooFuture(instrument),
            AssetClass.Forex => ToYahooForex(instrument),
            AssetClass.Crypto => ToYahooCrypto(instrument),
            _ => throw new SymbolTranslationException(
                $"Unsupported asset class: {instrument.AssetClass}.",
                instrument.Root),
        };

        return result;
    }

    /// <inheritdoc />
    public CanonicalInstrument FromYahooSymbol(string symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        try
        {
            return ParseYahooSymbol(symbol);
        }
        catch (ArgumentException ex)
        {
            throw new SymbolTranslationException(
                $"Cannot map Yahoo ticker '{symbol}' to a canonical instrument: {ex.Message}",
                symbol,
                ex);
        }
    }

    /// <inheritdoc />
    public Contract ToIbContract(CanonicalInstrument instrument)
    {
        ArgumentNullException.ThrowIfNull(instrument);

        var contract = instrument.AssetClass switch
        {
            AssetClass.Stock => ToIbStock(instrument),
            AssetClass.Index => ToIbIndex(instrument),
            AssetClass.Option => ToIbOption(instrument),
            AssetClass.Future => ToIbFuture(instrument),
            AssetClass.Forex => ToIbForex(instrument),
            AssetClass.Crypto => ToIbCrypto(instrument),
            _ => throw new SymbolTranslationException(
                $"Unsupported asset class: {instrument.AssetClass}.",
                instrument.Root),
        };

        return contract;
    }

    /// <inheritdoc />
    public CanonicalInstrument FromIbContract(Contract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);

        var secType = contract.SecType?.ToUpperInvariant() ?? string.Empty;

        try
        {
            return secType switch
            {
                "STK" => FromIbStock(contract),
                "IND" => FromIbIndex(contract),
                "OPT" => FromIbOption(contract),
                "FUT" => FromIbFuture(contract),
                "CASH" => FromIbForex(contract),
                "CRYPTO" => FromIbCrypto(contract),
                _ => throw new SymbolTranslationException(
                    $"Unsupported IB security type: {contract.SecType}.",
                    contract.Symbol),
            };
        }
        catch (ArgumentException ex)
        {
            throw new SymbolTranslationException(
                $"Cannot map IB contract for symbol '{contract.Symbol}' to a canonical instrument: {ex.Message}",
                contract.Symbol,
                ex);
        }
    }

    private static string ToYahooStock(CanonicalInstrument instrument)
    {
        if (instrument.ExchangeMic is not null)
        {
            if (InternationalEquityTable.TryGetValue(instrument.ExchangeMic, out var intlInfo))
            {
                return instrument.Root + intlInfo.YahooSuffix;
            }

            if (!UsStockExchanges.Contains(instrument.ExchangeMic))
            {
                throw new SymbolTranslationException(
                    $"Unsupported exchange MIC '{instrument.ExchangeMic}' for stock '{instrument.Root}'.",
                    instrument.Root);
            }
        }

        return instrument.Root.Replace('.', '-');
    }

    private static string ToYahooIndex(CanonicalInstrument instrument)
    {
        if (!IndexTable.TryGetValue(instrument.Root, out var indexInfo))
        {
            throw new SymbolTranslationException(
                $"Cannot map index '{instrument.Root}' to a Yahoo Finance ticker.",
                instrument.Root);
        }

        return indexInfo.YahooTicker;
    }

    private static string ToYahooFuture(CanonicalInstrument instrument)
    {
        if (!FuturesTable.TryGetValue(instrument.Root, out var futureInfo))
        {
            throw new SymbolTranslationException(
                $"Cannot map future '{instrument.Root}' to a Yahoo Finance ticker.",
                instrument.Root);
        }

        return futureInfo.YahooTicker;
    }

    private static string ToYahooForex(CanonicalInstrument instrument)
    {
        // Root shape BASE.QUOTE is guaranteed by CanonicalInstrument validation for Forex.
        var parts = instrument.Root.Split('.');
        return parts[0] + parts[1] + "=X";
    }

    private static string ToYahooCrypto(CanonicalInstrument instrument)
    {
        // Root shape BASE.QUOTE is guaranteed by CanonicalInstrument validation for Crypto.
        var parts = instrument.Root.Split('.');
        return parts[0] + "-" + parts[1];
    }

    private static CanonicalInstrument ParseYahooSymbol(string symbol)
    {
        // Forex tickers end with '=X' (format: XXXXXX=X, exactly 8 characters).
        // Must also validate that the base quote is at least 6 characters
        // (two 3-letter currency codes) to reject malformed tickers like "EUR=X".
        if (symbol.EndsWith("=X", StringComparison.OrdinalIgnoreCase))
        {
            var baseQuote = symbol[..^2];
            if (baseQuote.Length < 6)
            {
                throw new SymbolTranslationException(
                    $"Invalid forex Yahoo ticker: '{symbol}'. Expected at least 6 characters.",
                    symbol);
            }

            if (symbol.Length != 8)
            {
                // Length > 8 but still ends with =X — not a valid forex format.
                throw new SymbolTranslationException(
                    $"Invalid forex Yahoo ticker: '{symbol}'. Expected exactly 8 characters (BASEQUOTE=X).",
                    symbol);
            }

            return FromYahooForex(symbol);
        }

        // Check for malformed forex (contains =X but doesn't end with =X).
        if (symbol.Contains("=X", StringComparison.OrdinalIgnoreCase)
            && !symbol.EndsWith("=X", StringComparison.OrdinalIgnoreCase))
        {
            throw new SymbolTranslationException(
                $"Invalid forex Yahoo ticker: '{symbol}'. Ticker contains '=X' but is not a valid forex format.",
                symbol);
        }

        // Futures tickers end with '=F' (format: XX=F, exactly 4 characters).
        if (symbol.EndsWith("=F", StringComparison.OrdinalIgnoreCase)
            && symbol.Length == 4)
        {
            return FromYahooFuture(symbol);
        }

        // Reject malformed futures: '=F' suffix but wrong length.
        if (symbol.EndsWith("=F", StringComparison.OrdinalIgnoreCase))
        {
            throw new SymbolTranslationException(
                $"Invalid futures Yahoo ticker: '{symbol}'. Expected exactly 4 characters (XX=F).",
                symbol);
        }

        // Check for malformed futures (contains =F but doesn't end with =F).
        if (symbol.Contains("=F", StringComparison.OrdinalIgnoreCase)
            && !symbol.EndsWith("=F", StringComparison.OrdinalIgnoreCase))
        {
            throw new SymbolTranslationException(
                $"Invalid futures Yahoo ticker: '{symbol}'. Ticker contains '=F' but is not a valid futures format.",
                symbol);
        }

        // Yahoo index tickers start with '^'.
        if (symbol.StartsWith("^", StringComparison.Ordinal))
        {
            return FromYahooIndex(symbol);
        }

        // Yahoo international equity: dot followed by a known MIC suffix (1-4 chars).
        var dotIndex = symbol.LastIndexOf('.');
        if (dotIndex > 0 && dotIndex < symbol.Length - 1)
        {
            var suffix = symbol[(dotIndex + 1)..];
            if (suffix.Length >= 1 && suffix.Length <= 4)
            {
                var yahooSuffix = "." + suffix;
                var mic = InternationalEquityTable
                    .FirstOrDefault(p => string.Equals(p.Value.YahooSuffix, yahooSuffix, StringComparison.OrdinalIgnoreCase))
                    .Key;
                if (mic is not null)
                {
                    var root = symbol[..dotIndex];
                    var intlInfo = InternationalEquityTable[mic];
                    return new CanonicalInstrument(root, AssetClass.Stock, intlInfo.Currency, mic);
                }

                throw new SymbolTranslationException(
                    $"Cannot map Yahoo international equity ticker '{symbol}' (unknown MIC suffix '.{suffix}').",
                    symbol);
            }

            // Non-1-to-4-character suffix after dot is not a valid Yahoo international equity format.
            throw new SymbolTranslationException(
                $"Cannot map Yahoo international equity ticker '{symbol}' (invalid MIC suffix '.{suffix}').",
                symbol);
        }

        // Handle dash-containing tickers: crypto, class-share, or invalid.
        var dashIndex = symbol.LastIndexOf('-');
        if (dashIndex > 0 && dashIndex < symbol.Length - 1)
        {
            var basePart = symbol[..dashIndex];
            var quote = symbol[(dashIndex + 1)..];

            // Check if the base is a known crypto base (e.g., BTC, ETH).
            var isKnownCryptoBase = KnownCryptoBases.Contains(basePart);

            if (isKnownCryptoBase)
            {
                // Known crypto base: must have a valid 3-letter currency quote (case-insensitive).
                if (quote.Length == 3 && quote.All(char.IsAsciiLetter))
                {
                    return FromYahooCrypto(symbol);
                }

                // Invalid crypto format (e.g., BTC-U, BTC-123).
                throw new SymbolTranslationException(
                    $"Invalid crypto Yahoo ticker: '{symbol}'. Expected format BASE-QUOTE where QUOTE is a 3-letter currency code.",
                    symbol);
            }

            // Not a known crypto base — check for class-share (e.g., BRK-B → BRK.B, case-insensitive).
            if (quote.Length == 1 && char.IsAsciiLetter(quote[0])
                && basePart.Length > 0 && basePart.All(c => char.IsAsciiLetter(c) || c == '-'))
            {
                return new CanonicalInstrument(symbol.Replace('-', '.'), AssetClass.Stock, "USD", null);
            }

            // Invalid format: dash found but doesn't match crypto or class-share.
            throw new SymbolTranslationException(
                $"Invalid Yahoo ticker: '{symbol}'.",
                symbol);
        }

        // Default: assume US stock (no special separator found).
        // Validate the symbol is a syntactically valid ticker.
        var normalizedSymbol = symbol.ToUpperInvariant();
        if (!UsStockTickerPattern.IsMatch(normalizedSymbol))
        {
            throw new SymbolTranslationException(
                $"Invalid Yahoo ticker: '{symbol}'. Must be a valid unadorned ticker symbol.",
                symbol);
        }

        return new CanonicalInstrument(normalizedSymbol, AssetClass.Stock, "USD", null);
    }

    private static CanonicalInstrument FromYahooForex(string yahooSymbol)
    {
        var baseQuote = yahooSymbol[..^2].ToUpperInvariant();
        if (baseQuote.Length != 6 || !baseQuote.All(char.IsAsciiLetterUpper))
        {
            throw new SymbolTranslationException(
                $"Invalid forex Yahoo ticker: '{yahooSymbol}'. Expected six uppercase currency letters before '=X'.",
                yahooSymbol);
        }

        var baseCurrency = baseQuote[..3];
        var quoteCurrency = baseQuote[3..];

        return new CanonicalInstrument(
            baseCurrency + "." + quoteCurrency,
            AssetClass.Forex,
            quoteCurrency,
            null);
    }

    private static CanonicalInstrument FromYahooFuture(string yahooSymbol)
    {
        if (!YahooFutureToRoot.TryGetValue(yahooSymbol, out var mappedRoot))
        {
            throw new SymbolTranslationException(
                $"Cannot map Yahoo future ticker '{yahooSymbol}' to a canonical instrument.",
                yahooSymbol);
        }

        // Yahoo Finance futures tickers (e.g., "ES=F") do not encode expiration.
        // Expiration is required only when translating to an IB contract.
        return new CanonicalInstrument(
            mappedRoot,
            AssetClass.Future,
            "USD",
            null,
            expiration: null);
    }

    private static CanonicalInstrument FromYahooCrypto(string yahooSymbol)
    {
        var dashIndex = yahooSymbol.LastIndexOf('-');
        if (dashIndex <= 0)
        {
            throw new SymbolTranslationException(
                $"Invalid crypto Yahoo ticker: '{yahooSymbol}'.",
                yahooSymbol);
        }

        var baseCurrency = yahooSymbol[..dashIndex].ToUpperInvariant();
        var quoteCurrency = yahooSymbol[(dashIndex + 1)..].ToUpperInvariant();

        if (baseCurrency.Length is < 2 or > 6 || !baseCurrency.All(char.IsAsciiLetterOrDigit))
        {
            throw new SymbolTranslationException(
                $"Invalid crypto Yahoo ticker: '{yahooSymbol}'. Base must be 2-6 alphanumeric characters.",
                yahooSymbol);
        }

        // Validate that the quote is exactly 3 ASCII letters (ISO 4217 currency), normalized to uppercase.
        if (quoteCurrency.Length != 3 || !quoteCurrency.All(char.IsAsciiLetter))
        {
            throw new SymbolTranslationException(
                $"Invalid crypto Yahoo ticker: '{yahooSymbol}'. Quote must be exactly 3 ASCII letters.",
                yahooSymbol);
        }

        return new CanonicalInstrument(
            baseCurrency + "." + quoteCurrency,
            AssetClass.Crypto,
            quoteCurrency,
            null);
    }

    private static CanonicalInstrument FromYahooIndex(string yahooSymbol)
    {
        if (!YahooIndexToRoot.TryGetValue(yahooSymbol, out var root))
        {
            throw new SymbolTranslationException(
                $"Cannot map Yahoo index ticker '{yahooSymbol}' to a canonical instrument.",
                yahooSymbol);
        }

        return new CanonicalInstrument(root, AssetClass.Index, "USD", null);
    }

    private static Contract ToIbStock(CanonicalInstrument instrument)
    {
        if (instrument.ExchangeMic is not null
            && !UsStockExchanges.Contains(instrument.ExchangeMic)
            && !InternationalEquityTable.ContainsKey(instrument.ExchangeMic))
        {
            throw new SymbolTranslationException(
                $"Unsupported exchange MIC '{instrument.ExchangeMic}' for stock '{instrument.Root}'.",
                instrument.Root);
        }

        if (instrument.ExchangeMic is not null && InternationalEquityTable.TryGetValue(instrument.ExchangeMic, out var intlInfo))
        {
            return new Contract
            {
                Symbol = instrument.Root,
                SecType = "STK",
                Currency = intlInfo.Currency,
                Exchange = intlInfo.IbExchange,
            };
        }

        return new Contract
        {
            Symbol = instrument.Root.Replace('.', ' '),
            SecType = "STK",
            Currency = "USD",
            Exchange = "SMART",
        };
    }

    private static Contract ToIbIndex(CanonicalInstrument instrument)
    {
        if (!IndexTable.TryGetValue(instrument.Root, out var indexInfo))
        {
            throw new SymbolTranslationException(
                $"Cannot map index '{instrument.Root}' to an IB contract.",
                instrument.Root);
        }

        return new Contract
        {
            Symbol = instrument.Root,
            SecType = "IND",
            Currency = "USD",
            Exchange = indexInfo.IbExchange,
        };
    }

    private static Contract ToIbOption(CanonicalInstrument instrument)
    {
        var right = instrument.Right == OptionRight.Call ? "C" : "P";
        var strike = instrument.Strike ?? throw new SymbolTranslationException(
            "Option canonical instrument requires a strike price.",
            instrument.Root);

        return new Contract
        {
            Symbol = instrument.Root,
            SecType = "OPT",
            Currency = instrument.Currency ?? "USD",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = instrument.Expiration!.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            Strike = (double)strike,
            Right = right,
            Multiplier = instrument.Multiplier ?? "100",
        };
    }

    private static Contract ToIbFuture(CanonicalInstrument instrument)
    {
        if (!FuturesTable.TryGetValue(instrument.Root, out var futureInfo))
        {
            throw new SymbolTranslationException(
                $"Cannot map future '{instrument.Root}' to an IB contract.",
                instrument.Root);
        }

        if (instrument.Expiration is null)
        {
            throw new SymbolTranslationException("Future contract requires an Expiration date.", instrument.Root);
        }

        return new Contract
        {
            Symbol = instrument.Root,
            SecType = "FUT",
            Currency = instrument.Currency ?? "USD",
            Exchange = futureInfo.IbExchange,
            LastTradeDateOrContractMonth = instrument.Expiration.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
        };
    }

    private static Contract ToIbForex(CanonicalInstrument instrument)
    {
        return new Contract
        {
            Symbol = instrument.Root,
            SecType = "CASH",
            Currency = instrument.Currency,
            Exchange = "IDEALPRO",
        };
    }

    private static Contract ToIbCrypto(CanonicalInstrument instrument)
    {
        return new Contract
        {
            Symbol = instrument.Root.Split('.')[0],
            SecType = "CRYPTO",
            Currency = instrument.Currency,
            Exchange = "PAXOS",
        };
    }

    private static CanonicalInstrument FromIbStock(Contract contract)
    {
        var symbol = (contract.Symbol ?? string.Empty).Trim();

        // Check for US IB exchange first (NYSE, NASDAQ, AMEX) with USD currency.
        if (UsIbExchangeToMic.TryGetValue(contract.Exchange, out var usMic)
            && string.Equals(contract.Currency, "USD", StringComparison.OrdinalIgnoreCase))
        {
            var root = NormalizeUsStockRoot(symbol);
            if (!UsStockTickerPattern.IsMatch(root))
            {
                throw new SymbolTranslationException(
                    $"Invalid US stock ticker: '{symbol}'.",
                    contract.Symbol);
            }

            return new CanonicalInstrument(root, AssetClass.Stock, "USD", usMic);
        }

        // Check for SMART + USD → default US stock behavior.
        if (string.Equals(contract.Exchange, "SMART", StringComparison.OrdinalIgnoreCase)
            && string.Equals(contract.Currency, "USD", StringComparison.OrdinalIgnoreCase))
        {
            var root = NormalizeUsStockRoot(symbol);
            if (!UsStockTickerPattern.IsMatch(root))
            {
                throw new SymbolTranslationException(
                    $"Invalid US stock ticker: '{symbol}'.",
                    contract.Symbol);
            }

            return new CanonicalInstrument(root, AssetClass.Stock, "USD", null);
        }

        // Look up MIC by IB exchange name (reverse lookup from curated table).
        if (contract.Exchange is not null && IbExchangeToMic.TryGetValue(contract.Exchange, out var mic))
        {
            var intlInfo = InternationalEquityTable[mic];
            try
            {
                return new CanonicalInstrument(symbol, AssetClass.Stock, intlInfo.Currency, mic);
            }
            catch (ArgumentException ex)
            {
                throw new SymbolTranslationException(
                    $"Cannot map IB stock contract '{symbol}' on exchange '{contract.Exchange}' to a canonical instrument.",
                    contract.Symbol,
                    ex);
            }
        }

        throw new SymbolTranslationException(
            $"Cannot map IB stock contract '{symbol}' (Exchange={contract.Exchange}, Currency={contract.Currency}) to a canonical instrument.",
            contract.Symbol);
    }

    /// <summary>
    /// Normalizes an IB stock symbol to a canonical root by handling class-share
    /// and multi-token space-separated formats (e.g., "BRK B" → "BRK.B", "A B C" → "A.B.C").
    /// </summary>
    /// <param name="symbol">The IB stock symbol to normalize.</param>
    /// <returns>The canonical root (e.g., "BRK.B", "A.B.C", or uppercased original).</returns>
    /// <exception cref="SymbolTranslationException">
    /// Thrown when the symbol contains spaces but has multi-character tokens.
    /// </exception>
    private static string NormalizeUsStockRoot(string symbol)
    {
        // Check for class share format: "BRK B" → "BRK.B" (single trailing token only).
        var match = ClassSharePattern.Match(symbol);
        if (match.Success)
        {
            return match.Groups["root"].Value + "." + match.Groups["class"].Value;
        }

        // Handle multi-token space-separated symbols (e.g., "A B C" → "A.B.C").
        if (symbol.Contains(' ', StringComparison.Ordinal))
        {
            var tokens = symbol.Split(' ');
            if (tokens.Any(t => t.Length != 1))
            {
                throw new SymbolTranslationException(
                    $"Ambiguous or unsupported IB stock symbol '{symbol}'. Only single-character class-share spaces (e.g. 'BRK B') are supported.",
                    symbol);
            }

            return string.Join(".", tokens);
        }

        return symbol.ToUpperInvariant();
    }

    private static CanonicalInstrument FromIbIndex(Contract contract)
    {
        var symbol = contract.Symbol ?? string.Empty;

        if (!IndexTable.TryGetValue(symbol, out var indexInfo))
        {
            throw new SymbolTranslationException(
                $"Cannot map IB index '{symbol}' to a canonical instrument.",
                contract.Symbol);
        }

        // Validate the IB exchange matches the table's exchange or is "SMART" (both acceptable).
        if (contract.Exchange is not null
            && !string.Equals(contract.Exchange, indexInfo.IbExchange, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(contract.Exchange, "SMART", StringComparison.OrdinalIgnoreCase))
        {
            throw new SymbolTranslationException(
                $"Cannot map IB index '{symbol}' on exchange '{contract.Exchange}'. Expected '{indexInfo.IbExchange}' or 'SMART'.",
                contract.Symbol);
        }

        return new CanonicalInstrument(symbol, AssetClass.Index, "USD", null);
    }

    private static CanonicalInstrument FromIbOption(Contract contract)
    {
        var symbol = contract.Symbol ?? string.Empty;
        var rightChar = (contract.Right ?? string.Empty).ToUpperInvariant();
        var right = rightChar switch
        {
            "C" => OptionRight.Call,
            "P" => OptionRight.Put,
            _ => throw new SymbolTranslationException(
                $"Cannot map IB option right '{contract.Right}' to a canonical instrument.",
                contract.Symbol),
        };

        if (string.IsNullOrWhiteSpace(contract.LastTradeDateOrContractMonth))
        {
            throw new SymbolTranslationException(
                $"IB option contract is missing expiration date.",
                contract.Symbol);
        }

        DateOnly expiration;
        try
        {
            expiration = DateOnly.ParseExact(contract.LastTradeDateOrContractMonth, "yyyyMMdd", CultureInfo.InvariantCulture);
        }
        catch (FormatException ex)
        {
            throw new SymbolTranslationException(
                $"Cannot parse IB option expiration '{contract.LastTradeDateOrContractMonth}' for symbol '{symbol}'.",
                contract.Symbol,
                ex);
        }

        var strikeValue = contract.Strike;
        if (!double.IsFinite(strikeValue) || strikeValue <= 0)
        {
            throw new SymbolTranslationException(
                $"Invalid IB option strike '{strikeValue}' for symbol '{symbol}'.",
                contract.Symbol);
        }

        decimal strikeDecimal;
        try
        {
            strikeDecimal = (decimal)strikeValue;
        }
        catch (OverflowException ex)
        {
            throw new SymbolTranslationException(
                $"IB option strike '{strikeValue}' for symbol '{symbol}' is out of decimal range.",
                contract.Symbol,
                ex);
        }

        return new CanonicalInstrument(
            symbol,
            AssetClass.Option,
            contract.Currency,
            null,
            expiration,
            strikeDecimal,
            right,
            string.IsNullOrWhiteSpace(contract.Multiplier) ? null : contract.Multiplier);
    }

    private static CanonicalInstrument FromIbFuture(Contract contract)
    {
        var symbol = contract.Symbol ?? string.Empty;

        if (!FuturesTable.TryGetValue(symbol, out var futureInfo))
        {
            throw new SymbolTranslationException(
                $"Cannot map IB future '{symbol}' to a canonical instrument.",
                contract.Symbol);
        }

        // Validate the IB exchange matches the mapped exchange.
        if (contract.Exchange is not null
            && !string.Equals(contract.Exchange, futureInfo.IbExchange, StringComparison.OrdinalIgnoreCase))
        {
            throw new SymbolTranslationException(
                $"Cannot map IB future '{symbol}' on exchange '{contract.Exchange}'. Expected '{futureInfo.IbExchange}'.",
                contract.Symbol);
        }

        if (string.IsNullOrWhiteSpace(contract.LastTradeDateOrContractMonth))
        {
            throw new SymbolTranslationException(
                $"IB future contract is missing expiration date.",
                contract.Symbol);
        }

        // IB futures may report a full expiry date (yyyyMMdd) or a contract month (yyyyMM).
        // Month-only values are normalized to the first day of that month.
        DateOnly expiration;
        try
        {
            string rawExpiry = contract.LastTradeDateOrContractMonth.Trim();
            expiration = rawExpiry.Length == 6
                ? DateOnly.ParseExact(rawExpiry, "yyyyMM", CultureInfo.InvariantCulture)
                : DateOnly.ParseExact(rawExpiry, "yyyyMMdd", CultureInfo.InvariantCulture);
        }
        catch (FormatException ex)
        {
            throw new SymbolTranslationException(
                $"Cannot parse IB future expiration '{contract.LastTradeDateOrContractMonth}' for symbol '{symbol}'.",
                contract.Symbol,
                ex);
        }

        return new CanonicalInstrument(
            symbol,
            AssetClass.Future,
            string.IsNullOrWhiteSpace(contract.Currency) ? "USD" : contract.Currency,
            null,
            expiration);
    }

    private static CanonicalInstrument FromIbForex(Contract contract)
    {
        var symbol = (contract.Symbol ?? string.Empty).Trim();

        if (!string.Equals(contract.SecType, "CASH", StringComparison.OrdinalIgnoreCase))
        {
            throw new SymbolTranslationException(
                $"Expected CASH security type for forex, got '{contract.SecType}'.",
                contract.Symbol);
        }

        // Validate currency: must be non-null, non-whitespace, exactly 3 ASCII letters.
        var currency = contract.Currency;
        if (string.IsNullOrWhiteSpace(currency) || currency.Length != 3 || !currency.All(char.IsAsciiLetter))
        {
            throw new SymbolTranslationException(
                $"Invalid forex currency '{contract.Currency}'. Must be exactly 3 ASCII letters.",
                contract.Symbol);
        }

        currency = currency.ToUpperInvariant();

        // Normalize symbol: handle cases where Symbol contains BASE.QUOTE, BASE-QUOTE, or just BASE.
        // Replace dashes with dots for uniform parsing.
        var normalizedSymbol = symbol.Replace('-', '.');
        var segments = normalizedSymbol.Split('.');

        if (segments.Length == 1)
        {
            // Bare IB base symbol (e.g., "EUR" for forex, "BTC" for crypto).
            var bareBasePart = symbol.ToUpperInvariant();
            var bareRoot = bareBasePart + "." + currency;

            if (!ForexRootPattern.IsMatch(bareRoot))
            {
                throw new SymbolTranslationException(
                    $"Invalid forex root '{bareRoot}'. Expected BASE.QUOTE format.",
                    contract.Symbol);
            }

            return new CanonicalInstrument(
                bareRoot,
                AssetClass.Forex,
                currency,
                null);
        }

        // Must have exactly 2 segments, both non-empty.
        if (segments.Length != 2 || string.IsNullOrEmpty(segments[0]) || string.IsNullOrEmpty(segments[1]))
        {
            throw new SymbolTranslationException(
                $"Invalid forex symbol '{symbol}'. Expected exactly two dot-separated segments (BASE.QUOTE).",
                contract.Symbol);
        }

        // Segment 1 (quote) must match contract.Currency (case-insensitive), and be 3 ASCII letters.
        if (!string.Equals(segments[1], currency, StringComparison.OrdinalIgnoreCase)
            || segments[1].Length != 3
            || !segments[1].All(char.IsAsciiLetter))
        {
            throw new SymbolTranslationException(
                $"Forex embedded quote '{segments[1]}' does not match contract currency '{currency}'.",
                contract.Symbol);
        }

        var basePart = segments[0].ToUpperInvariant();
        var root = basePart + "." + currency;

        // Validate the root matches BASE.QUOTE pattern.
        if (!ForexRootPattern.IsMatch(root))
        {
            throw new SymbolTranslationException(
                $"Invalid forex root '{root}'. Expected BASE.QUOTE format.",
                contract.Symbol);
        }

        return new CanonicalInstrument(
            root,
            AssetClass.Forex,
            currency,
            null);
    }

    private static CanonicalInstrument FromIbCrypto(Contract contract)
    {
        var symbol = (contract.Symbol ?? string.Empty).Trim();

        // Validate currency: must be non-null, non-whitespace, exactly 3 ASCII letters.
        var currency = contract.Currency;
        if (string.IsNullOrWhiteSpace(currency) || currency.Length != 3 || !currency.All(char.IsAsciiLetter))
        {
            throw new SymbolTranslationException(
                $"Invalid crypto currency '{contract.Currency}'. Must be exactly 3 ASCII letters.",
                contract.Symbol);
        }

        currency = currency.ToUpperInvariant();

        // Normalize symbol: handle cases where Symbol contains BASE.QUOTE, BASE-QUOTE, or just BASE.
        var normalizedSymbol = symbol.Replace('-', '.');
        var segments = normalizedSymbol.Split('.');

        if (segments.Length == 1)
        {
            // Bare IB base symbol (e.g., "BTC" for crypto).
            var bareBasePart = symbol.ToUpperInvariant();
            var bareRoot = bareBasePart + "." + currency;

            if (!CryptoRootPattern.IsMatch(bareRoot))
            {
                throw new SymbolTranslationException(
                    $"Invalid crypto root '{bareRoot}'. Expected BASE.QUOTE with a 2-6 character alphanumeric base and 3-letter currency quote.",
                    contract.Symbol);
            }

            return new CanonicalInstrument(
                bareRoot,
                AssetClass.Crypto,
                currency,
                null);
        }

        // Must have exactly 2 segments, both non-empty.
        if (segments.Length != 2 || string.IsNullOrEmpty(segments[0]) || string.IsNullOrEmpty(segments[1]))
        {
            throw new SymbolTranslationException(
                $"Invalid crypto symbol '{symbol}'. Expected exactly two dot-separated segments (BASE.QUOTE).",
                contract.Symbol);
        }

        // Segment 1 (quote) must match contract.Currency (case-insensitive), and be 3 ASCII letters.
        if (!string.Equals(segments[1], currency, StringComparison.OrdinalIgnoreCase)
            || segments[1].Length != 3
            || !segments[1].All(char.IsAsciiLetter))
        {
            throw new SymbolTranslationException(
                $"Crypto embedded quote '{segments[1]}' does not match contract currency '{currency}'.",
                contract.Symbol);
        }

        var basePart = segments[0].ToUpperInvariant();
        var root = basePart + "." + currency;

        // Validate the root matches Crypto BASE.QUOTE pattern.
        if (!CryptoRootPattern.IsMatch(root))
        {
            throw new SymbolTranslationException(
                $"Invalid crypto root '{root}'. Expected BASE.QUOTE with a 2-6 character alphanumeric base and 3-letter currency quote.",
                contract.Symbol);
        }

        return new CanonicalInstrument(
            root,
            AssetClass.Crypto,
            currency,
            null);
    }
}
