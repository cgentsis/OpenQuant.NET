# OpenQuant.NET

OpenQuant.NET is an open‑source .NET library providing unified financial data access, quantitative analysis tools, and extensible market‑data integrations.

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

## Features

- **Unified data model** – `Candle` record for OHLCV (Open, High, Low, Close, Volume) price data
- **Provider abstraction** – `IMarketDataProvider` interface to plug in any market‑data source
- **Yahoo Finance provider** - Built-in provider for retrieving historical and latest candle data
- **Portfolio provider abstraction** - `IPortfolioProvider` for read-only account summary, holdings, open orders, trades, margin, and per-fill execution data
- **Interactive Brokers / TWS provider** - Built-in providers for historical candle data (`TwsHistoricalDataProvider`), portfolio/account data (`InteractiveBrokersProvider`), and low-level API operations (`InteractiveBrokersClient`), built on OpenTws.IbApi 9.79.1
- **Option premium prices** – `IOptionsProvider` for one-shot option chain snapshots (bid/ask/last per strike) scoped by strike range, days-to-expiry window, and side, implemented by both the Yahoo Finance and Interactive Brokers providers
- **Detailed portfolio models** - `AccountSummary`, `MarginInfo`, `PortfolioHolding`, `OpenOrder`, `Trade`, `ExecutionFill`, and `Instrument` contract identity (ConId, expiration, strike, right, multiplier, exchange)
- **Technical analysis** – 150+ indicators (now including Math Transforms, Math Operators, extra Overlap Studies, Momentum, Volume, and Volatility indicators) as chainable TPL Dataflow `TransformBlock` pipeline stages
  - Moving Averages: SMA, EMA, WMA, HMA, DEMA, TEMA, T3, TRIMA, KAMA, Median
  - Price Transforms: AVGPRICE, MEDPRICE, TYPPRICE, WCLPRICE, BOP, True Range
  - Rolling Window: SUM, MAX, MIN, MAXINDEX, MININDEX, MINMAX, MINMAXINDEX, MIDPOINT, MIDPRICE, MOM, ROC, ROCP, ROCR, ROCR100
  - Statistics: VAR, STDDEV, LINEARREG, LINEARREG_ANGLE, LINEARREG_INTERCEPT, LINEARREG_SLOPE, TSF, CORREL, BETA
  - Momentum: APO, PPO, MACD, RSI, CMO, CCI, Williams %R, Ultimate Oscillator, TRIX, Aroon, Aroon Oscillator
  - Directional Movement: +DM, −DM, +DI, −DI, DX, ADX, ADXR
  - Volatility: ATR, NATR, Bollinger Bands
  - Volume: OBV, Chaikin A/D, ADOSC, MFI
  - Stochastic: STOCH, STOCHF, StochRSI
  - Advanced: Parabolic SAR, Hilbert Transform (Trendline, DC Period, DC Phase, Phasor, Sine, Trend Mode)
  - Candlestick Patterns: 30+ patterns (Doji, Hammer, Engulfing, Harami, Morning/Evening Star, Three White Soldiers, Three Black Crows, and more)
- **Code quality** – Enforced via StyleCop Analyzers and SonarAnalyzer on every build

## Getting Started

### Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download) or later (the library and tests target `net11.0`)
- For Interactive Brokers portfolio data, a running TWS or IB Gateway with "ActiveX and Socket
  Clients" enabled and this machine in its trusted-IP list. Read-Only API is sufficient; the
  library only issues read requests.
- Supply `IbConnectionInfo.Host`, `Port`, and `ClientId` (for example `127.0.0.1`, `4002`, `11`).
  `AccountId` is optional. `OpenTws.IbApi` 9.79.1 is already referenced by the library.

### Build

```bash
dotnet build
```

### Test

```bash
# Run unit tests only
dotnet test --filter "Category!=Integration"

# Run integration tests only (live Yahoo Finance API and, when configured, Interactive Brokers)
dotnet test --filter "Category=Integration"

# Run all tests
dotnet test
```

#### Interactive Brokers integration tests

The Interactive Brokers tests are opt-in and read their settings from
`interactive-brokers.local.json` in the test output folder. Create the file in the test project
first (it is git-ignored and copied to the output folder on the next build):

```bash
cp tests/OpenQuant.NET.Tests/Providers/InteractiveBrokers/Integration/interactive-brokers.example.json \
   tests/OpenQuant.NET.Tests/Providers/InteractiveBrokers/Integration/interactive-brokers.local.json
```

On Windows PowerShell:

```powershell
Copy-Item `
  tests\OpenQuant.NET.Tests\Providers\InteractiveBrokers\Integration\interactive-brokers.example.json `
  tests\OpenQuant.NET.Tests\Providers\InteractiveBrokers\Integration\interactive-brokers.local.json
```

Set `enabled` to `true` and point it at a running TWS or IB Gateway instance:

| Key | Default | Meaning |
| --- | --- | --- |
| `enabled` | `false` | Must be `true` for the tests to run. |
| `host` | `127.0.0.1` | TWS or IB Gateway host. |
| `port` | `4002` | IB Gateway paper `4002`, IB Gateway live `4001`, TWS paper `7497`, TWS live `7496`. |
| `clientId` | `11` | API client id. Tests also use `clientId + 1`, `clientId + 2`, `clientId + 5` (shared option provider), and `clientId + 20`..`+41` (option tests). |
| `accountId` | `null` | Optional account id; `null` uses the logged-in account. |
| `connectTimeoutSeconds` | `10` | Socket handshake timeout. |
| `requestTimeoutSeconds` | `30` | Per-request timeout; a timeout fails the test instead of hanging. |
| `requireHoldings`, `requireOpenOrders`, `requireTrades` | `false` | Require the account to have data of that kind. |

The tests only read data (`reqAccountSummary`, `reqAccountUpdates`, `reqAllOpenOrders`,
`reqExecutions`), so the TWS "Read-Only API" setting can stay enabled. In TWS, add `127.0.0.1` to
the trusted IPs and enable "ActiveX and Socket Clients".

```bash
# Builds, copies the config file, then runs only the Interactive Brokers tests
dotnet test --filter "Category=Integration&FullyQualifiedName~InteractiveBrokers"
```

Without the config file the tests are reported as skipped; `Category!=Integration` also excludes
them by trait, so CI never needs a gateway. Deleting the local file later is not enough on its own
because the last copied file remains in the output folder: run `dotnet clean` or set
`"enabled": false` instead.

### Portfolio data and covered-call prerequisites

`IPortfolioProvider.GetExecutionFillsAsync`, `IInteractiveBrokersClient.GetExecutionsAsync`, and
its alias `GetExecutionLotsAsync` expose per-fill data from IB's `reqExecutions`. The same provider
also exposes account summary, margin, holdings, open orders, and simplified trades. These are
execution fills, not broker tax lots.

- `Symbol` remains the root or underlying symbol. Contract identity lives in `Instrument`
  (`ConId`, `LastTradeDateOrContractMonth`, `Strike`, `Right`, `Multiplier`, `TradingClass`,
  `Exchange`, `PrimaryExchange`, and `LocalSymbol`).
- `Instrument.UnderlyingConId` is `null` because OpenTws.IbApi 9.79.1 does not expose the
  underlying contract id. Never use `0` as a placeholder or infer identity from the root symbol.
