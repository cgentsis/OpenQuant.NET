# OpenQuant.NET Architecture

This document describes the architecture of the OpenQuant.NET solution. It is the
reference for implementation planning: every task in `docs/plans/` must state its
impact against the sections below.

## Overview

OpenQuant.NET is a C#/.NET library (`net11.0`) that provides unified financial data
access across multiple sources (Yahoo Finance, Interactive Brokers) through a small
set of provider interfaces. The library is retrieval-only: it fetches and normalises
market data; it does not persist, stream, or analyse it.

## Solution layout

| Project | Purpose |
| --- | --- |
| `src/OpenQuant.NET` | The library. Public provider interfaces, models, and provider implementations. |
| `tests/OpenQuant.NET.Tests` | xUnit test project (unit + opt-in integration tests). Has `InternalsVisibleTo` access to the library. |
| `CrossCheckRunner` | Console harness for cross-checking provider output. |

Build configuration (root `Directory.Build.props`): `TreatWarningsAsErrors`,
StyleCop.Analyzers + SonarAnalyzer, Nerdbank.GitVersioning. All new code must build
clean under these analyzers.

## Public API surface

### Provider interfaces (namespace `OpenQuant`)

| Interface | Implemented by | Contract |
| --- | --- | --- |
| `IMarketDataProvider` | `YahooFinanceProvider`, `TwsHistoricalDataProvider` | Historical candles, latest candle (provider-native `string symbol`). |
| `ICanonicalMarketDataProvider` *(new, 2026-12-22 plan)* | `YahooFinanceProvider`, `TwsHistoricalDataProvider` | `IMarketDataProvider` plus `CanonicalInstrument` overloads of the three candle methods; provider-neutral symbol resolution via an injected `ISymbolTranslator`. |
| `IPortfolioProvider` | `InteractiveBrokersProvider` | Account summary, holdings, open orders, trades, margin. |
| `IOptionsProvider` *(new, 2026-12-27 plan)* | `YahooFinanceProvider`, `InteractiveBrokersProvider` | One-shot option premium snapshot: `Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(string symbol, OptionScope? scope = null, CancellationToken ct = default)`. |

Providers are the unit of configuration and connection. A provider may implement
multiple interfaces (e.g. `YahooFinanceProvider` implements `IMarketDataProvider`,
`ICanonicalMarketDataProvider`, and `IOptionsProvider`).

### Models (namespace `OpenQuant.Models`, folder `src/OpenQuant.NET/Models/`)

Existing: `Instrument`, `Candle`, `EnrichedCandle`, `AccountSummary`, `OpenOrder`,
`PortfolioHolding`, `Trade`, `ExecutionFill`, `MarginInfo`, `IbConnectionInfo`.

New (2026-12-27 plan):

- `OptionQuote` — flat public record: `Symbol`, `ContractId` (provider-specific:
  Yahoo `contractSymbol`, IB `conId`), `Strike`, `Expiry`, `Right`
  (`OptionRight`), `Bid`/`Ask`/`Last` (`double?`; a missing tick is `null`, never a
  fabricated zero). Contracts where all three prices are null are omitted from results.
- `OptionRight` — `Call` / `Put`. The canonical symbol layer reuses this enum for
  `CanonicalSymbol.Right`.
- `OptionRights` — `[Flags]` enum: `None = 0`, `Calls = 1`, `Puts = 2`,
  `All = Calls | Puts`.
- `OptionScope` — public record with `init` properties: `MinStrike`, `MaxStrike`
  (inclusive `double?` bounds), `MinExpiryDays`, `MaxExpiryDays` (inclusive
  days-to-expiry window, `int?`; a specific expiry is selected by
  `MinExpiryDays == MaxExpiryDays`; null window = all expiries), `Right`
  (`OptionRights`, default `All`).
- `OptionQuoteComparer` — internal `IComparer<OptionQuote>` (expiry ascending,
  then strike ascending, then right, Call before Put); both providers sort their
  results with it, fulfilling the documented "ordered by expiry then strike"
  contract.

### Canonical symbols (namespace `OpenQuant.Symbols`, folder `src/OpenQuant.NET/Symbols/`)

New (2026-12-22 plan):

