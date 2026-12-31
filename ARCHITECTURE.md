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
| `IMarketDataProvider` | `YahooFinanceProvider` | Historical candles, latest candle. |
| `IPortfolioProvider` | `InteractiveBrokersProvider` | Account summary, holdings, open orders, trades, margin. |
| `IOptionsProvider` *(new, 2026-12-27 plan)* | `YahooFinanceProvider`, `InteractiveBrokersProvider` | One-shot option premium snapshot: `Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(string symbol, OptionScope? scope = null, CancellationToken ct = default)`. |

Providers are the unit of configuration and connection. A provider may implement
multiple interfaces (e.g. `YahooFinanceProvider` implements both
`IMarketDataProvider` and `IOptionsProvider`).

### Models (namespace `OpenQuant.Models`, folder `src/OpenQuant.NET/Models/`)

Existing: `Instrument`, `Candle`, `EnrichedCandle`, `AccountSummary`, `OpenOrder`,
`PortfolioHolding`, `Trade`, `ExecutionFill`, `MarginInfo`, `IbConnectionInfo`.

New (2026-12-27 plan):

- `OptionQuote` — flat public record: `Symbol`, `ContractId` (provider-specific:
  Yahoo `contractSymbol`, IB `conId`), `Strike`, `Expiry`, `Right`
  (`OptionRight`), `Bid`/`Ask`/`Last` (`double?`; a missing tick is `null`, never a
  fabricated zero). Contracts where all three prices are null are omitted from results.
- `OptionRight` — `Call` / `Put`.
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

## Provider architecture

### Yahoo Finance (`src/OpenQuant.NET/Providers/YahooFinance/`)

- `YahooFinanceProvider` — `sealed class`, ctor `(HttpClient, Uri? baseUri = null, RetryOptions? retryOptions = null)`.
  Owns its `HttpClient`; all requests go through it. Implements both `IMarketDataProvider` and `IOptionsProvider`.
  Options endpoints are addressed at the Yahoo host derived from the configured base URI.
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
  Flow: `reqSecDefOptParams` (trading rules) → `reqContractDetails` with a partial
  option contract (empty expiry, currency left as wildcard for non-USD support)
  per parameter, sequentially, to enumerate all
  option contracts → apply the scope (DTE window, strike range, side) → per
  in-scope contract a `reqMktData` snapshot (snapshot flag `true`, bounded
  parallelism via an internal `MaxConcurrentSnapshots` property, default 8) →
  wait for `tickPrice` (BID/ASK/LAST), completed by `tickSnapshotEnd`.
  Scoping happens *before* market-data requests so out-of-scope contracts never
  cost a snapshot call. The scope filter always skips contracts whose expiry
  cannot be parsed or whose right is neither "C" nor "P" (regardless of scope —
  no sentinel quotes). Results are sorted with the shared `OptionQuoteComparer`
  (expiry → strike → right) before return. The whole sequence runs under the
  shared retry helper;
  a single failed snapshot skips that contract (console log) instead of failing
  the call. TWS error `200` on `reqSecDefOptParams` returns an empty result without
  retry; error `200` on a parameter's `reqContractDetails` skips that parameter
  without error logging. `InteractiveBrokersClient` is unsealed with `internal virtual`
  request primitives (`EnsureConnectedAsync`, `RequestOptionParametersAsync`,
  `RequestOptionContractDetailsAsync`, `RequestOptionSnapshotAsync`) as the
  unit-test seam — the `EClientSocket` request methods are non-virtual on
  `EClient`, so a fake socket is impossible.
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
    timer), with the 1500 ms silence grace (reset per callback) kept as a
    fallback; TWS `error` code `200` ("No security definition has been found")
    fails the request with `IbApiErrorException` (an `InvalidOperationException`
    subclass carrying `ErrorCode`). `2104` ("Market data farm connection is OK")
    is an informational notice and is ignored;
  - snapshot-market-data: `tickPrice(int, int, double, TickAttrib)` (BID/ASK/
    LAST) completed when all three fields arrive, by `tickSnapshotEnd(int)`
    (this package has no `mktDataEnd`), or after the 5000 ms wait timeout.
- `InteractiveBrokersProvider` implements `IOptionsProvider` and gains a
  backward-compatible ctor overload `(IbConnectionInfo, RetryOptions? = null)`
  that creates and owns its own `InteractiveBrokersClient`. The existing
  `(IInteractiveBrokersClient)` ctor is preserved; calling
  `GetOptionPricesAsync` on a provider built with it throws a documented
  `InvalidOperationException` (the shared interface has no connection parameter).

## Cross-cutting concerns

### Retry with backoff *(new, 2026-12-27 plan)*

No retry logic exists in `src` today. A shared internal helper
(`src/OpenQuant.NET/Infrastructure/`) retries a delegate with exponential backoff
(`BaseDelay * Multiplier^attempt`, capped by `MaxDelay`), honours a
`Retry-After` hint when the call site supplies one (Yahoo only — IB failures are
API errors, not HTTP headers), and stops after a configurable `MaxRetries`.
Policy is configured per provider via an internal `RetryOptions` record supplied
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
- **Opt-in integration tests**:
  - IB live tests (`Integration/IbIntegration*`) run only when
    `interactive-brokers.local.json` exists in the test output folder with
    `"enabled": true`; a shared `IbIntegrationFixture` owns one connection per
    collection.
  - Yahoo live tests (`Integration/YahooFinanceProviderIntegrationTests`) hit
    the real endpoint via a shared `YahooFinanceFixture`.
- New features must ship with both unit and integration tests, all passing.

## Change history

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