- Build a canonical OSI/OCC option symbol from validated root, expiration, right, and strike
  fields. `LocalSymbol` is not guaranteed to use that format.
- Parse `Instrument.Multiplier` as a number and reject zero, negative, or non-numeric values
  before using it in any capacity calculation.
- Do not infer assignment or exercise from an ordinary fill; those events are not identified as
  such by the fields exposed here.
- Combo orders can produce multiple fills under one order. Treat `ExecId` as the fill key and
  `PermId` or `OrderReference` as the parent-order correlation key.
- True tax-lot cost basis is not exposed by this API. Commission reports provide per-fill
  commission and realized P&L only.

Any covered-call capacity calculation built on this data is therefore indicative, not an
authoritative broker coverage or tax-lot report. When `IbConnectionInfo.AccountId` is set,
requests are scoped to that account. When it is omitted, account summary, margin, orders, trades,
and executions are requested across all accounts; holdings use the first account reported by TWS
(`managedAccounts`) because `reqAccountUpdates` requires an account string. Execution timestamps
use TWS-local wall-clock time, carry the host's local offset, and are `null` when IB sends an
unrecognised value.

See [IB tax-lot API assessment](docs/reports/ib-tax-lot-api-assessment.md) for the API evidence
behind these limits.

## Usage

### Fetching Historical Candles

```csharp
using OpenQuant.Providers.YahooFinance;

using var httpClient = new HttpClient();
var provider = new YahooFinanceProvider(httpClient);

var candles = await provider.GetHistoricalCandlesAsync(
    "AAPL",
    from: new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
    to: DateTimeOffset.UtcNow);

foreach (var candle in candles)
{
    Console.WriteLine($"{candle.Timestamp:yyyy-MM-dd}  O:{candle.Open}  H:{candle.High}  L:{candle.Low}  C:{candle.Close}  V:{candle.Volume}");
}
```

### Getting the Latest Candle

```csharp
var latest = await provider.GetLatestCandleAsync("MSFT");
Console.WriteLine($"MSFT latest close: {latest?.Close}");
```

### Fetching Historical Candles (Interactive Brokers)

```csharp
using OpenQuant.Providers.InteractiveBrokers;

// Configure the connection to TWS or IB Gateway
var connectionInfo = new IbConnectionInfo
{
    Host = "127.0.0.1",
    Port = 7497,          // TWS live: 7496, TWS paper: 7497, IB Gateway live: 4001, IB Gateway paper: 4002
    ClientId = 1,
    AccountId = "DU1234567",  // Optional - omit to use the logged-in account
};

// Create the client (manages the socket connection)
using var client = new InteractiveBrokersClient();

// Create the historical data provider
using var dataProvider = new TwsHistoricalDataProvider(client, connectionInfo);

// Fetch historical candles
var candles = await dataProvider.GetHistoricalCandlesAsync(
    "AAPL",
    from: new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
    to: DateTimeOffset.UtcNow);

foreach (var candle in candles)
{
    Console.WriteLine($"{candle.Timestamp:yyyy-MM-dd}  O:{candle.Open}  H:{candle.High}  L:{candle.Low}  C:{candle.Close}  V:{candle.Volume}");
}
```

### Reading Portfolio Data (TWS / IB Gateway)

```csharp
using IBApi;
using OpenQuant;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;

var connection = new IbConnectionInfo
{
    Host = "127.0.0.1",
    Port = 4002,             // IB Gateway paper: 4002, IB Gateway live: 4001, TWS paper: 7497, TWS live: 7496
    ClientId = 11,
    AccountId = "U1234567",  // Optional; omit to use IB-reported accounts
};

using var client = new InteractiveBrokersClient(); // Connects on first request
IPortfolioProvider portfolio = new InteractiveBrokersProvider(client);

var summary = await portfolio.GetAccountSummaryAsync(connection);
var margin = await portfolio.GetMarginInfoAsync(connection);
var holdings = await portfolio.GetHoldingsAsync(connection);
var orders = await portfolio.GetOpenOrdersAsync(connection);
var trades = await portfolio.GetTradesAsync(connection);

// Each partial fill or combo leg has its own ExecId.
var fills = await portfolio.GetExecutionFillsAsync(
    connection,
    executionFilter: new ExecutionFilter { Symbol = "AAPL" });

// The low-level client also exposes GetExecutionsAsync and its GetExecutionLotsAsync alias.
var rawFills = await client.GetExecutionsAsync(connection);
var rawLots = await client.GetExecutionLotsAsync(connection);
```

Each `InteractiveBrokersClient` owns one socket; keep it alive for the session and dispose it with
`using`. `Instrument` on holdings, orders, trades, and fills carries `ConId`, `Strike`, `Right`,
`LastTradeDateOrContractMonth`, `Multiplier`, and `Exchange` for option/future identity;
`UnderlyingConId` is always `null` with OpenTws.IbApi 9.79.1.

### Retrieving Option Premium Prices

```csharp
using OpenQuant;
using OpenQuant.Models;
using OpenQuant.Providers.YahooFinance;

using var httpClient = new HttpClient();
var provider = new YahooFinanceProvider(httpClient);

// Unscoped — all expiries, all strikes, both sides
var quotes = await provider.GetOptionPricesAsync("AAPL");

// Scoped — calls only, strikes 170–190, 7–45 DTE
var scope = new OptionScope
{
    MinStrike = 170,
    MaxStrike = 190,
    MinExpiryDays = 7,
    MaxExpiryDays = 45,
    Right = OptionRights.Calls,
};
var scopedQuotes = await provider.GetOptionPricesAsync("AAPL", scope);
```

```csharp
using OpenQuant;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;

var connection = new IbConnectionInfo
{
    Host = "127.0.0.1",
    Port = 4002,
    ClientId = 12,
};

using var options = new InteractiveBrokersProvider(connection);
var quotes = await options.GetOptionPricesAsync("AAPL", scope);
```

- **Scope semantics:** `MinStrike`/`MaxStrike` are inclusive strike bounds; `MinExpiryDays`/`MaxExpiryDays` are inclusive days-to-expiry (calendar-day difference between today and expiry; time-of-day is ignored, 0 = expires today). A specific expiry is selected by setting `MinExpiryDays == MaxExpiryDays`. Omitting the scope (or passing `null`) returns all expiries, all strikes, and both sides.
- **Result ordering:** expiry ascending, then strike ascending, then right (`Call` before `Put`).
- **Null values:** `Bid`, `Ask`, and `Last` may be `null` when the source does not have a price. Contracts where all three are null are omitted from the result.
- **ContractId:** differs per provider — Yahoo returns the `contractSymbol` string; Interactive Brokers returns the `conId` as a string.
- **Interactive Brokers market-data mode:** by default IB snapshots use TWS's configured market-data mode. If your TWS account has no live options market-data subscription, delayed snapshots can still provide prices — set `options.OptionSnapshotMarketDataType = 4` (delayed-frozen) or `4` on an `InteractiveBrokersClient` before calling. On accounts with delayed data only, each snapshot completes on `tickSnapshotEnd` or the snapshot timeout (5 s default) once delayed ticks arrive (~4–5 s).
- **Interactive Brokers pacing and latency:** IB enumerates contracts per expiry with `reqContractDetails` requests paced ~1.1 s apart to respect TWS pacing limits (bursting causes TWS to ignore requests for ~60 s), then takes bounded concurrent snapshots. Use a narrower `OptionScope` (strike band and DTE window) to keep retrieval fast; the 50 ms target applies to in-process library overhead, not TWS round-trips.
- **Legacy constructor note:** the legacy `InteractiveBrokersProvider(IInteractiveBrokersClient)` constructor does not support options; calling `GetOptionPricesAsync` on it throws `InvalidOperationException`.

