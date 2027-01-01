# Canonical Symbol Translator

## Summary

Introduce a two-type canonical model — `CanonicalSymbol` (ticker/listing identity) and `CanonicalInstrument` (composes a symbol with asset class and contract terms) — plus deterministic translation to Yahoo Finance tickers and `IBApi.Contract`, then expose canonical overloads on both market-data providers without breaking the existing `string`-based `IMarketDataProvider` API. This lets callers use one symbol vocabulary (`BRK.B`, `SPX`, `EUR.USD`) across Yahoo and TWS while making unsupported or ambiguous mappings fail explicitly.

## Inputs

- `ARCHITECTURE.md` — planned symbol-layer architecture and design rules.
- `README.md` — current provider usage and symbol examples.
- `src/OpenQuant.NET/IMarketDataProvider.cs`, `src/OpenQuant.NET/Providers/YahooFinance/YahooFinanceProvider.cs`, `src/OpenQuant.NET/Providers/InteractiveBrokers/TwsHistoricalDataProvider.cs`, `src/OpenQuant.NET/Models/Instrument.cs`.

## Goals and success metrics

- One canonical symbol string/value works for both `YahooFinanceProvider` and `TwsHistoricalDataProvider` for US stocks (including class shares), curated international equities, major indices, and FX pairs.
- Round-trip `FromYahooSymbol(ToYahooSymbol(s))` and `FromIbContract(ToIbContract(s))` preserve canonical identity for supported cases.
- Zero network calls in translation; 100% of new translator/model logic covered by deterministic xUnit tests.
- `dotnet build -c Debug` stays clean (0 warnings, 0 errors with `TreatWarningsAsErrors` + StyleCop + SonarAnalyzer) and `dotnet test -c Debug --filter "Category!=Integration"` passes.

## Non-goals

