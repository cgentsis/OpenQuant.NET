# Plan: Retrieve Option Premium Prices

## Summary

Add one-shot retrieval of current option premium prices (bid/ask/last) per
available strike for a symbol, scoped by strike range, days-to-expiry (DTE)
window, and side, in both the Interactive Brokers and Yahoo Finance clients.
The feature introduces a new public `IOptionsProvider` interface implemented by
both providers, flat `OptionQuote` results, a shared internal retry-with-backoff
helper, and an `InteractiveBrokersProvider` constructor overload that owns its
own connection. Retrieval is a snapshot: no streaming, no persistence, no
analytics. Performance target: API latency + ≤ 50 ms library orchestration
overhead.

## Inputs

- **Solution artifact:** `docs/ideas/2026-12-27-retrieve-option-premium-prices.md`
  (chosen approach, alternatives, trade-offs, risks, assumptions A1–A9, decision
  log).
- **Architecture baseline:** root `ARCHITECTURE.md` (created with this plan).
- **Confirmed plan shape** (user-approved): 4 milestones, 10 tasks, Yahoo and IB
  tracks parallel after M1.
- **Confirmed design decision** (user-approved during planning): the IB provider
  gets a new ctor overload `InteractiveBrokersProvider(IbConnectionInfo,
  RetryOptions? = null)` that creates and owns its own client; `GetOptionPricesAsync`
  on the legacy `(IInteractiveBrokersClient)` ctor throws a documented
  `InvalidOperationException`.

## Milestones

| Milestone | Scope | Tasks |
| --- | --- | --- |
| **M1 — Public contract & shared infra** | Models, `IOptionsProvider`, retry helper | 1, 2 |
| **M2 — Yahoo Finance** | v7 DTOs, provider implementation, integration test | 3, 4, 5 |
| **M3 — Interactive Brokers** | `EWrapperImpl` callbacks, client method, provider implementation, integration test | 6, 7, 8, 9 |
| **M4 — Hardening** | Full build + test run, 50 ms budget verification | 10 |

M2 and M3 are independent of each other and may run in parallel once M1 is
complete.

## Tasks

| # | Task | Size | Milestone | Depends on |
| --- | --- | --- | --- | --- |
| 1 | [Option models and `IOptionsProvider`](01-option-models-and-provider-interface.md) | S | M1 | — |
| 2 | [Retry-with-backoff helper](02-retry-helper.md) | M | M1 | — |
| 3 | [Yahoo v7 option-chain DTOs](03-yahoo-v7-dtos.md) | S | M2 | 1 |
| 4 | [Yahoo provider `IOptionsProvider` implementation](04-yahoo-provider-implementation.md) | M | M2 | 1, 2, 3 |
| 5 | [Yahoo integration tests](05-yahoo-integration-tests.md) | S | M2 | 4 |
| 6 | [IB `EWrapperImpl` option callbacks](06-ib-ewrapper-callbacks.md) | M | M3 | 1 |
| 7 | [IB client `GetOptionPricesAsync`](07-ib-client-get-option-prices.md) | M | M3 | 1, 2, 6 |
| 8 | [IB provider ctor overload + `IOptionsProvider`](08-ib-provider-options-implementation.md) | M | M3 | 1, 7 |
| 9 | [IB integration tests](09-ib-integration-tests.md) | S | M3 | 8 |
| 10 | [Hardening: build, tests, 50 ms budget](10-hardening-and-budget-verification.md) | S | M4 | 5, 9 |

## Dependency order

```
M1:  1 ─┬──────────────┐
        │              │
        2 ─────────────┤
                       │
M2:  3 → 4 → 5         │        M3:  6 → 7 → 8 → 9
                       │
M4:  10 (after 5 and 9)┘
```

- Task 1 is the foundation: every other task consumes `OptionQuote`,
  `OptionScope`, `OptionRight(s)`, and `IOptionsProvider`.
- Task 2 is independent of Task 1 but both are prerequisites for the provider
  implementations (4, 7).
- Tasks 3–5 (Yahoo) and 6–9 (IB) are parallel tracks with no cross-dependencies.
- Task 10 is the final gate and depends on both provider tracks being complete.

## Decision log