### Computing Technical Indicators

All indicators are built on [TPL Dataflow](https://learn.microsoft.com/en-us/dotnet/standard/parallel-programming/dataflow-task-parallel-library) `TransformBlock<EnrichedCandle, EnrichedCandle>`, making them chainable pipeline stages via `LinkTo`.

```csharp
using System.Threading.Tasks.Dataflow;
using OpenQuant.Analysis;
using OpenQuant.Models;

// Create a pipeline: SMA(20) → EMA(12) → sink
var sma = MovingAverage.SMA("SMA20", period: 20);
var ema = MovingAverage.EMA("EMA12", period: 12);
var results = new List<EnrichedCandle>();
var sink = new ActionBlock<EnrichedCandle>(e => results.Add(e));

sma.LinkTo(ema, new DataflowLinkOptions { PropagateCompletion = true });
ema.LinkTo(sink, new DataflowLinkOptions { PropagateCompletion = true });

// Feed candles — each one flows through every stage
foreach (var candle in candles)
{
    await sma.SendAsync(new EnrichedCandle(candle));
}

sma.Complete();
await sink.Completion;

// Each EnrichedCandle has the original candle + computed indicators
foreach (var e in results)
{
    Console.WriteLine($"{e.Candle.Timestamp:yyyy-MM-dd}  Close={e.Candle.Close}  {string.Join("  ", e.Indicators)}");
}
```

Available indicator factories:

```csharp
// Moving Averages
var sma   = MovingAverage.SMA("SMA20", period: 20);
var ema   = MovingAverage.EMA("EMA12", period: 12);
var wma   = MovingAverage.WMA("WMA10", period: 10);
var hma   = MovingAverage.HMA("HMA16", period: 16);
var dema  = MovingAverage.DEMA("DEMA20", period: 20);
var tema  = MovingAverage.TEMA("TEMA20", period: 20);
var t3    = MovingAverage.T3("T3_5", period: 5);
var trima = MovingAverage.TRIMA("TRIMA20", period: 20);
var kama  = MovingAverage.KAMA("KAMA10", period: 10);
var median = MovingMedian.Median("Med5", period: 5);

// Price Transforms
var avgp = PriceTransform.AvgPrice("AVGPRICE");
var medp = PriceTransform.MedPrice("MEDPRICE");
var typp = PriceTransform.TypPrice("TYPPRICE");
var wclp = PriceTransform.WclPrice("WCLPRICE");
var bop  = PriceTransform.Bop("BOP");
var tr   = PriceTransform.TrueRange("TR");

// Momentum Oscillators
var macd = MomentumOscillators.Macd("MACD");          // outputs _MACD, _Signal, _Hist
var rsi  = MomentumOscillators.Rsi("RSI", period: 14);
var cci  = MomentumOscillators.Cci("CCI", period: 20);
var willr = MomentumOscillators.WillR("WILLR", period: 14);
var aroon = MomentumOscillators.Aroon("AROON", period: 25);  // outputs _Up, _Down

// Volatility
var atr    = VolatilityIndicators.Atr("ATR", period: 14);
var bbands = VolatilityIndicators.BBands("BB", period: 20, nbDev: 2);  // outputs _Upper, _Middle, _Lower

// Volume
var obv = VolumeIndicators.Obv("OBV");
var mfi = VolumeIndicators.Mfi("MFI", period: 14);

// Stochastic
var stoch = StochasticIndicators.Stoch("STOCH");  // outputs _K, _D

// Candlestick Patterns (100 = bullish, −100 = bearish)
var doji      = CandlestickPatterns.Doji("DOJI");
var engulfing = CandlestickPatterns.Engulfing("ENGULF");
var hammer    = CandlestickPatterns.Hammer("HAMMER");
```

### Additional Indicator Facades

The extra indicator facades use the same period-first convention as the core library. `period` is always the first argument, followed by any indicator-specific options, an optional output name, and an optional cancellation token.

```csharp
// Math Transforms
var logClose = MathTransforms.Ln(10);
var log10 = MathTransforms.Log10(10);
var exp = MathTransforms.Exp(1);
var sin = MathTransforms.Sin(0.5);
var cos = MathTransforms.Cos(0.5);

// Math Operators
var add = MathOperators.Add(10, 5);
var sub = MathOperators.Sub(10, 5);
var mul = MathOperators.Mul(10, 5);
var div = MathOperators.Div(10, 5);
var cumSum = MathOperators.CumSum(new[] { 1m, 2m, 3m });

// Overlap Studies Extra
var donchian = OverlapStudiesExtra.DonchianChannels(20);
var keltner = OverlapStudiesExtra.KeltnerChannels(20);
var ichimoku = OverlapStudiesExtra.IchimokuKinkoHyo(9, 26, 52);
var vwma = OverlapStudiesExtra.Vwma(20);

// Momentum Extra
var awesome = MomentumExtra.AwesomeOscillator(5, 34);
var accelerator = MomentumExtra.AcceleratorOscillator(5, 34, 5);
var cog = MomentumExtra.CenterOfGravity(14);
var choppiness = MomentumExtra.ChoppinessIndex(14);
var choppinessTR = MomentumExtra.ChoppinessIndexTrueRangeBox(14);
var coppock = MomentumExtra.CoppockCurve(10);
var connorsRsi = MomentumExtra.ConnorsRSI(14);
var correlation = MomentumExtra.CorrelationTrendIndicator(14);
var derivative = MomentumExtra.DerivativeOscillator(5);
var dpo = MomentumExtra.DetrendedPriceOscillator(14);

// Volatility Extra
var bbWidth = VolatilityExtra.BollingerBandWidth(20);
var adr = VolatilityExtra.ADR(14);
var massIndex = VolatilityExtra.MassIndex(9);
var chaikinVol = VolatilityExtra.ChaikinVolatility(14);
var percentB = VolatilityExtra.PercentB(20);

// Volume Extra
var chaikinMF = VolumeExtra.ChaikinMoneyFlow(20);
var forceIdx = VolumeExtra.ElderForceIndex(14);
var klinger = VolumeExtra.Klinger(34);
var pvi = VolumeExtra.Pvi(14);
var pvo = VolumeExtra.Pvo(14);
```

When `name` is omitted, single-value indicators write to `EnrichedCandle.Indicators[MethodName]`. Indicators with multiple outputs use suffixed keys such as `DonchianChannels_Upper`, `DonchianChannels_Middle`, and `DonchianChannels_Lower`. Each factory has a matching zero-argument-callable lookback helper, for example `MathTransforms.LnLookback()` and `VolumeExtra.ChaikinMoneyFlowLookback()`.

### Look‑back methods

Every indicator factory also provides a zero‑argument look‑back helper that returns the number of input bars required before the first value is produced. The helpers follow the naming convention `<FactoryName>Lookback`. For the newly added facades:

```csharp
int aoLookback = MomentumExtra.AwesomeOscillatorLookback(5, 34);
int accLookback = MomentumExtra.AcceleratorOscillatorLookback(5, 34, 5);
int cogLookback = MomentumExtra.CenterOfGravityLookback(14);
int choppinessLookback = MomentumExtra.ChoppinessIndexLookback(14);
int choppinessTRLookback = MomentumExtra.ChoppinessIndexTrueRangeBoxLookback(14);
int coppockLookback = MomentumExtra.CoppockCurveLookback(10);
int connorsLookback = MomentumExtra.ConnorsRSILookback(14, 3);
int correlationLookback = MomentumExtra.CorrelationTrendIndicatorLookback(14);
int derivativeLookback = MomentumExtra.DerivativeOscillatorLookback(5);
int dpoLookback = MomentumExtra.DetrendedPriceOscillatorLookback(14);
// ...and similarly for the other extra facades
```

These methods are used by the library’s warm‑up logic and are documented in the source code.


### Implementing a Custom Data Provider

Implement `IMarketDataProvider` to integrate any data source:

```csharp
using OpenQuant;
using OpenQuant.Models;

public class MyCustomProvider : IMarketDataProvider
{
    public string Name => "My Provider";

    public Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(
        string symbol, DateTimeOffset from, DateTimeOffset to,
        CancellationToken cancellationToken = default)
    {
        // Your implementation here
    }

    public Task<IReadOnlyList<Candle>> GetCandlesAsync(
        string symbol, DateTimeOffset asOf, int count,
        CancellationToken cancellationToken = default)
    {
        // Your implementation here
    }

    public Task<Candle?> GetLatestCandleAsync(
        string symbol, CancellationToken cancellationToken = default)
    {
        // Your implementation here
    }
}
```

## Canonical Symbols and Instruments

The `OpenQuant.Symbols` namespace defines two types for provider-neutral symbol resolution:

- **`CanonicalSymbol`** — ticker/listing identity only: a `Root` (e.g. `MSFT`, `BRK.B`, `EUR.USD`), optional `Currency` (ISO 4217, uppercase), and optional `ExchangeMic` (ISO 10383, 4 chars). Never carries asset class, expiration, strike, right, or multiplier.
- **`CanonicalInstrument`** — composes a `CanonicalSymbol` with an `AssetClass` and optional contract terms (`Expiration`, `Strike`, `Right`, `Multiplier`). All provider-facing APIs accept `CanonicalInstrument`.

Class shares use `.` in the canonical root (`BRK.B`); the default translator converts this to `-` for Yahoo (`BRK-B`) and to a space for IB (`BRK B`).

### `CanonicalSymbol` fields

| Property | Type | Description |
|---|---|---|
| `Root` | `string` | Uppercased ticker root (e.g. `AAPL`, `BRK.B`, `EUR.USD`) |
| `Currency` | `string?` | ISO 4217 currency code (3 uppercase ASCII letters), or `null` |
| `ExchangeMic` | `string?` | ISO 10383 MIC code (4 uppercase ASCII letters/digits), or `null` = home listing |

### `CanonicalInstrument` fields

| Property | Type | Description |
|---|---|---|
| `Symbol` | `CanonicalSymbol` | Ticker/listing identity (root, currency, MIC) |
| `Root` | `string` | Convenience pass-through to `Symbol.Root` |
| `Currency` | `string?` | Convenience pass-through to `Symbol.Currency` |
| `ExchangeMic` | `string?` | Convenience pass-through to `Symbol.ExchangeMic` |
| `AssetClass` | `AssetClass` | `Stock`, `Index`, `Option`, `Future`, `Forex`, or `Crypto` |
| `Expiration` | `DateOnly?` | Contract expiration date (options, futures) |
| `Strike` | `decimal?` | Option strike price |
| `Right` | `OptionRight?` | `Call` or `Put` (option only) |
| `Multiplier` | `string?` | Contract multiplier (e.g. `"100"` for equity options) |

### Constructing instruments

**Convenience constructor** — all parameters in one call:

```csharp
var aapl = new CanonicalInstrument("AAPL");
var eurUsd = new CanonicalInstrument("EUR.USD", AssetClass.Forex, "USD");
```

**Composition** — share a `CanonicalSymbol` across multiple instruments:

```csharp
using OpenQuant.Models;  // for OptionRight

var msft = new CanonicalSymbol("MSFT", "USD");

// Stock (default AssetClass.Stock)
var msftStock = new CanonicalInstrument(msft);

// Option
var msftCall = new CanonicalInstrument(
    msft,
    AssetClass.Option,
    expiration: new DateOnly(2027, 6, 18),
    strike: 200m,
    right: OptionRight.Call);
```

Extracting the ticker from a reverse-mapped result:

```csharp
var instrument = DefaultSymbolTranslator.Instance.FromYahooSymbol("BRK-B");
CanonicalSymbol ticker = instrument.Symbol;  // Root = "BRK.B"
```

### Examples

Both providers implement `ICanonicalMarketDataProvider` (which extends `IMarketDataProvider`) and accept an optional `ISymbolTranslator` in their constructors. When omitted, both use `DefaultSymbolTranslator.Instance`.

#### Yahoo Finance

```csharp
using OpenQuant;
using OpenQuant.Symbols;
using OpenQuant.Providers.YahooFinance;

using var httpClient = new HttpClient();
var provider = new YahooFinanceProvider(httpClient);

// US stock with class share
var brkB = new CanonicalInstrument("BRK.B");
var candles = await provider.GetHistoricalCandlesAsync(
    brkB,
    from: new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
    to: DateTimeOffset.UtcNow);

// FX pair (currency is the quote)
var eurUsd = new CanonicalInstrument("EUR.USD", AssetClass.Forex, "USD");
var latest = await provider.GetLatestCandleAsync(eurUsd);

// Crypto (currency is the quote)
var btcUsd = new CanonicalInstrument("BTC.USD", AssetClass.Crypto, "USD");
var recent = await provider.GetCandlesAsync(btcUsd, DateTimeOffset.UtcNow, count: 30);
```

#### Interactive Brokers

```csharp
using OpenQuant;
using OpenQuant.Models;
using OpenQuant.Symbols;
using OpenQuant.Providers.InteractiveBrokers;

var connectionInfo = new IbConnectionInfo
{
    Host = "127.0.0.1",
    Port = 7497,          // TWS live: 7496, TWS paper: 7497, IB Gateway live: 4001, IB Gateway paper: 4002
    ClientId = 1,
};

using var client = new InteractiveBrokersClient();
var provider = new TwsHistoricalDataProvider(client, connectionInfo);

// US stock
var aapl = new CanonicalInstrument("AAPL");
var candles = await provider.GetHistoricalCandlesAsync(
    aapl,
    from: new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
    to: DateTimeOffset.UtcNow);

// International equity (curated MIC table)
var nestle = new CanonicalInstrument("NESN", AssetClass.Stock, "CHF", "XSWX");
var latest = await provider.GetLatestCandleAsync(nestle);

// Option (IB only — Yahoo Finance does not support option history)
var msft = new CanonicalSymbol("MSFT", "USD");
var option = new CanonicalInstrument(
    msft,
    AssetClass.Option,
    expiration: new DateOnly(2027, 6, 18),
    strike: 200m,
    right: OptionRight.Call);
// Query within the option's listed lifetime; expired contracts require IncludeExpired=true
// (not set by default) so the window should fall between from and the expiry date.
var optionCandles = await provider.GetHistoricalCandlesAsync(option,
    from: new DateTimeOffset(2027, 5, 3, 0, 0, 0, TimeSpan.Zero),
    to: new DateTimeOffset(2027, 6, 17, 0, 0, 0, TimeSpan.Zero));
```

### Mapping rules summary

| Category | Canonical instrument mapping (from `CanonicalInstrument.Root`) | Yahoo Finance ticker | IB `Contract` |
|---|---|---|---|
| US stocks | `Root` (e.g. `AAPL`, `BRK.B`) | `BRK-B` (dot → dash) | `BRK B` / `STK` / `USD` / `SMART` |
| International equities | `Root` + `Symbol.ExchangeMic` | `root.suffix` (curated table) | `root` / `STK` / mapped exchange & currency |
| Indices | `Root` (e.g. `SPX`, `NDX`) | `^GSPC`, `^NDX`, etc. | `SPX` / `IND` / `CBOE` / `USD` |
| FX | `BASE.QUOTE` | `BASEQUOTE=X` | `BASE.QUOTE` / `CASH` / `IDEALPRO` |
| Crypto | `BASE.QUOTE` | `BASE-QUOTE` | `BASE` / `CRYPTO` / `PAXOS` / `QUOTE` |
| Options | `Root` + `AssetClass.Option` + terms | **Unsupported** — throws `SymbolTranslationException` | `OPT` / `SMART` / `USD` + fields |
| Futures | `Root` + `AssetClass.Future` + `Expiration` | `ES=F`, `CL=F`, etc. (curated) | `FUT` / exchange + `LastTradeDate` |

Full mapping tables and design rationale are in [ARCHITECTURE.md](ARCHITECTURE.md).

### Important notes

- **Existing `string` overloads are unchanged.** Calls to `GetHistoricalCandlesAsync("AAPL", ...)` still use the provider-native format (`BRK-B` on Yahoo, `BRK B` on IB). The canonical API is additive.
- **Yahoo Finance option history is unsupported.** Calling `GetHistoricalCandlesAsync` with an `Option` `CanonicalInstrument` on `YahooFinanceProvider` throws `SymbolTranslationException`. Yahoo's chart API does not provide option-chain data.
- **Custom mappings.** Inject an `ISymbolTranslator` into either provider constructor to override the default translation rules for your needs.
- **IB crypto availability.** Historical crypto candles on IB depend on your account's data feed and permissions; translation is valid but live results may be empty.
- **Yahoo reverse ticker parsing is case-insensitive.** `FromYahooSymbol` accepts upper- or lower-case inputs (e.g. `brk-b`, `btc-usd`, `eurusd=x`, `es=f`, `sap.de`). Forex roots are `BASE.QUOTE` 3-letter currency codes; crypto roots are `BASE.QUOTE` with a 2–6 character alphanumeric base and 3-letter currency quote (e.g. `BTC.USD`, `DOGE.USD`). Malformed inputs throw `SymbolTranslationException` with `Symbol` set.
- **`ICanonicalMarketDataProvider` overloads take `CanonicalInstrument`.** To fetch candles for a plain ticker, wrap it as `new CanonicalInstrument(symbol)` for stocks (the default `AssetClass.Stock`). For indices, futures, and options, pass an explicit `AssetClass`.
- **MIC round-trip limitation.** The translator does not preserve `ExchangeMic` on round-trips for Yahoo Finance tickers for non-international-equity symbols (Yahoo does not encode MIC codes in tickers). `FromYahooSymbol` returns `Symbol.ExchangeMic = null` for US stocks, class shares, indices, futures, FX, and crypto, but returns the curated MIC (e.g. `XETR` for `.DE` suffix) for international equities. For IB, `FromIbContract` with `SMART`/`USD` returns `Symbol.ExchangeMic = null` (home/default listing), so an explicit US MIC (`XNAS`/`ARCX`/`XNYS`) set on a canonical stock routed as `SMART` is not preserved on round-trip. Explicit US exchange names (`NYSE` → `XNYS`, `NASDAQ` → `XNAS`, `AMEX` → `ARCX`) and curated international exchanges do map back to their MIC.

## Project Structure

```
OpenQuant.NET/
├── src/
│   └── OpenQuant.NET/                        # Core library
│       ├── Models/
│       │   ├── Candle.cs                     # OHLCV price record
│       │   ├── EnrichedCandle.cs             # Candle enriched with indicator values
│       │   ├── AccountSummary.cs             # IB account summary
│       │   ├── IbConnectionInfo.cs           # IB connection settings
│       │   ├── Instrument.cs                 # IB contract identity
│       │   ├── ExecutionFill.cs              # Per-fill execution detail
│       │   ├── MarginInfo.cs                 # Margin balances
│       │   ├── OpenOrder.cs                  # Open order snapshot
│       │   ├── PortfolioHolding.cs           # Position snapshot
│       │   └── Trade.cs                      # Simplified execution
│       ├── Analysis/
│       │   ├── MovingAverage.cs              # SMA, EMA, WMA, HMA, DEMA, TEMA, T3, TRIMA, KAMA
│       │   ├── MovingMedian.cs               # Moving Median
│       │   ├── PriceTransform.cs             # AVGPRICE, MEDPRICE, TYPPRICE, WCLPRICE, BOP, TrueRange
│       │   ├── RollingWindow.cs              # SUM, MAX, MIN, MOM, ROC, MIDPOINT, MIDPRICE, etc.
│       │   ├── StatisticFunctions.cs         # VAR, STDDEV, LINEARREG, TSF, CORREL, BETA
│       │   ├── MomentumOscillators.cs        # APO, PPO, MACD, RSI, CMO, CCI, WILLR, TRIX, Aroon
│       │   ├── DirectionalMovement.cs        # +DM, −DM, +DI, −DI, DX, ADX, ADXR
│       │   ├── VolatilityIndicators.cs       # ATR, NATR, Bollinger Bands
│       │   ├── VolumeIndicators.cs           # OBV, AD, ADOSC, MFI
│       │   ├── StochasticIndicators.cs       # STOCH, STOCHF, StochRSI
│       │   ├── AdvancedIndicators.cs         # SAR, Hilbert Transform family
│       │   ├── MathTransforms.cs             # Trigonometric, exponential, and rounding transforms
│       │   ├── MathOperators.cs              # ADD, SUB, MULT, DIV, CUMSUM
│       │   ├── OverlapStudiesExtra.cs        # AB, ALMA, CKSTOP, Donchian, FRAMA, Ichimoku, Keltner, VWMA, ZigZag
│       │   ├── MomentumExtra.cs              # AO, AC, COG, CHI, Coppock, Connors RSI, and more
│       │   ├── VolatilityExtra.cs            # ADR, Bollinger width, Chaikin volatility, Mass Index, Percent B
│       │   ├── VolumeExtra.cs                # CMF, Force Index, EOM, Klinger, MFI, PVI, PVO
│       │   └── CandlestickPatterns.cs        # 30+ candlestick pattern recognizers
│       ├── Providers/
│       │   ├── InteractiveBrokers/
│       │   │   ├── InteractiveBrokersProvider.cs  # IPortfolioProvider over the IB client
│       │   │   ├── IInteractiveBrokersClient.cs   # Low-level client abstraction
│       │   │   ├── InteractiveBrokersClient.cs    # Socket connection and reader lifecycle
│       │   │   ├── EWrapperImpl.cs                # IB callback-to-task state machine
│       │   │   ├── AccountSummaryParser.cs        # Account tag parsing
│       │   │   └── SummaryResult.cs               # Internal summary correlation
│       │   └── YahooFinance/
│       │       ├── YahooFinanceProvider.cs   # Yahoo Finance v8 chart API client
│       │       └── Dto/                      # Internal JSON deserialization models
│       ├── IPortfolioProvider.cs             # Read-only portfolio provider abstraction
│       └── IMarketDataProvider.cs            # Provider abstraction interface
├── tests/
│   └── OpenQuant.NET.Tests/                  # xUnit tests
│       ├── Analysis/                         # Unit tests for all indicators
│       └── Providers/
│           ├── InteractiveBrokers/
│           │   ├── EWrapperImplTests.cs      # Unit tests (callback state machine)
│           │   └── Integration/              # Opt-in tests against TWS / IB Gateway
│           └── YahooFinance/
│               ├── YahooFinanceProviderTests.cs  # Unit tests (mocked HTTP)
│               └── Integration/                  # Integration tests (live API)
├── Directory.Build.props                     # Shared build settings & analyzers
├── .editorconfig                             # Code style rules
├── stylecop.json                             # StyleCop configuration
└── OpenQuant.NET.slnx                        # Solution file
```

## Code Quality

The project enforces code quality on every build via:

| Analyzer | Purpose |
|---|---|
| [StyleCop.Analyzers](https://github.com/DotNetAnalyzers/StyleCopAnalyzers) | Code style, ordering, documentation |
| [SonarAnalyzer.CSharp](https://github.com/SonarSource/sonar-dotnet) | Bug detection, security, maintainability |

Both are configured in `Directory.Build.props` with `TreatWarningsAsErrors=true`, so any violation fails the build. Suppressed rules (for modern C# compatibility) are documented in `.editorconfig`.

## API Reference

### `Candle`

| Property | Type | Description |
|---|---|---|
| `Timestamp` | `DateTimeOffset` | Date/time of the candle |
| `Open` | `decimal` | Opening price |
| `High` | `decimal` | Highest price |
| `Low` | `decimal` | Lowest price |
| `Close` | `decimal` | Closing price |
| `Volume` | `long` | Trading volume |

### `EnrichedCandle`

| Property | Type | Description |
|---|---|---|
| `Candle` | `Candle` | The original OHLCV candle |
| `Indicators` | `Dictionary<string, decimal>` | Computed indicator values keyed by name |

### `IMarketDataProvider`

| Member | Returns | Description |
|---|---|---|
| `Name` | `string` | Display name of the provider |
| `GetHistoricalCandlesAsync(symbol, from, to, cancellationToken = default)` | `Task<IReadOnlyList<Candle>>` | Retrieve candles for a date range |
| `GetCandlesAsync(symbol, asOf, count, cancellationToken = default)` | `Task<IReadOnlyList<Candle>>` | Retrieve the last N trading-day candles up to a date |
| `GetLatestCandleAsync(symbol, cancellationToken = default)` | `Task<Candle?>` | Retrieve the most recent candle |

### `IPortfolioProvider` (`OpenQuant`)

| Member | Returns | Description |
|---|---|---|
| `Name` | `string` | Display name of the provider |
| `GetAccountSummaryAsync(connectionInfo, cancellationToken = default)` | `Task<AccountSummary>` | Net liquidation, cash balance, and buying power |
| `GetHoldingsAsync(connectionInfo, cancellationToken = default)` | `Task<IReadOnlyList<PortfolioHolding>>` | Current positions |
| `GetOpenOrdersAsync(connectionInfo, cancellationToken = default)` | `Task<IReadOnlyList<OpenOrder>>` | All open orders |
| `GetTradesAsync(connectionInfo, cancellationToken = default)` | `Task<IReadOnlyList<Trade>>` | Simplified executions |
| `GetMarginInfoAsync(connectionInfo, cancellationToken = default)` | `Task<MarginInfo>` | Initial/maintenance margin and available funds |
| `GetExecutionFillsAsync(connectionInfo, executionFilter = null, cancellationToken = default)` | `Task<IReadOnlyList<ExecutionFill>>` | Full per-fill detail including commission and realized P&L |

### `IOptionsProvider` (`OpenQuant`)

| Member | Returns | Description |
|---|---|---|
| `GetOptionPricesAsync(symbol, scope = null, cancellationToken = default)` | `Task<IReadOnlyList<OptionQuote>>` | Current option premium quotes for a symbol |

### Interactive Brokers providers (`OpenQuant.Providers.InteractiveBrokers`)

| Type | Description |
|---|---|
| `InteractiveBrokersProvider` | Sealed. Implements `IPortfolioProvider` and `IOptionsProvider`. Two constructors: `InteractiveBrokersProvider(IInteractiveBrokersClient client)` (legacy, portfolio only; `GetOptionPricesAsync` throws `InvalidOperationException`) and `InteractiveBrokersProvider(IbConnectionInfo connectionInfo, RetryOptions? retryOptions = null)` (creates and owns its own client; supports options; disposing the provider disposes the client). |
| `IInteractiveBrokersClient` | Low-level contract. Mirrors the portfolio queries but exposes `GetExecutionsAsync(connectionInfo, executionFilter = null, cancellationToken = default)` and its alias `GetExecutionLotsAsync(...)`, plus `GetOptionPricesAsync(connectionInfo, symbol, scope = null, cancellationToken = default)` for option premium quotes. |
| `InteractiveBrokersClient` | Public, disposable implementation (`IDisposable`) with a parameterless constructor; connects on first request. The `TimeSpan` timeout constructor is internal. |

### `IbConnectionInfo` and portfolio models (`OpenQuant.Models`)

Unless noted otherwise, all properties below are required.

- `IbConnectionInfo`: `string Host`, `int Port`, `int ClientId`, `string? AccountId`.
- `AccountSummary`: `string AccountId`, `decimal NetLiquidation`, `decimal CashBalance`, `decimal BuyingPower`, `decimal TotalCashValue`, `string Currency`.
- `MarginInfo`: `string AccountId`, `decimal InitialMargin`, `decimal MaintenanceMargin`, `decimal AvailableFunds`.
- `PortfolioHolding`: `string Symbol`, `decimal Quantity`, `decimal AveragePrice`, `decimal MarketPrice`, `decimal UnrealizedPnL`, `decimal RealizedPnL`, `string Currency`, `string AccountId`, `Instrument Instrument`.
- `OpenOrder`: `int OrderId`, `string Symbol`, `decimal Quantity`, `decimal? LimitPrice` (optional), `string Status`, `DateTimeOffset SubmittedAt`, `string AccountId`, `string Action`, `string? OpenClose` (optional), `decimal FilledQuantity`, `decimal RemainingQuantity`, `Instrument Instrument`.
- `Trade`: `int TradeId`, `string ExecId`, `string AccountId`, `string Symbol`, `decimal Quantity`, `decimal Price`, `DateTimeOffset? ExecutionTime` (optional), `string Side`, `Instrument Instrument`.
- `ExecutionFill`: `int OrderId`, `int PermId`, `int ClientId`, `string ExecId`, `DateTimeOffset? Time` (optional), `string Account`, `string Exchange`, `string Side`, `decimal Quantity`, `decimal Price`, `decimal CumulativeQuantity`, `decimal AveragePrice`, `string Symbol`, `Instrument Instrument`, `decimal Commission`, `string CommissionCurrency`, `decimal RealizedPnL`, `decimal Yield`, `int YieldRedemptionDate`, `string ModelCode`, `string OrderReference`, `string? EconomicValueRule` (optional), `double EconomicValueMultiplier`, `string LastLiquidity`.
- `Instrument`: `string SecurityType`, `int ConId`, `string LocalSymbol`, `string Exchange`, `string? LastTradeDateOrContractMonth`, `decimal? Strike`, `string? Right`, `string? Multiplier`, `string? Currency`, `string? TradingClass`, `string? PrimaryExchange`, `int? UnderlyingConId` (always `null` with OpenTws.IbApi 9.79.1).
- `OptionQuote`: `string Symbol`, `string ContractId`, `double Strike`, `DateTime Expiry`, `OptionRight Right`, `double? Bid`, `double? Ask`, `double? Last`.
- `OptionScope`: `double? MinStrike`, `double? MaxStrike`, `int? MinExpiryDays`, `int? MaxExpiryDays`, `OptionRights Right` (all optional; `null` scope = all expiries, all strikes, both sides).
- `OptionRight`: `Call`, `Put`.
- `OptionRights`: flags — `None = 0`, `Calls = 1`, `Puts = 2`, `All = Calls | Puts`.

### `MovingAverage`

| Method | Description |
|---|---|
| `SMA(name, period)` | Simple moving average over `period` closing prices |
| `EMA(name, period)` | Exponential moving average; seeds with SMA, smoothing factor `2/(period+1)` |
| `WMA(name, period)` | Weighted moving average with linearly increasing weights |
| `HMA(name, period)` | Hull moving average — period ≥ 2 |
| `DEMA(name, period)` | Double exponential moving average: `2×EMA − EMA(EMA)` |
| `TEMA(name, period)` | Triple exponential moving average |
| `T3(name, period, volumeFactor)` | T3 triple-smoothed EMA with volume factor (default 0.7) |
| `TRIMA(name, period)` | Triangular moving average (SMA of SMA) — period ≥ 2 |
| `KAMA(name, period)` | Kaufman adaptive moving average — period ≥ 2 |

### `MovingMedian`

| Method | Description |
|---|---|
| `Median(name, period)` | Moving median; averages two middle values for even periods |

### `PriceTransform`

| Method | Description |
|---|---|
| `AvgPrice(name)` | Average price: (O+H+L+C)/4 |
| `MedPrice(name)` | Median price: (H+L)/2 |
| `TypPrice(name)` | Typical price: (H+L+C)/3 |
| `WclPrice(name)` | Weighted close: (H+L+2C)/4 |
| `Bop(name)` | Balance of Power: (C−O)/(H−L) |
| `TrueRange(name)` | True Range (lookback 1) |

### `RollingWindow`

| Method | Description |
|---|---|
| `Sum(name, period)` | Rolling sum |
| `Max(name, period)` / `Min(name, period)` | Rolling max / min |
| `MaxIndex(name, period)` / `MinIndex(name, period)` | Index of max / min in window |
| `MinMax(name, period)` | Both min and max (outputs `_Min`, `_Max`) |
| `MinMaxIndex(name, period)` | Indexes of both (outputs `_MinIdx`, `_MaxIdx`) |
| `MidPoint(name, period)` | (max close + min close) / 2 |
| `MidPrice(name, period)` | (highest high + lowest low) / 2 |
| `Mom(name, period)` | Momentum: close − close[n ago] |
| `Roc` / `Rocp` / `Rocr` / `Rocr100` | Rate of change variants |

### `StatisticFunctions`

| Method | Description |
|---|---|
| `Var(name, period)` | Population variance |
| `StdDev(name, period, nbDev)` | Standard deviation × nbDev |
| `LinearReg(name, period)` | Linear regression end value |
| `LinearRegAngle` / `LinearRegSlope` / `LinearRegIntercept` | Regression components |
| `Tsf(name, period)` | Time series forecast (regression + 1 step) |
| `Correl(name, period, seriesA, seriesB)` | Pearson correlation between two series |
| `Beta(name, period, asset, benchmark)` | Beta coefficient |

### `MomentumOscillators`

| Method | Description |
|---|---|
| `Apo(name, fast, slow)` | Absolute Price Oscillator |
| `Ppo(name, fast, slow)` | Percentage Price Oscillator |
| `Macd(name, fast, slow, signal)` | MACD (outputs `_MACD`, `_Signal`, `_Hist`) |
| `Rsi(name, period)` | Relative Strength Index (Wilder's smoothing) |
| `Cmo(name, period)` | Chande Momentum Oscillator |
| `Cci(name, period)` | Commodity Channel Index |
| `WillR(name, period)` | Williams %R |
| `UltOsc(name, p1, p2, p3)` | Ultimate Oscillator |
| `Trix(name, period)` | 1-day ROC of triple-smoothed EMA |
| `Aroon(name, period)` | Aroon (outputs `_Up`, `_Down`) |
| `AroonOsc(name, period)` | Aroon Oscillator |

### `DirectionalMovement`

| Method | Description |
|---|---|
| `PlusDM` / `MinusDM` | Smoothed directional movement |
| `PlusDI` / `MinusDI` | Directional indicators |
| `Dx(name, period)` | Directional Movement Index |
| `Adx(name, period)` | Average Directional Index |
| `Adxr(name, period)` | ADX Rating |

### `VolatilityIndicators`

| Method | Description |
|---|---|
| `Atr(name, period)` | Average True Range |
| `Natr(name, period)` | Normalized ATR: (ATR/Close)×100 |
| `BBands(name, period, nbDev)` | Bollinger Bands (outputs `_Upper`, `_Middle`, `_Lower`) |

### `VolumeIndicators`

| Method | Description |
|---|---|
| `Obv(name)` | On Balance Volume |
| `Ad(name)` | Chaikin A/D Line |
| `AdOsc(name, fast, slow)` | Chaikin A/D Oscillator |
| `Mfi(name, period)` | Money Flow Index |

### `StochasticIndicators`

| Method | Description |
|---|---|
| `Stoch(name, fastK, slowK, slowD)` | Stochastic Oscillator (outputs `_K`, `_D`) |
| `StochF(name, fastK, fastD)` | Fast Stochastic |
| `StochRsi(name, rsi, stoch, k, d)` | Stochastic RSI |

### `AdvancedIndicators`

| Method | Description |
|---|---|
| `Sar(name, accel, max)` | Parabolic SAR |
| `HtTrendline(name)` | Hilbert Transform - Instantaneous Trendline |
| `HtDcPeriod(name)` | Hilbert Transform - Dominant Cycle Period |
| `HtDcPhase(name)` | Hilbert Transform - Dominant Cycle Phase |
| `HtPhasor(name)` | Phasor Components (outputs `_InPhase`, `_Quadrature`) |
| `HtSine(name)` | SineWave (outputs `_Sine`, `_LeadSine`) |
| `HtTrendMode(name)` | Trend vs Cycle Mode (1 or 0) |

### `CandlestickPatterns`

59 pattern recognizers including: `Doji`, `DragonflyDoji`, `GravestoneDoji`, `LongLeggedDoji`, `Hammer`, `InvertedHammer`, `HangingMan`, `ShootingStar`, `Marubozu`, `ClosingMarubozu`, `SpinningTop`, `Engulfing`, `Harami`, `HaramiCross`, `Piercing`, `DarkCloudCover`, `MorningStar`, `EveningStar`, `MorningDojiStar`, `EveningDojiStar`, `ThreeWhiteSoldiers`, `ThreeBlackCrows`, `LongLine`, `ShortLine`, `DojiStar`, `BeltHold`, `Kicking`, `MatchingLow`, `HomingPigeon`, `Counterattack`, `RickshawMan`, `HighWave`, `Tristar`, `StickSandwich`, `Thrusting`, `InNeck`, `OnNeck`, `SeparatingLines`, `TwoCrows`, `ThreeInside`, `ThreeLineStrike`, `ThreeStarsInSouth`, `AbandonedBaby`, `AdvanceBlock`, `Breakaway`, `ConcealingBabySwallow`, `GapSideSideWhite`, `Hikkake`, `HikkakeMod`, `IdenticalThreeCrows`, `KickingByLength`, `LadderBottom`, `MatHold`, `RisingFallingThreeMethods`, `StalledPattern`, `Takuri`, `TasukiGap`, `Unique3River`, `UpsideGap2Crows`, `XSideGap3Methods`.

### `IbConnectionInfo`

| Property | Type | Description |
|---|---|---|
| `Host` | `string` (required) | Hostname or IP address of the TWS / IB Gateway instance |
| `Port` | `int` (required) | API server port — TWS live `7496`, TWS paper `7497`, IB Gateway live `4001`, IB Gateway paper `4002` |
| `ClientId` | `int` (required) | Client identifier to distinguish this client from others |
| `AccountId` | `string?` | IB account identifier (e.g. `"U1234567"`); omit to use the logged-in account |

### `TwsHistoricalDataProvider`

Implements `ICanonicalMarketDataProvider` (which extends `IMarketDataProvider`) using the Interactive Brokers API. Defaults to US stock contracts (`SecType = "STK"`, `Currency = "USD"`, `Exchange = "SMART"`). Canonical overloads accept a `CanonicalInstrument`.

| Member | Returns | Description |
|---|---|---|
| `Name` | `string` | Always `"Interactive Brokers"` |
| `GetHistoricalCandlesAsync(instrument, from, to)` | `Task<IReadOnlyList<Candle>>` | Retrieve candles for a date range. `to` must be later than `from`. |
| `GetCandlesAsync(instrument, asOf, count)` | `Task<IReadOnlyList<Candle>>` | Retrieve the last N trading-day candles up to a date. |
| `GetLatestCandleAsync(instrument)` | `Task<Candle?>` | Retrieve the most recent candle. Uses a 2-hour lookback window. |

Constructor: `TwsHistoricalDataProvider(IInteractiveBrokersClient client, IbConnectionInfo connectionInfo, ISymbolTranslator? translator = null, IIbContractResolver? contractResolver = null)`.

### `InteractiveBrokersClient`

Low-level client over the official OpenTws.IbApi library. Manages a single socket connection and translates IB callbacks into task-based methods. Implements `IInteractiveBrokersClient` and `IIbContractResolver` (`ResolveContractAsync`).

| Member | Returns | Description |
|---|---|---|
| `GetAccountSummaryAsync(connectionInfo)` | `Task<AccountSummary>` | Net liquidation, cash balance, buying power |
| `GetHoldingsAsync(connectionInfo)` | `Task<IReadOnlyList<PortfolioHolding>>` | Current portfolio positions |
| `GetOpenOrdersAsync(connectionInfo)` | `Task<IReadOnlyList<OpenOrder>>` | All open orders |
| `GetTradesAsync(connectionInfo)` | `Task<IReadOnlyList<Trade>>` | Recent executions (simplified) |
| `GetMarginInfoAsync(connectionInfo)` | `Task<MarginInfo>` | Initial/maintenance margin, available funds |
| `GetExecutionsAsync(connectionInfo, filter)` | `Task<IReadOnlyList<ExecutionFill>>` | Full execution lots with commission and P&L |
| `GetHistoricalCandlesAsync(connectionInfo, contract, from, to)` | `Task<IReadOnlyList<Candle>>` | Historical OHLCV for a specific `IBApi.Contract` |
| `GetOptionPricesAsync(connectionInfo, symbol, scope = null, cancellationToken = default)` | `Task<IReadOnlyList<OptionQuote>>` | Current option premium quotes for a symbol |
| `ResolveContractAsync(connectionInfo, contract, cancellationToken)` | `Task<Contract>` | Authoritative ConId resolution via `reqContractDetails` with `reqMatchingSymbols` fallback |

### `InteractiveBrokersProvider`

Implements `IPortfolioProvider` and `IOptionsProvider` using an `InteractiveBrokersClient`. Provides a high-level interface for portfolio, account, and option premium data.

| Member | Returns | Description |
|---|---|---|
| `Name` | `string` | Always `"Interactive Brokers"` |
| `GetAccountSummaryAsync(connectionInfo)` | `Task<AccountSummary>` | Account summary |
| `GetHoldingsAsync(connectionInfo)` | `Task<IReadOnlyList<PortfolioHolding>>` | Portfolio holdings |
| `GetOpenOrdersAsync(connectionInfo)` | `Task<IReadOnlyList<OpenOrder>>` | Open orders |
| `GetTradesAsync(connectionInfo)` | `Task<IReadOnlyList<Trade>>` | Recent trades |
| `GetMarginInfoAsync(connectionInfo)` | `Task<MarginInfo>` | Margin information |
| `GetExecutionFillsAsync(connectionInfo, filter)` | `Task<IReadOnlyList<ExecutionFill>>` | Execution fills |
| `GetOptionPricesAsync(symbol, scope = null, cancellationToken = default)` | `Task<IReadOnlyList<OptionQuote>>` | Current option premium quotes (owning constructor only) |

`OptionSnapshotMarketDataType` (`int?` property, default `null` = TWS default) sets the market-data mode for option snapshots via `reqMarketDataType` (e.g. `4` for delayed-frozen when live options data is not subscribed); it is forwarded to the owned client. `InteractiveBrokersClient` exposes the same `OptionSnapshotMarketDataType` property.

### `YahooFinanceProvider`

Implements `ICanonicalMarketDataProvider` (which extends `IMarketDataProvider`) and `IOptionsProvider` using the Yahoo Finance v8 chart API and v7 options endpoint. Canonical overloads accept a `CanonicalInstrument`. Accepts an `HttpClient` and optional `baseUri`, `retryOptions`, and `translator` parameters.

| Member | Returns | Description |
|---|---|---|
| `GetOptionPricesAsync(symbol, scope = null, cancellationToken = default)` | `Task<IReadOnlyList<OptionQuote>>` | Current option premium quotes for a symbol |

## License

This project is licensed under the MIT License — see the [LICENSE](LICENSE) file for details.