- `CanonicalSymbol` — ticker/listing identity: immutable, validated record with `Root` (uppercased), optional `Currency` (3 ASCII letters), and optional `ExchangeMic` (ISO 10383, 4 chars). Never carries asset class or derivative fields.
- `CanonicalInstrument` — composes a `CanonicalSymbol` with an `AssetClass` and optional contract terms (`Expiration`, `Strike`, `Right`, `Multiplier`). All provider-facing APIs accept `CanonicalInstrument`.
- `AssetClass` — `Stock`, `Option`, `Future`, `Forex`, `Crypto`, `Index`.
- `ISymbolTranslator` / `IYahooSymbolTranslator` / `IIbContractTranslator` —
  conversion to/from provider-specific representations. `DefaultSymbolTranslator`
  implements deterministic, offline rules and curated exchange/index tables;
  unsupported or ambiguous mappings throw `SymbolTranslationException`.
- `IIbContractResolver` — authoritative IB conId resolution (see Canonical symbol layer).

## Canonical symbol layer

The `OpenQuant.Symbols` layer introduces two types — `CanonicalSymbol` (ticker/listing identity) and `CanonicalInstrument` (composed with asset class and contract terms) — plus stateless translation rules so the same logical instrument can be addressed consistently across Yahoo Finance and Interactive Brokers.

- **Legacy string overloads are pass-through.** `IMarketDataProvider` is unchanged and
  provider-native `string` behavior is preserved: `YahooFinanceProvider` uses
  `Uri.EscapeDataString(symbol)` in the Yahoo chart URL, and
  `TwsHistoricalDataProvider.BuildContract` maps `string symbol` to
  `new Contract { Symbol = symbol, SecType = "STK", Currency = "USD", Exchange = "SMART" }`.
  Callers of these overloads still supply provider-specific tickers (for example
  `BRK-B` on Yahoo vs `BRK B` on IB).
- **`ICanonicalMarketDataProvider : IMarketDataProvider`** adds `CanonicalInstrument`
  overloads of the three candle methods. Both providers implement it with an optional
  injected `ISymbolTranslator` (defaulting to `DefaultSymbolTranslator.Instance`).
- **Authoritative IB conId resolution.** `IIbContractResolver` (implemented by
  `InteractiveBrokersClient.ResolveContractAsync`) resolves a canonical symbol to an
  authoritative IB `ConId` via `reqContractDetails` with unique-match detection
  (`FindUniqueMatch`: exact symbol > requested exchange > `SMART` > other exact-symbol matches, deduped by `ConId`; multiple distinct `ConId`s in the selected tier throw `SymbolTranslationException`; no non-matching symbol substitution)
  and a `reqMatchingSymbols` fallback. `TwsHistoricalDataProvider` consumes it
  optionally (4th ctor parameter `IIbContractResolver? contractResolver`); when
  present, canonical IB lookups use the resolved contract rather than the
  translator's best-effort `Contract`.

### Design rules

1. **Additive, source-compatible.** `IMarketDataProvider` is unchanged and provider-native
   `string` behavior is preserved. Both provider constructors append an optional
   `ISymbolTranslator? translator = null` parameter (source-compatible; changes the
   compiled constructor signature).
2. **Canonical is the vocabulary for new callers.** Provider-native string overloads
   remain pass-through.
3. **Explicit failure over guessing.** Ambiguous listings, unmapped exchanges, and
   unsupported Yahoo derivatives fail with context-rich exceptions.
4. **Deterministic, offline translation; optional authoritative resolution.**
   Translation requires no network access. Authoritative IB conId resolution
   (`reqContractDetails`/`reqMatchingSymbols`) runs only when an `IIbContractResolver`
   is injected.

### Known limitation

`CanonicalInstrument.Symbol.ExchangeMic` carries the MIC on the ticker symbol. IB round-trip loses exchange-MIC fidelity for US stocks routed via `SMART`: a canonical US stock with
`Symbol.ExchangeMic` `XNAS`/`ARCX`/`XNYS` translates to IB as `SMART/USD`, and `FromIbContract` maps
`SMART/USD` back to `Symbol.ExchangeMic = null` (home/default listing), so the explicit MIC is lost on round-trip.
Explicit exchange names (`NYSE` → `XNYS`, `NASDAQ` → `XNAS`, `AMEX` → `ARCX`) and curated international
exchanges do map back to their MIC.

