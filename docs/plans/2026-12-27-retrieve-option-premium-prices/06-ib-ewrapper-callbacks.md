# Task 6: IB `EWrapperImpl` option callbacks

- **Milestone:** M3 — Interactive Brokers
- **Size:** M
- **Dependencies:** Task 1
- **Status:** ✅ Complete (2026-12-30) — implemented by coder subagent; orchestrator corrected the API-surface deviations and re-verified: `dotnet build OpenQuant.NET.slnx` clean (0 warnings, 0 errors); full suite 373 total = 356 passed / 3 failed (pre-existing Yahoo live-integration HTTP 429, environmental) / 14 skipped (opt-in IB integration); unit-only suite (`Category!=Integration`) 352 passed / 0 failed. Files: `EWrapperImpl.cs` (three new request/callback pairs), `OptionParameter.cs`, `OptionSnapshot.cs`, `tests/.../EWrapperImplTests.cs` (35 new tests, incl. 5 for the End-callback paths). Deviations corrected by orchestrator (see "API surface correction" below): the original spec assumed the official `IBApi` 9.79.1 surface; the project references `opentws.ibapi` 9.79.1 (DLL `InteractiveBrokers.TwsClient.dll`), whose `DefaultEWrapper` surface differs — the subagent used the correct old option-parameter overload and `tickSnapshotEnd` but missed the two deterministic `End` callbacks that DO exist in this package; the orchestrator added `securityDefinitionOptionParameterEnd(int)` and `contractDetailsEnd(int)` overrides (both keep the original heuristic paths as fallbacks) plus tests for both End-callback paths.

> **Live TWS verification update (2026-12-31, decision D16):** `RequestContractDetailsAsync` default silence grace `ContractDetailsGraceMs` raised from 1500 ms to **10 s** (fallback only — live TWS streams ~100 contracts over 4–5 s and a 1.5 s timer truncated streams early); `IbApiErrorException` (internal `InvalidOperationException` subclass with `ErrorCode`) replaces plain `InvalidOperationException` on TWS errors; `tickPrice` maps delayed fields `DELAYED_BID`/`DELAYED_ASK`/`DELAYED_LAST` (`66`/`67`/`68`) in addition to `1`/`2`/`4`, ignores `< 0`/non-finite sentinel prices, and cancels timers on completion (as does `tickSnapshotEnd`); `354` and `10091` (market-data subscription notices where delayed data still arrives) are informational alongside `10167`; option-parameter completions return snapshot arrays and exclude the empty-collections sentinel.

## Goal

Extend the internal `EWrapperImpl` callback-to-task state machine with the three
request/callback pairs needed for option chain retrieval, following the
existing `RequestXxxAsync` / `AbandonXxxRequest` / `FailAllPending` pattern
(exactly like `RequestAccountSummaryAsync`, `RequestHistoricalDataAsync`, etc.).
No socket I/O in this task — `EWrapperImpl` performs no I/O; the client method
that drives these pairs is Task 7.

## API surface correction (applied 2026-12-30)

The original acceptance criteria assumed the official `IBApi` 9.79.1 package
surface. The project actually references **`opentws.ibapi` 9.79.1** (assembly
`InteractiveBrokers.TwsClient.dll`), whose `DefaultEWrapper` surface was
reflection-verified and differs:

- `securityDefinitionOptionParameter(int conId, string exchange,
  int underlyingConId, string tradingClass, string multiplier,
  HashSet<string> expirations, HashSet<double> strikes)` — the **old**
  overload; there is **no** `(long, …, bool end)` overload in this package.
- `securityDefinitionOptionParameterEnd(int reqId)` — **does exist** (the
  deterministic completion for option parameters).
- `contractDetails(int reqId, ContractDetails)` and
  `contractDetailsEnd(int reqId)` — **both exist** (the original spec's
  premise that "no explicit end callback exists for `contractDetails`" was
  wrong).