- Breaking `IMarketDataProvider` or changing existing provider-native `string` method behavior.
- Adding external symbol-mapping NuGet packages or runtime network lookups.
- Reliable Yahoo historical data for options (Yahoo's chart API does not support option chains).
- Caching for IB `reqContractDetails` / `reqMatchingSymbols` results (follow-up).

## Locked API contract (shared by all agents)

Files under `src/OpenQuant.NET/Symbols/` in namespace `OpenQuant.Symbols`:

```csharp
using OpenQuant.Models;  // required for OptionRight

public enum AssetClass { Stock, Index, Option, Future, Forex, Crypto }
// OptionRight is defined in OpenQuant.Models, not OpenQuant.Symbols

// CanonicalSymbol — ticker/listing identity only (no asset class or derivative fields)
public sealed record CanonicalSymbol
{
    public CanonicalSymbol(
        string root,
        string? currency = null,
        string? exchangeMic = null);

    public string Root { get; }
    public string? Currency { get; }
    public string? ExchangeMic { get; }       // ISO 10383 MIC, uppercase; null = home/default listing
}

// CanonicalInstrument — composes CanonicalSymbol with asset class and contract terms
public sealed record CanonicalInstrument
{
    // Convenience ctor: all parameters in one call
    public CanonicalInstrument(
        string root,
        AssetClass assetClass = AssetClass.Stock,
        string? currency = null,
        string? exchangeMic = null,
        DateOnly? expiration = null,
        decimal? strike = null,
        OptionRight? right = null,
        string? multiplier = null);

    // Composition ctor: share a CanonicalSymbol across instruments
    public CanonicalInstrument(
        CanonicalSymbol symbol,
        AssetClass assetClass = AssetClass.Stock,
        DateOnly? expiration = null,
        decimal? strike = null,
        OptionRight? right = null,
        string? multiplier = null);

    public CanonicalSymbol Symbol { get; }
    public AssetClass AssetClass { get; }
    public DateOnly? Expiration { get; }
    public decimal? Strike { get; }
    public OptionRight? Right { get; }
    public string? Multiplier { get; }
    // Pass-through convenience properties (excluded from value equality)
    public string Root => Symbol.Root;
    public string? Currency => Symbol.Currency;
    public string? ExchangeMic => Symbol.ExchangeMic;
}

public sealed class SymbolTranslationException : Exception
{
    public SymbolTranslationException(string message, string? symbol = null, Exception? innerException = null);
    public string? Symbol { get; }
}

public interface IYahooSymbolTranslator
{
    string ToYahooSymbol(CanonicalInstrument instrument);
    CanonicalInstrument FromYahooSymbol(string symbol);
}

public interface IIbContractTranslator
{
    IBApi.Contract ToIbContract(CanonicalInstrument instrument);
    CanonicalInstrument FromIbContract(IBApi.Contract contract);
}

public interface ISymbolTranslator : IYahooSymbolTranslator, IIbContractTranslator { }

public sealed class DefaultSymbolTranslator : ISymbolTranslator
{
    public static DefaultSymbolTranslator Instance { get; } = new();
    // public parameterless constructor also available
}
```

`CanonicalSymbol` validation (thrown from its constructor):
- `root`: non-null/non-whitespace, trimmed, uppercased with `InvariantCulture`; must not contain whitespace; `.` allowed for share classes.
- `currency`: if set, exactly 3 ASCII letters (normalized); `exchangeMic`: if set, 4 uppercase ASCII letters/digits (normalized).

`CanonicalInstrument` validation (thrown from its constructor):
- `AssetClass.Option`: requires `Expiration`, `Strike > 0`, `Right`; `Multiplier` optional positive numeric string (defaults to `"100"` when translating to IB).
- `AssetClass.Future`: `Expiration` optional at construction (required only when translating to an IB contract); `Strike`, `Right`, `Multiplier` must be `null`.
- `AssetClass.Forex`: `Symbol.Root` must match `^[A-Z]{3}\.[A-Z]{3}$` (BASE.QUOTE currency codes). `AssetClass.Crypto`: `Symbol.Root` must match `^[A-Z0-9]{2,6}\.[A-Z]{3}$` (2-6 character alphanumeric base and 3-letter currency quote, e.g. `BTC.USD`, `DOGE.USD`); for both, `Currency` defaults to the QUOTE part when omitted and must equal QUOTE when supplied (`ArgumentException` otherwise); `Expiration`, `Strike`, `Right`, `Multiplier` must be `null`.
- Other asset classes: `Expiration`, `Strike`, `Right`, `Multiplier` must be `null`.

> **Note:** `AssetClass` is defined in `OpenQuant.Symbols.AssetClass`; `OptionRight` reuses `OpenQuant.Models.OptionRight` (not `OpenQuant.Symbols`).

New interface in `src/OpenQuant.NET/ICanonicalMarketDataProvider.cs` (namespace `OpenQuant`):

```csharp
public interface ICanonicalMarketDataProvider : IMarketDataProvider
{
    Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(CanonicalInstrument instrument, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Candle>> GetCandlesAsync(CanonicalInstrument instrument, DateTimeOffset asOf, int count, CancellationToken cancellationToken = default);
    Task<Candle?> GetLatestCandleAsync(CanonicalInstrument instrument, CancellationToken cancellationToken = default);
}
```

Constructor additions (all optional parameters appended last, preserving source compatibility):
- `YahooFinanceProvider(HttpClient httpClient, Uri? baseUri = null, RetryOptions? retryOptions = null, ISymbolTranslator? translator = null)` (`RetryOptions` is `public sealed record` in `OpenQuant.Infrastructure`)
- `TwsHistoricalDataProvider(IInteractiveBrokersClient client, IbConnectionInfo connectionInfo, ISymbolTranslator? translator = null, IIbContractResolver? contractResolver = null)`

## Mapping rules (canonical <-> provider)

Canonical root uses `.` for class shares (`BRK.B`), uppercase; `Currency` defaults to `USD` for US stocks, to the mapped currency for international equities/FX/crypto; `ExchangeMic` is optional and defaults to the home listing. The `CanonicalInstrument.Symbol` property holds the `CanonicalSymbol` (ticker, currency, MIC); `CanonicalInstrument.Root` is a convenience pass-through.

1. **US stocks** (`AssetClass.Stock`, MIC in `{XNYS, XNAS, ARCX}` or `null`):
   - Yahoo: replace `.` with `-` (`BRK.B` -> `BRK-B`).
   - IB: `Symbol = root.Replace('.', ' ')`, `SecType = "STK"`, `Currency = "USD"`, `Exchange = "SMART"`.
   - Reverse Yahoo `<ROOT>-<CLASS>` -> `ROOT.CLASS` Stock/USD; reverse IB `STK`/`SMART`/`USD` -> canonical root with `ExchangeMic = null` (home listing); explicit `NYSE`/`NASDAQ`/`AMEX` exchange maps back to `XNYS`/`XNAS`/`ARCX`.
2. **Curated international equity MIC table** (MIC -> Yahoo suffix, IB exchange, currency):
   - `XTKS` -> `.T`, `TYO`, `JPY`; `XETR` -> `.DE`, `IBIS`, `EUR`; `XLON` -> `.L`, `LSE`, `GBP`;
   - `XTOR` -> `.TO`, `TSX`, `CAD`; `XASX` -> `.AX`, `ASX`, `AUD`; `XHKG` -> `.HK`, `HKEX`, `HKD`;
   - `XPAR` -> `.PA`, `SBF`, `EUR`; `XSWX` -> `.SW`, `SWX`, `CHF`; `XAMS` -> `.AS`, `AEB`, `EUR`.
   - IB `Contract.Symbol` = canonical root; `Currency` and `Exchange` from the table; Yahoo = `root + suffix`.
   - Reverse mapping applies the same table in both directions; unknown suffix/exchange throws `SymbolTranslationException`.
3. **Indices** (`AssetClass.Index`, explicit table):
   - `SPX` -> Yahoo `^GSPC`, IB `SPX`/`IND`/`CBOE`/`USD`
   - `NDX` -> `^NDX`, `NDX`/`IND`/`NASDAQ`/`USD`
   - `DJI` -> `^DJI`, `DJI`/`IND`/`NYSE`/`USD`
   - `RUT` -> `^RUT`, `RUT`/`IND`/`CBOE`/`USD`
   - `VIX` -> `^VIX`, `VIX`/`IND`/`CBOE`/`USD`
   - Reverse Yahoo `^...` and IB `IND` contracts use the same table; unmapped throws.
4. **FX** (`AssetClass.Forex`, root must match `^[A-Z]{3}\.[A-Z]{3}$`, currency = quote):
   - Yahoo: `<BASE><QUOTE>=X`; IB: `Symbol = "<BASE>.<QUOTE>"`, `SecType = "CASH"`, `Exchange = "IDEALPRO"`, `Currency = QUOTE`.
   - Reverse Yahoo and IB CASH contracts; Currency defaults to QUOTE when omitted and must equal QUOTE when supplied.
5. **Crypto** (`AssetClass.Crypto`, root must match `^[A-Z0-9]{2,6}\.[A-Z]{3}$`, currency = quote):
   - Yahoo: `<BASE>-<QUOTE>`; IB: `Symbol = BASE`, `SecType = "CRYPTO"`, `Exchange = "PAXOS"`, `Currency = QUOTE`.
   - Reverse Yahoo and IB CRYPTO contracts; Currency defaults to QUOTE when omitted and must equal QUOTE when supplied.
6. **Options** (`CanonicalInstrument.AssetClass == Option`):
   - IB: `Symbol = root`, `SecType = "OPT"`, `Currency = canonical.Currency ?? "USD"`, `Exchange = "SMART"`, `LastTradeDateOrContractMonth = Expiration.ToString("yyyyMMdd", InvariantCulture)`, `Strike`, `Right = Right == Call ? "C" : "P"`, `Multiplier = canonical.Multiplier ?? "100"`.
   - Yahoo: always throws `SymbolTranslationException` (Yahoo chart API has no option-chain history).
   - Reverse IB `OPT` -> canonical Option; reverse Yahoo options unsupported.
7. **Futures** (`CanonicalInstrument.AssetClass == Future`):
   - IB: `Symbol = root`, `SecType = "FUT"`, `Currency = canonical.Currency ?? "USD"`, `Exchange = mapped IB exchange (CME -> "CME", NQ -> "CME", YM -> "CBOT", CL -> "NYMEX", GC -> "COMEX")`, `LastTradeDateOrContractMonth = Expiration.ToString("yyyyMMdd", InvariantCulture)`.
   - Yahoo: curated `ES -> ES=F`, `NQ -> NQ=F`, `YM -> YM=F`, `CL -> CL=F`, `GC -> GC=F`; unmapped root throws.
   - Reverse IB `FUT` for mapped exchanges (accepts `yyyyMMdd` or `yyyyMM` `LastTradeDateOrContractMonth`; month-only normalizes to the 1st of the month); reverse Yahoo `...=F` for mapped roots.

Any unmapped, ambiguous, or malformed input throws `SymbolTranslationException` with the offending symbol in `Symbol` and a descriptive message (inner `ArgumentException`s from model validation are wrapped in `SymbolTranslationException` by both `FromYahooSymbol` and `FromIbContract`). Syntactically valid unadorned ticker strings default to US `Stock` (`USD`, `ExchangeMic = null`); malformed strings (stray `.`/`-` separators, leftover `=X`/`=F` that aren't valid derivatives, unknown exchange suffixes) throw `SymbolTranslationException`. Yahoo reverse parsing (`FromYahooSymbol`) is case-insensitive across all ticker categories (e.g. `brk-b`, `btc-usd`, `eurusd=x`, `es=f`, `sap.de`).

## Milestones

| Milestone | Goal | Tasks |
| --- | --- | --- |
| M1 — Canonical core | Immutable model, exceptions, translator interface/contract | 01, 02 |
| M2 — Provider integration | Canonical overloads on both providers, docs | 03, 04 |
| M3 — Verification | Build, tests, review gate | 05 |

## Task list

| # | Task | Milestone | Size | Depends on |
| --- | --- | --- | --- | --- |
| 01 | Canonical symbol model and validation (`01-canonical-symbol-model.md`) | M1 | S | — |
| 02 | Translator interfaces and default rules (`02-default-symbol-translator.md`) | M1 | L | 01 |
| 03 | Canonical provider APIs (`03-canonical-provider-apis.md`) | M2 | M | 01, 02 |
| 04 | README and docs (`04-documentation.md`) | M2 | S | 02, 03 |
| 05 | Full verification and review gate (`05-verification.md`) | M3 | S | 01–04 |

## Dependency order and parallel tracks

- **Track A (start now):** T01, T03 (against the locked API contract), T04 (against the locked API contract) can run in parallel because their file ownership is disjoint.
- **Track B (after T01):** T02 implements the translator against the real `CanonicalSymbol` and `CanonicalInstrument` types.
- **Sequential gate:** T05 runs only after T01–T04 are on disk and building cleanly.

## Decision log

| Question | Decision | Alternatives | Rationale |
| --- | --- | --- | --- |
| Canonical representation | Two-type model: `CanonicalSymbol` (ticker/listing only) + `CanonicalInstrument` (composes symbol with asset class and contract terms) | Single type with all fields; single canonical string | Separates ticker identity from product terms; `Symbol` property on `Instrument` extracts ticker; prevents invalid combinations (e.g. strike on a stock). |
| Class-share separator | `.` canonical, `-` Yahoo, space IB | Space canonical; explicit per-symbol table | Least surprising for .NET callers; deterministic generic rule covers all class shares. |
| Exchange identity | ISO 10383 MIC | IB exchange codes; Yahoo suffixes | Provider-neutral and unambiguous; maps cleanly into both provider tables. |
| API compatibility | Additive `ICanonicalMarketDataProvider` + optional translator ctor params | Replace `string` in `IMarketDataProvider` | No breaking change for existing consumers; new callers opt into canonical overloads. |
| Unsupported Yahoo derivatives | Throw `SymbolTranslationException` | Best-effort OCC string generation | Yahoo chart API does not provide option history; failing explicitly avoids fake data. |
| Authoritative IB resolution | Implemented via `reqContractDetails` / `reqMatchingSymbols` in `InteractiveBrokersClient.ResolveContractAsync` with ambiguity detection | Defer to follow-up | Deterministic conId resolution without caching is now included; caching remains out of scope. |
| Architecture doc | Update root `ARCHITECTURE.md` | No architectural changes entry | New public layer and DI seam change the architecture. |

## Risks and assumptions

- **Mapping drift:** exchange suffixes and IB routing codes can change. Mitigated by a single curated table with unit tests; users can inject a custom `ISymbolTranslator`.
- **Ambiguous roots:** some short tickers exist on multiple exchanges. Policy is fail-fast when `ExchangeMic` is null for cross-listed roots; callers specify MIC to disambiguate.
- **IB crypto availability:** IB crypto historical candles depend on account permissions/data feed; translation is valid but live results may be empty. Documented in README.
- **Analyzer strictness:** `TreatWarningsAsErrors` + StyleCop + SonarAnalyzer; every new public type/member needs XML docs.

## Open questions / next steps

- Follow-up (Tier 3): add caching for IB `reqContractDetails` / `reqMatchingSymbols` results, plus `CanonicalSymbol` overloads on `IPortfolioProvider` consumers.
- Follow-up: configurable translation table loaded from JSON if the curated set needs to grow without a release.