`FromYahooSymbol` returns `Symbol.ExchangeMic = null` for US stocks, class shares, indices, futures, FX, and crypto,
but returns the curated MIC (e.g. `XETR` for `.DE` suffix) for international equities.
Any `Symbol.ExchangeMic` set on the canonical instrument is lost on round-trip through Yahoo for non-international equities.
Documented in the README as a known limitation.

## Dependency direction

```
OpenQuant.Models / OpenQuant.Symbols  (value types, no I/O)
        ^
        |
OpenQuant (IMarketDataProvider, ICanonicalMarketDataProvider, IOptionsProvider)
        ^
        |
OpenQuant.Providers.YahooFinance  ---> IYahooSymbolTranslator
OpenQuant.Providers.InteractiveBrokers ---> IIbContractTranslator (IBApi.Contract), IIbContractResolver
```

Tests mirror `src/` under `tests/OpenQuant.NET.Tests/` and must not require network
access for unit tests. `Directory.Build.props` enables `TreatWarningsAsErrors`,
`EnforceCodeStyleInBuild`, StyleCop.Analyzers, and SonarAnalyzer.CSharp; all public
types and members require XML documentation.

## Provider architecture

### Yahoo Finance (`src/OpenQuant.NET/Providers/YahooFinance/`)

- `YahooFinanceProvider` — `sealed class`, ctor `(HttpClient, Uri? baseUri = null,
  RetryOptions? retryOptions = null, ISymbolTranslator? translator = null)`.
  Owns its `HttpClient`; all requests go through it. Implements `IMarketDataProvider`,
  `ICanonicalMarketDataProvider`, and `IOptionsProvider`. Options endpoints are
  addressed at the Yahoo host derived from the configured base URI.
- `Dto/` — `internal sealed record` DTOs with `[JsonPropertyName]` attributes that
  mirror the Yahoo REST JSON shape (e.g. `YahooChart`, `YahooQuote`).

New (2026-12-27 plan):

- `Dto/` gains option-chain DTOs for the v7 endpoint
  (`/v7/finance/options/{symbol}`): response → `optionChain.result[0]` →
  `options[]` (per expiry, with `calls[]`/`puts[]`). Live-verified schema
  (2026-12-31): entry `expirationDate` is a Unix seconds integer (`long?`),
  per-contract expiry is `"expiration"` (`long?`), and `lastTradeDate` is the
  last-trade timestamp (last-resort expiry fallback only). Other fields:
  `contractSymbol`, `strike`, `bid`, `ask`, `lastPrice`.
- `YahooFinanceProvider` implements `IOptionsProvider`. Auth flow: cookie from
  `fc.yahoo.com`, crumb from `/v1/test/getcrumb`, then
  `GET /v7/finance/options/{symbol}?crumb={crumb}`; crumb refreshed on 401 (both
  on options 401 and on crumb 401). Cookie, crumb, and options requests send a
  browser `User-Agent` header per request — verified live: Yahoo returns 429 to
  missing or non-browser User-Agents (e.g. `OpenQuant.NET/0.1.0`) on crumb/options
  endpoints and 200 to a browser UA. Non-success crumb and options responses throw
  `OptionsRequestException` (an `HttpRequestException` subclass) so status and
  `Retry-After` are preserved (`.NET 11` `HttpRequestException` has no `Response`
  property). The `OptionScope` is applied as an in-memory filter on the single
  response; DTE uses the injectable clock (internal, default `DateTime.UtcNow`)
  and shared `ExpiryDays`. Results are sorted with `OptionQuoteComparer`.

New (2026-12-22 plan):

- `YahooFinanceProvider` implements `ICanonicalMarketDataProvider`. The
  `CanonicalInstrument` overloads translate via the injected `ISymbolTranslator`
  (default `DefaultSymbolTranslator.Instance`) to a Yahoo ticker, then delegate to
  the existing string-based path.

### Interactive Brokers (`src/OpenQuant.NET/Providers/InteractiveBrokers/`)

Three layers, all in `OpenQuant.Providers.InteractiveBrokers`:

1. **`InteractiveBrokersClient` / `IInteractiveBrokersClient`** — the low-level
   client over the `opentws.ibapi` 9.79.1 library (assembly
   `InteractiveBrokers.TwsClient.dll`). One socket per
   instance. Every method takes `IbConnectionInfo` as its first parameter; the
   client connects on demand (`EnsureConnectedAsync`) and is disposable. Method
   pattern: `ThrowIfDisposed` → `EnsureConnectedAsync` → `NextRequestId()` →
   `_wrapper.RequestXxxAsync(reqId)` → `Send(() => _socket.reqXxx(...))` → await.
2. **`EWrapperImpl`** — `internal sealed class : DefaultEWrapper`. Pure
   callback-to-task state machine (no I/O). Each request creates a
   `TaskCompletionSource` (per-request state class) completed by the
   corresponding "end" callback; `AbandonXxxRequest(reqId)` and
   `FailAllPending(Exception)` handle failure paths.
3. **`InteractiveBrokersProvider`** — `sealed class : IPortfolioProvider,
   IOptionsProvider, IDisposable`. Two ctors: `(IInteractiveBrokersClient
   client)` (legacy — no ownership, `GetOptionPricesAsync` throws
   `InvalidOperationException`) and `(IbConnectionInfo, RetryOptions? = null)`
   (creates and owns its own `InteractiveBrokersClient`, disposes it).
   Delegates to the client, passing `IbConnectionInfo` per call. An
   `internal` test ctor injects a concrete client into the owning path.

New (2026-12-27 plan):

- `IInteractiveBrokersClient` / `InteractiveBrokersClient` gain
  `GetOptionPricesAsync(IbConnectionInfo, string symbol, OptionScope?, CancellationToken)`.
  Live-verified flow (2026-12-31, against real TWS):
  1. Resolve the underlying stock's real `ConId` via `reqContractDetails` (TWS
     rejects `reqSecDefOptParams` with `conId = 0` using error `321`); TWS error
     `200` here → empty result without retry. Send `reqSecDefOptParams` with that
     `ConId` (error `200` → empty result, no retry).
  2. Enumerate `reqContractDetails` **per expiry** using `OptionParameter.expirations`
     (TWS silently ignores partial OPT `reqContractDetails` with an empty expiry).
     Candidate expiries are pre-filtered by the scope's DTE window before any
     request; `SMART` parameters are preferred when present to avoid enumerating
     identical US contracts on 20+ exchanges. Partial option contracts carry
     `TradingClass`, `Multiplier`, and `LastTradeDateOrContractMonth`, with
     `Currency` left as wildcard for non-USD support. Requests are serialized and
     paced (`ContractDetailsMinInterval`, default **1100 ms** between start times)
     to avoid TWS's ~60 s silent-drop pacing penalty. Contracts are deduplicated
     by `ConId`.
  3. Apply scope in memory (inclusive DTE via shared `ExpiryDays`, inclusive strike
     range, side; `Right` flags with neither Calls nor Puts short-circuit to empty
     before any connection). Skip unparseable expiries and rights other than C/P.
  4. Bounded `reqMktData` snapshot fan-out (`snapshot = true`, internal
     `MaxConcurrentSnapshots` default 8). Optional public
     `OptionSnapshotMarketDataType` (`int?`, default `null` = TWS default) sends
     `reqMarketDataType` before snapshots (set `4` = delayed-frozen on accounts
     without live options subscriptions). Snapshot ticks accept both live
     (`BID`/`ASK`/`LAST`) and delayed (`DELAYED_BID`/`DELAYED_ASK`/`DELAYED_LAST`)
     fields and ignore `-1`/non-finite sentinel prices. Completed by all three
     fields, `tickSnapshotEnd`, or the snapshot timeout (default 5000 ms).
     `354`, `10091`, `10167` are informational so delayed ticks are not dropped.
     Scoping happens before market-data requests so out-of-scope contracts never
     cost a snapshot. Contracts whose bid, ask, and last are all `null` are omitted.
     Results are sorted with `OptionQuoteComparer` and deduplicated. The whole
     sequence runs under the shared retry helper (`ErrorCode` `200`/`321` are
     non-transient). `InteractiveBrokersClient` is unsealed with `internal virtual`
     request primitives as the unit-test seam (fakes bypass pacing).
     **Connection handshake note:** the client's background `RunReader` loop uses its
     own `EReaderMonitorSignal` (`_runSignal`), separate from the signal owned by
     `EClientSocket` for sync `eConnect`'s internal handshake loop — sharing one
     `EReaderMonitorSignal` (single boolean flag, `Monitor.Wait`/`PulseAll`) causes
     signal stealing and a permanent `eConnect` deadlock against live TWS.