- `tickPrice(int tickerId, int field, double price, TickAttrib attribs)` and
  `tickSnapshotEnd(int tickerId)` — the snapshot end callback is
  `tickSnapshotEnd`; there is **no** `mktDataEnd` in this package.

`EClientSocket` request methods (used by Task 7):
`reqSecDefOptParams(int reqId, string symbol, string exchange, string
underlyingSecType, int underlyingConId)`, `reqContractDetails(int reqId,
Contract)`, `reqMktData(int reqId, Contract, string, bool, bool, List)`,
`cancelMktData(int reqId)`.

## Acceptance criteria

1. **Option parameters pair.**
   - `internal Task<IReadOnlyList<OptionParameter>> RequestOptionParametersAsync(int reqId)`
   - Override `securityDefinitionOptionParameter(int conId, string exchange,
     int underlyingConId, string tradingClass, string multiplier,
     HashSet<string> expirations, HashSet<double> strikes)` to append each
     callback to the pending request's collection.
   - **Completion:** complete deterministically when
     `securityDefinitionOptionParameterEnd(int reqId)` arrives (the
     `opentws.ibapi` end callback). Fallback: also complete when a callback
     arrives with both `expirations` and `strikes` empty (the TWS
     empty-collections convention), in case the end callback is not observed.
   - `OptionParameter` is a new `internal sealed record` (in
     `Providers/InteractiveBrokers/`) carrying the callback fields:
     `exchange`, `underlyingConId`, `tradingClass`, `multiplier`,
     `expirations` (`IReadOnlyList<string>`), `strikes`
     (`IReadOnlyList<string>`).
   - `internal void AbandonOptionParametersRequest(int reqId)` removes the
     pending state.
