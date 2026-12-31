using System.Globalization;
using System.Text.RegularExpressions;
using IBApi;
using OpenQuant.Models;
using OpenQuant.Symbols;

namespace OpenQuant.Symbols;

/// <summary>
/// Default implementation of <see cref="ISymbolTranslator"/> that provides deterministic,
/// offline translation between <see cref="CanonicalSymbol"/> values and Yahoo Finance tickers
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
    public string ToYahooSymbol(CanonicalSymbol symbol)
    {
        if (symbol is null)
        {
            throw new ArgumentNullException(nameof(symbol));
        }

        var result = symbol.AssetClass switch
        {
            AssetClass.Stock => ToYahooStock(symbol),
            AssetClass.Index => ToYahooIndex(symbol),
            AssetClass.Option => throw new SymbolTranslationException(
                "Yahoo Finance does not support option-chain history via its chart API.",
                symbol.Root),
            AssetClass.Future => ToYahooFuture(symbol),
            AssetClass.Forex => ToYahooForex(symbol),
            AssetClass.Crypto => ToYahooCrypto(symbol),
            _ => throw new SymbolTranslationException(
                $"Unsupported asset class: {symbol.AssetClass}.",
                symbol.Root),
        };

        return result;
    }

    /// <inheritdoc />
    public CanonicalSymbol FromYahooSymbol(string symbol)
    {
        if (symbol is null)
        {
            throw new ArgumentNullException(nameof(symbol));
        }

        // Forex tickers end with '=X' (format: XXXXXX=X, exactly 8 characters).
        // Must also validate that the base quote is at least 6 characters
        // (two 3-letter currency codes) to reject malformed tickers like "EUR=X".
        if (symbol.EndsWith("=X", StringComparison.Ordinal))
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
        if (symbol.Contains("=X", StringComparison.Ordinal)
            && !symbol.EndsWith("=X", StringComparison.Ordinal))
        {
            throw new SymbolTranslationException(
                $"Invalid forex Yahoo ticker: '{symbol}'. Ticker contains '=X' but is not a valid forex format.",
                symbol);
        }

        // Futures tickers end with '=F' (format: XX=F, exactly 4 characters).
        if (symbol.EndsWith("=F", StringComparison.Ordinal)
            && symbol.Length == 4)
        {
            return FromYahooFuture(symbol);
        }

        // Reject malformed futures: '=F' suffix but wrong length.
        if (symbol.EndsWith("=F", StringComparison.Ordinal))
        {
            throw new SymbolTranslationException(
                $"Invalid futures Yahoo ticker: '{symbol}'. Expected exactly 4 characters (XX=F).",
                symbol);
        }

        // Check for malformed futures (contains =F but doesn't end with =F).
        if (symbol.Contains("=F", StringComparison.Ordinal)
            && !symbol.EndsWith("=F", StringComparison.Ordinal))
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
                    return new CanonicalSymbol(root, AssetClass.Stock, null, mic);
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
                // Known crypto base: must have a valid 3-letter uppercase quote.
                if (quote.Length == 3 && quote.All(char.IsAsciiLetterUpper))
                {
                    return FromYahooCrypto(symbol);
                }

                // Invalid crypto format (e.g., BTC-U, BTC-123).
                throw new SymbolTranslationException(
                    $"Invalid crypto Yahoo ticker: '{symbol}'. Expected format BASE-QUOTE where QUOTE is a 3-letter currency code.",
                    symbol);
            }

            // Not a known crypto base — check for class-share (e.g., BRK-B → BRK.B).
            if (quote.Length == 1 && char.IsAsciiLetterUpper(quote[0])
                && basePart.Length > 0 && basePart.All(c => char.IsAsciiLetter(c) || c == '-'))
            {
                return new CanonicalSymbol(symbol.Replace('-', '.'), AssetClass.Stock, "USD", "XNYS");
            }

            // Invalid format: dash found but doesn't match crypto or class-share.
            throw new SymbolTranslationException(
                $"Invalid Yahoo ticker: '{symbol}'.",
                symbol);
        }

        // Default: assume US stock (no special separator found).
        return new CanonicalSymbol(symbol, AssetClass.Stock, "USD", "XNYS");
    }

    /// <inheritdoc />
    public Contract ToIbContract(CanonicalSymbol symbol)
    {
        if (symbol is null)
        {
            throw new ArgumentNullException(nameof(symbol));
        }

        var contract = symbol.AssetClass switch
        {
            AssetClass.Stock => ToIbStock(symbol),
            AssetClass.Index => ToIbIndex(symbol),
            AssetClass.Option => ToIbOption(symbol),
            AssetClass.Future => ToIbFuture(symbol),
            AssetClass.Forex => ToIbForex(symbol),
            AssetClass.Crypto => ToIbCrypto(symbol),
            _ => throw new SymbolTranslationException(
                $"Unsupported asset class: {symbol.AssetClass}.",
                symbol.Root),
        };

        contract.Symbol = contract.Symbol ?? string.Empty;
        contract.SecType = contract.SecType ?? string.Empty;
        contract.Currency = contract.Currency ?? string.Empty;
        contract.Exchange = contract.Exchange ?? string.Empty;

        return contract;
    }

    /// <inheritdoc />
    public CanonicalSymbol FromIbContract(Contract contract)
    {
        if (contract is null)
        {
            throw new ArgumentNullException(nameof(contract));
        }

        var secType = contract.SecType?.ToUpperInvariant() ?? string.Empty;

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

    private static string ToYahooStock(CanonicalSymbol symbol)
    {
        if (symbol.ExchangeMic is not null)
        {
            if (InternationalEquityTable.TryGetValue(symbol.ExchangeMic, out var intlInfo))
            {
                return symbol.Root + intlInfo.YahooSuffix;
            }

            if (!UsStockExchanges.Contains(symbol.ExchangeMic))
            {
                throw new SymbolTranslationException(
                    $"Unsupported exchange MIC '{symbol.ExchangeMic}' for stock '{symbol.Root}'.",
                    symbol.Root);
            }
        }

        return symbol.Root.Replace('.', '-');
    }

    private static string ToYahooIndex(CanonicalSymbol symbol)
    {
        if (!IndexTable.TryGetValue(symbol.Root, out var indexInfo))
        {
            throw new SymbolTranslationException(
                $"Cannot map index '{symbol.Root}' to a Yahoo Finance ticker.",
                symbol.Root);
        }

        return indexInfo.YahooTicker;
    }

    private static string ToYahooFuture(CanonicalSymbol symbol)
    {
        if (!FuturesTable.TryGetValue(symbol.Root, out var futureInfo))
        {
            throw new SymbolTranslationException(
                $"Cannot map future '{symbol.Root}' to a Yahoo Finance ticker.",
                symbol.Root);
        }

        return futureInfo.YahooTicker;
    }

    private static string ToYahooForex(CanonicalSymbol symbol)
    {
        if (string.IsNullOrEmpty(symbol.Currency))
        {
            throw new SymbolTranslationException(
                "Forex pair requires a currency (quote) to be set.",
                symbol.Root);
        }

        var parts = symbol.Root.Split('.');
        if (parts.Length != 2)
        {
            throw new SymbolTranslationException(
                $"Invalid forex root format: '{symbol.Root}'. Expected BASE.QUOTE.",
                symbol.Root);
        }

        return parts[0] + parts[1] + "=X";
    }

    private static string ToYahooCrypto(CanonicalSymbol symbol)
    {
        if (string.IsNullOrEmpty(symbol.Currency))
        {
            throw new SymbolTranslationException(
                "Crypto pair requires a currency (quote) to be set.",
                symbol.Root);
        }

        var parts = symbol.Root.Split('.');
        if (parts.Length != 2)
        {
            throw new SymbolTranslationException(
                $"Invalid crypto root format: '{symbol.Root}'. Expected BASE.QUOTE.",
                symbol.Root);
        }

        return parts[0] + "-" + parts[1];
    }

    private static CanonicalSymbol FromYahooForex(string yahooSymbol)
    {
        var baseQuote = yahooSymbol[..^2];
        if (baseQuote.Length != 6 || !baseQuote.All(char.IsAsciiLetterUpper))
        {
            throw new SymbolTranslationException(
                $"Invalid forex Yahoo ticker: '{yahooSymbol}'. Expected six uppercase currency letters before '=X'.",
                yahooSymbol);
        }

        var baseCurrency = baseQuote[..3];
        var quoteCurrency = baseQuote[3..];

        return new CanonicalSymbol(
            baseCurrency + "." + quoteCurrency,
            AssetClass.Forex,
            quoteCurrency,
            null);
    }

    private static CanonicalSymbol FromYahooFuture(string yahooSymbol)
    {
        if (!YahooFutureToRoot.TryGetValue(yahooSymbol, out var mappedRoot))
        {
            throw new SymbolTranslationException(
                $"Cannot map Yahoo future ticker '{yahooSymbol}' to a canonical symbol.",
                yahooSymbol);
        }

        // Yahoo Finance futures tickers (e.g., "ES=F") do not encode expiration.
        // Expiration is required only when translating to an IB contract.
        return new CanonicalSymbol(
            mappedRoot,
            AssetClass.Future,
            "USD",
            "XNYS",
            expiration: null);
    }

    private static CanonicalSymbol FromYahooCrypto(string yahooSymbol)
    {
        var dashIndex = yahooSymbol.LastIndexOf('-');
        if (dashIndex <= 0)
        {
            throw new SymbolTranslationException(
                $"Invalid crypto Yahoo ticker: '{yahooSymbol}'.",
                yahooSymbol);
        }

        var baseCurrency = yahooSymbol[..dashIndex];
        var quoteCurrency = yahooSymbol[(dashIndex + 1)..];

        if (baseCurrency.Length == 0 || !baseCurrency.All(char.IsAsciiLetterOrDigit))
        {
            throw new SymbolTranslationException(
                $"Invalid crypto Yahoo ticker: '{yahooSymbol}'. Base must be alphanumeric.",
                yahooSymbol);
        }

        // Validate that the quote is exactly 3 uppercase ASCII letters (ISO 4217).
        if (quoteCurrency.Length != 3 || !quoteCurrency.All(char.IsAsciiLetterUpper))
        {
            throw new SymbolTranslationException(
                $"Invalid crypto Yahoo ticker: '{yahooSymbol}'. Quote must be exactly 3 uppercase ASCII letters.",
                yahooSymbol);
        }

        return new CanonicalSymbol(
            baseCurrency + "." + quoteCurrency,
            AssetClass.Crypto,
            quoteCurrency,
            null);
    }

    private static CanonicalSymbol FromYahooIndex(string yahooSymbol)
    {
        if (!YahooIndexToRoot.TryGetValue(yahooSymbol, out var root))
        {
            throw new SymbolTranslationException(
                $"Cannot map Yahoo index ticker '{yahooSymbol}' to a canonical symbol.",
                yahooSymbol);
        }

        return new CanonicalSymbol(root, AssetClass.Index, "USD", "XNYS");
    }

    private static Contract ToIbStock(CanonicalSymbol symbol)
    {
        if (symbol.ExchangeMic is not null
            && !UsStockExchanges.Contains(symbol.ExchangeMic)
            && !InternationalEquityTable.ContainsKey(symbol.ExchangeMic))
        {
            throw new SymbolTranslationException(
                $"Unsupported exchange MIC '{symbol.ExchangeMic}' for stock '{symbol.Root}'.",
                symbol.Root);
        }

        var contract = new Contract
        {
            Symbol = symbol.Root.Replace('.', ' '),
            SecType = "STK",
            Currency = "USD",
            Exchange = "SMART",
        };

        if (symbol.ExchangeMic is not null && InternationalEquityTable.TryGetValue(symbol.ExchangeMic, out var intlInfo))
        {
            contract.Currency = intlInfo.Currency;
            contract.Exchange = intlInfo.IbExchange;
        }

        return contract;
    }

    private static Contract ToIbIndex(CanonicalSymbol symbol)
    {
        if (!IndexTable.TryGetValue(symbol.Root, out var indexInfo))
        {
            throw new SymbolTranslationException(
                $"Cannot map index '{symbol.Root}' to an IB contract.",
                symbol.Root);
        }

        return new Contract
        {
            Symbol = symbol.Root,
            SecType = "IND",
            Currency = "USD",
            Exchange = indexInfo.IbExchange,
        };
    }

    private static Contract ToIbOption(CanonicalSymbol symbol)
    {
        var right = symbol.Right == Models.OptionRight.Call ? "C" : "P";
        var strike = symbol.Strike ?? throw new SymbolTranslationException(
            "Option canonical symbol requires a strike price.",
            symbol.Root);

        return new Contract
        {
            Symbol = symbol.Root,
            SecType = "OPT",
            Currency = symbol.Currency ?? "USD",
            Exchange = "SMART",
            LastTradeDateOrContractMonth = symbol.Expiration!.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            Strike = (double)strike,
            Right = right,
            Multiplier = symbol.Multiplier ?? "100",
        };
    }

    private static Contract ToIbFuture(CanonicalSymbol symbol)
    {
        if (!FuturesTable.TryGetValue(symbol.Root, out var futureInfo))
        {
            throw new SymbolTranslationException(
                $"Cannot map future '{symbol.Root}' to an IB contract.",
                symbol.Root);
        }

        if (symbol.Expiration is null)
        {
            throw new SymbolTranslationException("Future contract requires an Expiration date.", symbol.Root);
        }

        return new Contract
        {
            Symbol = symbol.Root,
            SecType = "FUT",
            Currency = symbol.Currency ?? "USD",
            Exchange = futureInfo.IbExchange,
            LastTradeDateOrContractMonth = symbol.Expiration.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
        };
    }

    private static Contract ToIbForex(CanonicalSymbol symbol)
    {
        if (string.IsNullOrEmpty(symbol.Currency))
        {
            throw new SymbolTranslationException(
                "Forex pair requires a currency (quote) to be set.",
                symbol.Root);
        }

        return new Contract
        {
            Symbol = symbol.Root,
            SecType = "CASH",
            Currency = symbol.Currency,
            Exchange = "IDEALPRO",
        };
    }

    private static Contract ToIbCrypto(CanonicalSymbol symbol)
    {
        if (string.IsNullOrEmpty(symbol.Currency))
        {
            throw new SymbolTranslationException(
                "Crypto pair requires a currency (quote) to be set.",
                symbol.Root);
        }

        var parts = symbol.Root.Split('.');
        if (parts.Length != 2)
        {
            throw new SymbolTranslationException(
                $"Invalid crypto root format: '{symbol.Root}'. Expected BASE.QUOTE.",
                symbol.Root);
        }

        return new Contract
        {
            Symbol = parts[0],
            SecType = "CRYPTO",
            Currency = symbol.Currency,
            Exchange = "PAXOS",
        };
    }

    private static CanonicalSymbol FromIbStock(Contract contract)
    {
        var symbol = (contract.Symbol ?? string.Empty).Trim();

        // Check for class share format: "BRK B" → "BRK.B" (single trailing token only).
        var match = ClassSharePattern.Match(symbol);
        if (match.Success)
        {
            var root = match.Groups["root"].Value + "." + match.Groups["class"].Value;
            return new CanonicalSymbol(root, AssetClass.Stock, "USD", "XNYS");
        }

        // Look up MIC by IB exchange name (reverse lookup).
        if (contract.Exchange is not null && IbExchangeToMic.TryGetValue(contract.Exchange, out var mic))
        {
            return new CanonicalSymbol(symbol, AssetClass.Stock, null, mic);
        }

        if (string.Equals(contract.Exchange, "SMART", StringComparison.OrdinalIgnoreCase)
            && string.Equals(contract.Currency, "USD", StringComparison.OrdinalIgnoreCase))
        {
            if (symbol.Contains(' ', StringComparison.Ordinal))
            {
                var tokens = symbol.Split(' ');
                if (tokens.Any(t => t.Length != 1))
                {
                    throw new SymbolTranslationException(
                        $"Ambiguous or unsupported IB stock symbol '{symbol}'. Only single-character class-share spaces (e.g. 'BRK B') are supported.",
                        contract.Symbol);
                }

                var canonicalRoot = string.Join(".", tokens);
                return new CanonicalSymbol(canonicalRoot, AssetClass.Stock, "USD", "XNYS");
            }

            return new CanonicalSymbol(symbol, AssetClass.Stock, "USD", "XNYS");
        }

        throw new SymbolTranslationException(
            $"Cannot map IB stock contract '{symbol}' (Exchange={contract.Exchange}, Currency={contract.Currency}) to a canonical symbol.",
            contract.Symbol);
    }

    private static CanonicalSymbol FromIbIndex(Contract contract)
    {
        var symbol = contract.Symbol ?? string.Empty;

        if (!IndexTable.TryGetValue(symbol, out _))
        {
            throw new SymbolTranslationException(
                $"Cannot map IB index '{symbol}' to a canonical symbol.",
                contract.Symbol);
        }

        return new CanonicalSymbol(symbol, AssetClass.Index, "USD", "XNYS");
    }

    private static CanonicalSymbol FromIbOption(Contract contract)
    {
        var symbol = contract.Symbol ?? string.Empty;
        var right = contract.Right switch
        {
            "C" => Models.OptionRight.Call,
            "P" => Models.OptionRight.Put,
            _ => throw new SymbolTranslationException(
                $"Cannot map IB option right '{contract.Right}' to a canonical symbol.",
                contract.Symbol),
        };

        DateOnly expiration;
        try
        {
            expiration = DateOnly.ParseExact(contract.LastTradeDateOrContractMonth, "yyyyMMdd", CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            throw new SymbolTranslationException(
                $"Cannot parse IB option expiration '{contract.LastTradeDateOrContractMonth}' for symbol '{symbol}'.",
                contract.Symbol);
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

        return new CanonicalSymbol(
            symbol,
            AssetClass.Option,
            contract.Currency,
            null,
            expiration,
            strikeDecimal,
            right,
            contract.Multiplier);
    }

    private static CanonicalSymbol FromIbFuture(Contract contract)
    {
        var symbol = contract.Symbol ?? string.Empty;

        if (!FuturesTable.TryGetValue(symbol, out _))
        {
            throw new SymbolTranslationException(
                $"Cannot map IB future '{symbol}' to a canonical symbol.",
                contract.Symbol);
        }

        DateOnly expiration;
        try
        {
            expiration = DateOnly.ParseExact(contract.LastTradeDateOrContractMonth, "yyyyMMdd", CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            throw new SymbolTranslationException(
                $"Cannot parse IB future expiration '{contract.LastTradeDateOrContractMonth}' for symbol '{symbol}'.",
                contract.Symbol);
        }

        return new CanonicalSymbol(
            symbol,
            AssetClass.Future,
            contract.Currency,
            "XNYS",
            expiration);
    }

    private static CanonicalSymbol FromIbForex(Contract contract)
    {
        var symbol = contract.Symbol ?? string.Empty;

        if (!string.Equals(contract.SecType, "CASH", StringComparison.OrdinalIgnoreCase))
        {
            throw new SymbolTranslationException(
                $"Expected CASH security type for forex, got '{contract.SecType}'.",
                contract.Symbol);
        }

        var parts = symbol.Split('.');
        if (parts.Length != 2)
        {
            throw new SymbolTranslationException(
                $"Invalid forex IB symbol format: '{symbol}'. Expected BASE.QUOTE.",
                contract.Symbol);
        }

        return new CanonicalSymbol(
            symbol,
            AssetClass.Forex,
            contract.Currency,
            null);
    }

    private static CanonicalSymbol FromIbCrypto(Contract contract)
    {
        var symbol = contract.Symbol ?? string.Empty;

        var parts = symbol.Split('.');
        var baseCurrency = parts[0];
        var quoteCurrency = contract.Currency ?? string.Empty;

        return new CanonicalSymbol(
            baseCurrency + "." + quoteCurrency,
            AssetClass.Crypto,
            quoteCurrency,
            null);
    }
}