- `EWrapperImpl` gains the matching request/callback pairs following the existing
  `RequestXxxAsync` / `AbandonXxxRequest` / `FailAllPending` pattern, against the
  actual `opentws.ibapi` `DefaultEWrapper` surface (reflection-verified):
  - option-parameter: `securityDefinitionOptionParameter(int, string, int,
    string, string, HashSet<string>, HashSet<double>)` (the old overload — this
    package has no `(long, …, bool end)` variant) completed deterministically by
    `securityDefinitionOptionParameterEnd(int)`, with the empty-collections
    callback kept as a fallback;
  - contract-details: `contractDetails(int, ContractDetails)` completed
    deterministically by `contractDetailsEnd(int)` (which cancels the grace
    timer), with a 10 s silence grace (`ContractDetailsGraceMs`, reset per
    callback) kept as a fallback — TWS streams ~100 contracts over 4–5 s so a
    1.5 s timer truncated active streams on live TWS; TWS `error` code `200` ("No security definition has been found")
    fails the request with `IbApiErrorException` (an `InvalidOperationException`
    subclass carrying `ErrorCode`). `2104` ("Market data farm connection is OK")
    is an informational notice and is ignored;
  - snapshot-market-data: `tickPrice(int, int, double, TickAttrib)` (live
    `BID`/`ASK`/`LAST` and delayed `DELAYED_BID`/`DELAYED_ASK`/`DELAYED_LAST`;
    `-1` sentinel prices ignored) completed when all three fields arrive, by
    `tickSnapshotEnd(int)` (this package has no `mktDataEnd`), or after the 5000 ms
    wait timeout (configurable via `SnapshotMarketDataTimeoutDurationMs`); timers
    are cancelled on completion.
- `InteractiveBrokersProvider` implements `IOptionsProvider` and gains a
  backward-compatible ctor overload `(IbConnectionInfo, RetryOptions? = null)`
  that creates and owns its own `InteractiveBrokersClient`. The existing
  `(IInteractiveBrokersClient)` ctor is preserved; calling
  `GetOptionPricesAsync` on a provider built with it throws a documented
  `InvalidOperationException` (the shared interface has no connection parameter).

New (2026-12-22 plan):

- `InteractiveBrokersClient` gains `ResolveContractAsync` implementing the separate
  `IIbContractResolver` interface (`IInteractiveBrokersClient` is intentionally unchanged so
  existing fakes/implementers keep compiling): `reqContractDetails` → `FindUniqueMatch` (exact symbol > requested exchange > `SMART` > other exact-symbol matches, deduped by `ConId`; multiple distinct `ConId`s in the selected tier throw `SymbolTranslationException`; no non-matching symbol substitution) → `reqMatchingSymbols` fallback. `EWrapperImpl` gains the
  matching request/callback pairs and abandon/cancel cleanup. `TwsHistoricalDataProvider`
  implements `ICanonicalMarketDataProvider` and optionally consumes the resolver
  (4th ctor parameter `IIbContractResolver? contractResolver`). Resolved contracts preserve
  derivative terms (strike, right, expiry/contract month, multiplier) and `IncludeExpired`;
  `ResolveContractAsync` validates `candidate` and its symbol/secType/currency up front.

## Cross-cutting concerns

### Retry with backoff *(new, 2026-12-27 plan)*

No retry logic exists in `src` today. A shared internal helper
(`src/OpenQuant.NET/Infrastructure/`) retries a delegate with exponential backoff
(`BaseDelay * Multiplier^attempt`, capped by `MaxDelay`), honours a
`Retry-After` hint when the call site supplies one (Yahoo only — IB failures are
API errors, not HTTP headers), and stops after a configurable `MaxRetries`.
Policy is configured per provider via a `RetryOptions` record supplied
through constructor parameters (Yahoo: optional parameter on the existing ctor;
IB: optional parameter on the new ctor overload).

### DTE semantics *(new, 2026-12-27 plan)*

Both providers compute days-to-expiry with the shared internal
`ExpiryDays.DaysToExpiry(expiry, now)` (`src/OpenQuant.NET/Infrastructure/`):
the calendar-day difference between the current date and the expiry date
(0 = expires today; negative = already expired; time-of-day ignored). The
`OptionScope` DTE bounds are inclusive.