2. **Contract details pair.**
   - `internal Task<IReadOnlyList<ContractDetails>> RequestContractDetailsAsync(int reqId)`
     (IBApi `ContractDetails`).
   - Override `contractDetails(int reqId, ContractDetails contractDetails)` to
     append to the pending request's collection and reset the grace timer.
   - **Completion semantics:** complete deterministically when
     `contractDetailsEnd(int reqId)` arrives (the `opentws.ibapi` end
     callback — it exists; the original spec's premise was wrong); the end
     callback cancels the grace timer. Fallback: complete after a
     configurable silence grace period (default **1500 ms**, reset on each
     callback) with no new `contractDetails` callback for that `reqId`;
     fail the request with `IbApiErrorException` (carrying `ErrorCode`) on
     per-request error codes including **200** ("No security definition has
     been found"). Code **2104** is "Market data farm connection is OK"
     (informational) and is ignored, not treated as empty contract data
     (corrected 2026-12-31; the original spec mislabelled 2104).
   - `internal void AbandonContractDetailsRequest(int reqId)` removes the
     pending state (cancels the grace timer).
3. **Snapshot market data pair.**
   - `internal Task<OptionSnapshot> RequestSnapshotMktDataAsync(int reqId)`
   - `OptionSnapshot` is a new `internal sealed record` with
     `double? Bid`, `double? Ask`, `double? Last` (decision D9: missing tick =
     null).
   - Override `tickPrice(int tickerId, int field, double price, TickAttrib
     attrib)` to record `field == TickType.BID` (1), `TickType.ASK` (2), and
     `TickType.LAST` (4) on the pending snapshot (use the IBApi `TickType`
     constants, not literals — assumption A7).
   - **Completion:** complete when all three fields have been received, when
     `tickSnapshotEnd(tickerId)` arrives (the `opentws.ibapi` end callback —
     there is no `mktDataEnd` in this package), or after a configurable wait
     timeout (default **5000 ms**) — whichever first. Fields not received
     stay `null`. Per-request `error` callbacks fail the request.
   - `internal void AbandonSnapshotMktDataRequest(int reqId)` removes the
     pending state (cancels the timeout).
4. All three pairs are registered/cleaned up consistently with the existing
   state classes (per-request `TaskCompletionSource` holder), and
   `FailAllPending(Exception)` fails them like every other pending request.
5. Grace/timeout durations are `internal const`/configurable fields so tests
   can use short values.

## Files / areas

- Modified: `src/OpenQuant.NET/Providers/InteractiveBrokers/EWrapperImpl.cs`.
- New: `src/OpenQuant.NET/Providers/InteractiveBrokers/OptionParameter.cs`,
  `OptionSnapshot.cs`.
- Extended: `tests/OpenQuant.NET.Tests/Providers/InteractiveBrokers/EWrapperImplTests.cs`
  (new test section for the three pairs).

## Architecture impact

`ARCHITECTURE.md` → "Provider architecture → Interactive Brokers →
EWrapperImpl": the three new request/callback pairs are exactly as documented
(against the `opentws.ibapi` surface). Internal only; no public API change.

## Dependencies and order

M3, after Task 1 (the record types reference `OpenQuant.Models` only if
needed; `OptionParameter`/`OptionSnapshot` are IB-internal). Prerequisite for
Task 7. Runs in parallel with the Yahoo track.

## Verification / tests

`EWrapperImplTests` (direct callback invocation, short grace/timeout values):

- Option parameters:
  - two non-empty callbacks then the empty-collections callback → request
    completes with both parameters (fallback path).
  - one callback then `securityDefinitionOptionParameterEnd` → completes with
    that parameter (deterministic path).
  - `securityDefinitionOptionParameterEnd` with no prior callback → completes
    with an empty list.
  - `AbandonOptionParametersRequest` removes the state without hanging.
- Contract details:
  - one `contractDetails` callback then silence past the grace → completes with
    that contract (fallback path).
  - one `contractDetails` callback then `contractDetailsEnd` → completes
    immediately (well before the grace period, with the grace set far into the
    future) — proves the end callback cancels the grace timer.
  - `contractDetailsEnd` with no prior callback → completes with an empty list.
  - `contractDetailsEnd` after grace completion → silently ignored.
  - `error` 200 → request faulted with `IbApiErrorException` (`ErrorCode == 200`); `error` 2104 (even with positive id) → ignored as informational.
  - other `error` code → request faulted.
  - `AbandonContractDetailsRequest` cancels the grace timer (no completion
    after abandon).
- Snapshot mkt data:
  - BID + ASK + LAST callbacks → completes with all three values.
  - only BID + LAST before timeout → completes with `Ask == null`.
  - `tickSnapshotEnd` before timeout → completes with whatever arrived.
  - per-request `error` → request faulted.
  - `AbandonSnapshotMktDataRequest` cancels the wait.
- `FailAllPending` faults all three pending request types.

- `dotnet build` clean; `dotnet test` — all pass.

## Risks / rollback

- **Risk:** the contract-details silence-grace completion is a heuristic; a
  very large chain could still be streaming when the grace expires.
  *Mitigation:* `contractDetailsEnd` is now the deterministic completion
  (the `opentws.ibapi` package provides it), so the grace is only a fallback
  for the (unexpected) case where the end callback is not observed; the grace
  is per `reqId` and reset on each callback; the default 1500 ms is generous
  for TWS on a LAN; the live integration test (Task 9) verifies completeness
  against real TWS, and the duration is tunable.
- **Risk:** `tickPrice` overloads — IBApi has multiple `tickPrice`
  signatures; the wrong override is a silent no-op. *Mitigation:* override the
  signature matching `DefaultEWrapper.tickPrice(int, int, double, TickAttrib)`
  and verify at compile time that the base class declares it; the unit test
  invoking it proves the override is live.
- **Risk:** the original spec assumed the official `IBApi` 9.79.1 surface,
  which does not match the referenced `opentws.ibapi` 9.79.1 assembly.
  *Mitigation:* the actual surface was reflection-verified against
  `InteractiveBrokers.TwsClient.dll` before implementation; the spec was
  corrected to match (see "API surface correction"); the `End`-callback
  overrides are compile-time-checked against the real base class.
- **Rollback:** revert `EWrapperImpl.cs` and delete the two new record files;
  no other code references the new pairs until Task 7.