| # | Decision | Rationale |
| --- | --- | --- |
| D1 | New unified `IOptionsProvider` (one method) implemented by both providers | Confirmed solution approach A; single call-site abstraction, minimal surface. |
| D2 | Flat `IReadOnlyList<OptionQuote>` result; each quote carries its own `Expiry` | Confirmed; avoids a nested DTO callers rarely need. |
| D3 | Expiry scoping is a DTE window only (`MinExpiryDays`/`MaxExpiryDays`, inclusive); specific expiry via `MinExpiryDays == MaxExpiryDays`; null window = all expiries | User-confirmed ("Drop specific Expiry date"); single expiry mechanism, no precedence rule. |
| D4 | `OptionScope` record (not flat optional parameters) | Five scoping values as parameters would be unwieldy; record is extensible. |
| D5 | Scoping is a filter, not pagination | Neither underlying API supports pagination (assumption A8). |
| D6 | IB applies scope *before* `reqMktData`; Yahoo filters its single response in memory | Scope reduces IB's dominant latency cost (fewer snapshot calls); Yahoo pays one request regardless. |
| D7 | Shared internal generic retry helper; `Retry-After` honoured when the call site supplies it (Yahoo only); policy via internal `RetryOptions` record | Confirmed solution; no retry logic exists in `src` today. |
| D8 | IB provider: new ctor overload `(IbConnectionInfo, RetryOptions? = null)` creates and owns its own client; legacy ctor preserved; `GetOptionPricesAsync` on the legacy ctor throws documented `InvalidOperationException` | **User-confirmed during planning.** The shared interface has no connection parameter, so the connection must live on the provider; the overload keeps existing callers working. |
| D9 | `OptionQuote.Bid/Ask/Last` are `double?`; a missing tick is `null`, never a fabricated zero | Confirmed solution; IB snapshots may not return a tick for illiquid strikes. |
| D10 | Injectable clock (internal, default `DateTime.UtcNow`) for DTE computation in both providers | Makes DTE filtering deterministic in unit tests (assumption A9). |
| D11 | `ARCHITECTURE.md` created at repo root as a baseline (it did not exist) | The planning skill requires an architecture baseline to plan against; user confirmed "write artifacts". |
| D12 | IB contract enumeration uses `reqSecDefOptParams` then `reqContractDetails` with partial option contracts (originally empty expiry; refined by D16 to per-expiry with real underlying `ConId`) | TWS `reqContractDetails` supplies `ConId` for each option contract (required because quotes carry `conId`); empty-expiry partial OPT queries turned out to be ignored by live TWS. |
| D13 | Council review (2026-12-31): DTE standardized to the shared internal `ExpiryDays.DaysToExpiry` (calendar-day difference, 0 = expires today); results sorted by the shared `OptionQuoteComparer` (expiry → strike → right, Call before Put) in both providers; the IB filter always skips unparseable expiries and unknown/null rights (no sentinel quotes) | The review council found IB returned unsorted results (violating the documented contract) and the two providers used different DTE formulas (IB `Math.Ceiling((expiry - now).TotalDays)` vs Yahoo `(expiry.Date - now.Date).Days`) that select different contract sets for the same scope. See `docs/reviews/code.md` (gitignored). |
| D14 | PR #42 review fixes: all-null quotes (bid/ask/last all null) omitted in both providers (amends D9; partial-null quotes still included); EWrapperImpl timers and callbacks share `_lock` and return snapshot copies instead of live list views; cookie response disposed; `ContractDetailsGraceDurationMs` honoured per request; skipped contract-details failures logged; `RetryOptions` validated with `ArgumentOutOfRangeException` | Review findings on PR #42: data race on live Details list, leaked cookie response, dead grace-duration seam, silent partial failures, missing RetryOptions validation |
| D15 | Personal-review fixes (2026-12-31): browser User-Agent on Yahoo cookie/crumb/options requests; crumb errors wrapped in `OptionsRequestException` (401 cookie refresh once, `Retry-After` honoured); Yahoo DTOs aligned to live schema (entry `expirationDate` Unix int, contract `expiration` Unix int, `LastTradeDate` last resort); IB 2104 special case removed, error `200` handled via `IbApiErrorException` (empty list on parameters without retry, skip on details); IB `Currency` wildcard; option-param sentinel excluded; `Retry` delay overflow clamp | Verified live Yahoo 429s were a client User-Agent bug (not environmental), and live Yahoo DTOs had been guessed as ISO strings instead of the real numeric schema. Fixed all; full suite now 435 passed / 0 failed / 20 skipped including live Yahoo options tests. |
| D16 | Live-TWS soak fixes (2026-12-31): separate `_runSignal` for `RunReader` from `EClientSocket` handshake signal (fixes permanent `eConnect` deadlock); resolve real underlying `ConId` via STK `reqContractDetails` before `reqSecDefOptParams` (TWS rejects `conId=0` with error 321); enumerate `reqContractDetails` per expiry from `param.expirations` pre-filtered by DTE (SMART parameter preferred, partial contracts with `TradingClass`+`Multiplier` and currency wildcard), serialized and paced ≥1100 ms start-to-start (`ContractDetailsMinInterval`) to avoid TWS's ~60 s silent-drop pacing penalty; contract-details silence grace default 10 s (fallback only — TWS streams take 4–5 s); `OptionSnapshotMarketDataType` public setting on client and provider; delayed ticks `66`/`67`/`68` mapped, `-1` sentinels ignored, `354`/`10091` informational; early return on `OptionRights.None`; fixture `Provider` `ClientId` uses `+5` (not `+1` which collides with reconnect test) | Live TWS integration runs exposed handshake signal contention, TWS ignoring empty-expiry OPT detail queries, TWS contract-details pacing penalties, premature 1.5 s grace truncation, and delayed tick fields/sentinels. Full live suite (unit + all IB live integration + all live Yahoo integration): **467 passed, 0 failed, 0 skipped** (`IbOptionsIntegrationTests` expanded to 12 tests). |