### Error handling

- Providers throw for invalid input (e.g. null/empty symbol) and for terminal
  failures; transient failures are retried per the policy above.
- IB API errors surface through the `error` callback and are translated into
  exceptions by `EWrapperImpl` / the client.
- `IbApiErrorException` (internal `InvalidOperationException` subclass) carries
  the TWS `ErrorCode`; error `200` is non-transient (never retried).
- A missing option tick (IB) or missing JSON field (Yahoo) is represented as
  `null` in `OptionQuote`, not an exception.
- Symbol translation failures throw `SymbolTranslationException` (derived from `Exception`)
  carrying the offending symbol in `Symbol` and context about the canonical symbol and the
  provider target.

### Performance

The 2026-12-27 plan sets a budget of **API latency + ≤ 50 ms library
orchestration overhead** for `GetOptionPricesAsync`. The budget covers in-process
work only (filtering, mapping, retry bookkeeping), not network round-trips.
IB scoping reduces the dominant latency cost (fewer `reqMktData` snapshot
calls); Yahoo pays one request regardless and filters in memory. Measured
(2026-12-30, `OptionRetrievalBudgetTests`, warm-up + min of 5 runs, ~1000
quotes, mocked I/O): Yahoo 4.25 ms, IB 1.55 ms — well within budget;
re-verified after the council ordering fix.

## Testing strategy

- **Unit tests** (`tests/OpenQuant.NET.Tests/Providers/...`): xUnit 2.9.2.
  - Yahoo: `YahooFinanceProviderTests` — mocked `HttpClient`, JSON constants.
  - IB: `InteractiveBrokersClientTests`, `EWrapperImplTests` (internal access via
    `InternalsVisibleTo`), `InteractiveBrokersProviderTests` — mocked
    `IInteractiveBrokersClient` / direct wrapper invocation.
  - New option feature: `OptionModelsTests`, `OptionQuoteComparerTests`,
    `RetryTests`, `ExpiryDaysTests`, `YahooOptionDtoTests`, and
    `OptionRetrievalBudgetTests` (50 ms budget, ~1000 quotes, mocked I/O);
    opt-in integration tests `IbOptionsIntegrationTests` and
    `YahooOptionsIntegrationTests`.
  - New canonical symbol feature: `CanonicalSymbolTests` and
    `CanonicalInstrumentTests` (model validation), `DefaultSymbolTranslatorTests` (offline, deterministic; all asset classes and
    edge cases, including `.Symbol` ticker extraction), plus legacy string-overload coverage in the provider test suites
    and `EWrapperImplTests` / `InteractiveBrokersClientTests` for the
    `ResolveContractAsync` state machine.
- **Opt-in integration tests**:
  - IB live tests (`Integration/IbIntegration*`) run only when
    `interactive-brokers.local.json` exists in the test output folder with
    `"enabled": true`; a shared `IbIntegrationFixture` owns one connection per
    collection.
  - Yahoo live tests (`Integration/YahooFinanceProviderIntegrationTests`) hit
    the real endpoint via a shared `YahooFinanceFixture`.
  - Cross-provider parity: `CanonicalSymbolCrossProviderIntegrationTests`
    (opt-in) compares canonical lookups across Yahoo and IB for the same
    instrument.
- New features must ship with both unit and integration tests, all passing.

## Change history

- **2026-12-22** — Canonical symbol layer: two-type model (`CanonicalSymbol` for ticker/listing identity, `CanonicalInstrument` composing a symbol with asset class and contract terms), `DefaultSymbolTranslator` (offline Yahoo/IB translation),
  `ICanonicalMarketDataProvider` with `CanonicalInstrument` overloads on both providers,
  authoritative IB conId resolution (`IIbContractResolver` /
  `InteractiveBrokersClient.ResolveContractAsync`), and `SymbolTranslationException`.
  See `docs/plans/2026-12-22-canonical-symbol-translator/`.
- **2026-12-27** — Baseline created; records the planned option-premium
  retrieval feature (`IOptionsProvider`, `OptionQuote`/`OptionScope`/
  `OptionRight(s)`, shared retry helper, IB provider ctor overload). See
  `docs/plans/2026-12-27-retrieve-option-premium-prices/`.
