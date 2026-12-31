# Task 9: IB integration tests

- **Milestone:** M3 — Interactive Brokers
- **Size:** S
- **Dependencies:** Task 8
- **Status:** ✅ Complete (2026-12-30) — implemented by coder subagent. Fixture extended with `Provider` property (owning-ctor provider, distinct `ClientId + 1` to avoid TWS error 10160, warmed up and disposed alongside the shared client). New test class `IbOptionsIntegrationTests.cs` with 6 `[IbIntegrationFact]` tests: unscoped, scoped (with historical-candle-derived strike band and fallback), call filter, put filter, impossible DTE window (empty result), and legacy-ctor `InvalidOperationException` (local stub, no live connection). All 6 skipped in the default state (opt-in gate), 373 unit tests still pass, only 3 failures are pre-existing Yahoo live-integration HTTP 429.

> **Live TWS execution (2026-12-31, decision D16):** fixture `Provider` `ClientId` changed from `ClientId + 1` to `ClientId + 5` because live reconnect tests use `ClientId + 1`/`+ 2` and collided with `+1` (`NewClient_AfterDispose_ConnectsAndReturnsSameAccount` failed on `clientId` collision). `IbOptionsIntegrationTests` expanded from 6 to **12 live tests** (scoped strike+DTE with sorting/invariants, exact expiry via `MinExpiryDays == MaxExpiryDays`, inclusive single-strike `MinStrike == MaxStrike`, Calls/Puts/None side filters, impossible DTE, unknown symbol error 200 → empty, low-level `IInteractiveBrokersClient`, owning provider retrieval + disposal, pre-cancelled token, legacy ctor). Live tests use delayed-frozen snapshots (`OptionSnapshotMarketDataType = 4`) with 8 s snapshot timeout and narrow bands so they pass on accounts without live options market-data subscriptions. Verified against a running TWS: **full suite 467 passed / 0 failed / 0 skipped**. Without `interactive-brokers.local.json` enabled, all opt-in IB tests are skipped as before.

## Goal

Add live integration tests for the IB `IOptionsProvider` implementation,
following the existing opt-in pattern in
`tests/OpenQuant.NET.Tests/Providers/InteractiveBrokers/Integration/`
(`IbIntegrationFactAttribute` + `IbIntegrationFixture` + the
`interactive-brokers.local.json` `"enabled": true` gate).

## Acceptance criteria

1. New test class
   `tests/OpenQuant.NET.Tests/Providers/InteractiveBrokers/Integration/IbOptionsIntegrationTests.cs`
   using the existing `[CollectionDefinition("InteractiveBrokers")]` /
   `[Collection("InteractiveBrokers")]` collection and the
   `IbIntegrationFactAttribute` opt-in gate, so it runs only when
   `interactive-brokers.local.json` is present with `"enabled": true`.
2. The shared `IbIntegrationFixture` exposes an `InteractiveBrokersProvider`
   constructed with the **owning ctor** (`(IbConnectionInfo)`) so the tests
   exercise the real connection path (decision D8). If the fixture currently
   only exposes a client, add a provider instance to it.
3. Tests (use a liquid, well-known symbol such as `AAPL`):
   - **Unscoped:** `GetOptionPricesAsync("AAPL")` returns a non-empty list;
     every quote has a non-empty numeric `ContractId` (the `conId`), a positive
     `Strike`, an `Expiry` not in the past (relative to `DateTime.UtcNow`), and
     at least one of `Bid`/`Ask`/`Last` non-null.
   - **Scoped:** a scope with a narrow DTE window (e.g. next 1–10 days) and a
     strike band around the current underlying price returns only quotes inside
     the window; assert the DTE/strike/right invariants on the result.
   - **Side filter:** `Right = OptionRights.Calls` returns only calls;
     `Right = OptionRights.Puts` returns only puts.
   - **Empty result is legal:** a scope with an impossible DTE window (e.g.
     `MinExpiryDays = 10000`) returns an empty list, not an exception.
   - **Legacy ctor throws:** a provider built with the legacy
     `(IInteractiveBrokersClient)` ctor throws `InvalidOperationException` from
     `GetOptionPricesAsync` (decision D8).
4. Tests are resilient to market state: no hard-coded price/expiry assertions
   beyond the invariants above (market hours, liquidity, and expiry calendars
   change).
5. The full test project builds and the unit suite still passes.

## Files / areas

- New: `tests/OpenQuant.NET.Tests/Providers/InteractiveBrokers/Integration/IbOptionsIntegrationTests.cs`.
- Possibly modified: `tests/OpenQuant.NET.Tests/Providers/InteractiveBrokers/Integration/IbIntegrationFixture.cs`
  (expose an owning-ctor `InteractiveBrokersProvider`).

## Architecture impact

None — tests only. Validates the live behaviour documented in
`ARCHITECTURE.md` → "Testing strategy" and the IB flow in
"Provider architecture → Interactive Brokers".

## Dependencies and order

M3, after Task 8. Runs in parallel with the Yahoo track. Prerequisite for
Task 10.

## Verification / tests

- With `interactive-brokers.local.json` present and `"enabled": true`:
  `dotnet test --filter Category=Integration` (or the project's existing filter
  convention for the IB integration tests) — all pass against live TWS.
- Without the config file (the default CI/local state): the tests are skipped,
  not failed.
- `dotnet test` — full unit suite still green.

## Risks / rollback

- **Risk:** the contract-details silence-grace heuristic (Task 6) is incomplete
  against live TWS — a large chain still streaming when the grace expires.
  *Mitigation:* this is the primary live verification point for that heuristic;
  if the result is truncated, increase the grace default (Task 6) and re-run.
  Do not weaken the test to pass.
- **Risk:** TWS rate-limits or disconnects during the snapshot fan-out.
  *Mitigation:* the retry helper and bounded parallelism (Task 7) cover
  transient failures; keep the test count low; if the environment is
  unreliable, record the failure and rely on the unit suite.
- **Risk:** market-closed data (weekend/holiday runs) yields stale but valid
  quotes. *Mitigation:* assert invariants, not freshness.
- **Rollback:** delete the new test file (and the fixture change).