## Risks and assumptions

### Assumptions (from the solution artifact)

- **A1.** IB connection info is supplied via the new ctor overload; the existing
  ctor is preserved.
- **A2.** One shared retry helper serves both providers; `Retry-After` handling is
  Yahoo-only.
- **A3.** The result carries bid/ask/last plus a provider-specific contract id;
  volume and open interest are out of scope.
- **A4.** A single method with an optional `OptionScope` covers all retrieval
  shapes; null scope returns everything.
- **A5.** Retry configuration is provided via a constructor options record.
- **A6.** The 50 ms budget is library orchestration overhead only.
- **A7.** `opentws.ibapi` 9.79.1 surface as reflection-verified (assembly
  `InteractiveBrokers.TwsClient.dll`; the plan originally assumed the official
  `IBApi` package and was corrected after Task 6): `TickType` static int
  constants (BID=1, ASK=2, LAST=4); `EClientSocket.BaseType` = `IBApi.EClient`;
  snapshot-only `reqMktData`; `DefaultEWrapper` end callbacks
  `securityDefinitionOptionParameterEnd(int)`, `contractDetailsEnd(int)`,
  `tickSnapshotEnd(int)` (no `mktDataEnd`); option-parameter callback is the
  old overload `securityDefinitionOptionParameter(int, string, int, string,
  string, HashSet<string>, HashSet<double>)`.
- **A8.** Scoping is a filter, not pagination.
- **A9.** DTE is computed at retrieval time, inclusive on both ends, relative to
  the current date; injectable clock for tests. The formula is the shared
  `ExpiryDays.DaysToExpiry`: calendar-day difference between the current date
  and the expiry date (0 = expires today; time-of-day ignored).

### Risks

| Risk | Mitigation | Owning task |
| --- | --- | --- |
| IB option flow is multi-step and callback-driven | Extend `EWrapperImpl` with the existing `RequestXxxAsync`/`AbandonXxxRequest`/`FailAllPending` pattern; snapshot-only mktData keeps the flow bounded; live integration test covers the real sequence | 6, 7, 9 |
| `reqContractDetails` batch completion | Deterministic completion via `contractDetailsEnd(int)` (present in `opentws.ibapi` 9.79.1); the 1500 ms silence grace (reset per callback) remains as a fallback; TWS error `200` skips the parameter (and returns an empty list on `reqSecDefOptParams`); `2104` is informational and ignored; verify against live TWS | 6, 9 |
| Yahoo v7 endpoint requires cookie + crumb auth and can 401 | Verified cookie (`fc.yahoo.com`) + crumb (`v1/test/getcrumb`) flow; refresh on 401; unit tests mock `HttpClient`; integration test hits live endpoint | 4, 5 |
| Transient failures / rate limits on both APIs | Shared retry helper with exponential backoff and configurable max attempts; `Retry-After` honoured (Yahoo) | 2, 4, 7 |
| 50 ms budget missed by orchestration overhead | Flat-list mapping and retry bookkeeping are allocation-light; budget verified by a dedicated measurement test | 10 |
| DTE window depends on the current date | Injectable clock; inclusive window; `MinExpiryDays >= 0` naturally excludes past expiries | 4, 7 |
| IB snapshot may not return a tick for a field | Nullable `OptionQuote` fields; missing tick = `null`; no exception per missing field | 7 |
| Public API surface growth | All additions are additive; existing interfaces/members untouched; new IB ctor is backward-compatible | 1, 8 |

## Performance

| Provider | Payload | Measured overhead (min of 5 runs) | Budget | Status |
| --- | --- | --- | --- | --- |
| Yahoo Finance | ~1000 contracts (canned JSON) | 4.25 ms | < 50 ms | ✅ Pass |
| Interactive Brokers | 1000 contracts (fake client) | 1.55 ms | < 50 ms | ✅ Pass |

Both providers complete orchestration (deserialization, scope filtering, mapping) well within the 50 ms budget. Re-verified after the council ordering fix (D13) — the budget tests still pass.
See `tests/OpenQuant.NET.Tests/Performance/OptionRetrievalBudgetTests.cs`. Post-D15 full suite (2026-12-31): **435 passed, 0 failed, 20 skipped** (including live Yahoo options integration tests). Post-D16 live TWS + Yahoo full suite (2026-12-31, `interactive-brokers.local.json` enabled): **467 passed, 0 failed, 0 skipped** — live IB option tests take seconds per test purely due to TWS round-trips (`reqContractDetails` pacing and snapshot market-data windows), while in-process library orchestration remains well under 50 ms.

## Open questions

None. All design questions were resolved during solution brainstorming and the
plan-shape confirmation; the one planning-time unknown (IB provider connection
ownership) was resolved by user decision D8.