- **2026-12-30** — Task 6: extended `EWrapperImpl` with three new request/callback
  pairs against the actual `opentws.ibapi` 9.79.1 `DefaultEWrapper` surface
  (reflection-verified; the original plan assumed the official `IBApi` package
  and was corrected): `RequestOptionParametersAsync`/
  `securityDefinitionOptionParameter` (old overload) +
  `securityDefinitionOptionParameterEnd`, `RequestContractDetailsAsync`/
  `contractDetails` + `contractDetailsEnd` (deterministic completion; the
  1500 ms silence grace and `error` 2104 → empty-list remain as fallbacks),
  `RequestSnapshotMktDataAsync`/`tickPrice` (BID/ASK/LAST) +
  `tickSnapshotEnd` (no `mktDataEnd` in this package). Added `OptionParameter`
  and `OptionSnapshot` internal records, grace/timeout configurable
  properties, and comprehensive tests (89 EWrapperImpl tests, all passing).
- **2026-12-31** — Council review fixes: DTE standardized to the shared
  `ExpiryDays` helper (calendar-day difference; IB previously used
  `Math.Ceiling((expiry - now).TotalDays)`); shared `OptionQuoteComparer`
  added and both providers now sort results (IB previously returned insertion
  order, violating the documented contract); the IB scope filter now always
  skips unparseable expiries and unknown/null rights (no sentinel quotes,
  null-safe right check); three vacuous `Assert.True(true)` tests replaced
  with real assertions; README updated with the option feature. See
  `docs/reviews/code.md` (gitignored local report).
- **2026-12-31** — Personal-review fix batch: (1) root-caused the long-standing
  live Yahoo options 429s — they were caused by missing/non-browser `User-Agent`
  on cookie/crumb/options requests (proven by controlled curl tests), fixed with a
  per-request browser UA, and fixed a real DTO schema mismatch (`options[]`
  `expirationDate` is Unix seconds integer; per-contract expiry field is
  `"expiration"`); crumb non-2xx now throws `OptionsRequestException` (status +
  `Retry-After` honoured) with single 401 cookie refresh. Live Yahoo integration
  tests now pass. (2) Removed wrong IB `error` 2104 special case (2104 is an
  informational farm notice); `IbApiErrorException` now carries TWS `ErrorCode`,
  and error `200` returns an empty list on `reqSecDefOptParams` without retry and
  skips parameters on `reqContractDetails`. (3) IB partial contract no longer
  hardcodes `Currency = "USD"` (wildcard). (4) Excluded empty-collections sentinel
  from `OptionParameter` results. (5) Overflow-safe retry delay computation.
  Full suite verified: 435 passed / 0 failed / 20 skipped (opt-in IB).
- **2026-12-31 (live TWS soak)** — Enabled opt-in IB integration tests against a
  running TWS and found/fixed live-only issues: (1) `eConnect` handshake deadlock
  caused by `RunReader` sharing `EClientSocket`'s single-flag `EReaderMonitorSignal`
  → separated `_runSignal`; (2) `reqSecDefOptParams` requires real underlying
  `ConId` (0 → error 321); (3) TWS silently ignores empty-expiry OPT
  `reqContractDetails` and soft-penalises bursts for ~60 s → per-expiry
  enumeration (SMART preferred, DTE pre-filtered) paced at ≥1100 ms start-to-start;
  (4) 1.5 s grace truncated 4–5 s multi-batch streams → default grace 10 s;
  (5) delayed snapshots deliver `DELAYED_*` fields `66`/`67`/`68` after ~3.7–4.8 s
  and emit `-1` sentinels; `354`/`10091` informational; added public
  `OptionSnapshotMarketDataType` on client and provider; (6) early exit on
  `OptionRights.None`; (7) fixture `Provider` `ClientId` moved from `+1` to `+5`
  to avoid collision with reconnect test's `+1`. Expanded `IbOptionsIntegrationTests`
  to 12 live tests (scope bands, exact expiry, inclusive strike, Calls/Puts/None,
  impossible DTE, unknown symbol error 200, `IInteractiveBrokersClient`, owning
  provider disposal, cancellation, legacy ctor). Full live suite (unit + all IB
  live integration + all live Yahoo integration): **467 passed, 0 failed, 0 skipped**.
