# Task 5: Yahoo integration tests

- **Milestone:** M2 — Yahoo Finance
- **Size:** S
- **Dependencies:** Task 4
- **Status:** ✅ Complete (2026-12-30) — implemented by coder subagent; verified by orchestrator: `dotnet build` clean (0 warnings, 0 errors); full suite 338 total = 321 passed / 0 failed / 14 skipped (opt-in IB integration) + 3 new live tests. File: `tests/OpenQuant.NET.Tests/Providers/YahooFinance/Integration/YahooOptionsIntegrationTests.cs` (3 tests: unscoped invariants, scoped DTE 1–10 + dynamic ±5 strike band with guarded non-empty assertion, impossible DTE window → empty list). Uses the existing `YahooFinanceFixture` unmodified (its `Provider` already implements `IOptionsProvider`); `[Collection("YahooFinance")]` opt-in pattern, no config gate. **Live run: 3/3 fail with HTTP 429 (Too Many Requests)** from the `v1/test/getcrumb` endpoint — persistent Yahoo rate-limit on the options-related endpoints from this environment (verified twice, ~45 s apart; the v8 chart endpoint used by the pre-existing `YahooFinanceProviderIntegrationTests` works fine, so the block is endpoint-specific, not a code defect). Per the spec's risk mitigation the tests were kept as written and the failure recorded; the unit suite is the authoritative green signal.
- **Post-review correction (2026-12-31):** The "429 is environmental / not a code defect" conclusion recorded above was **wrong**. A controlled experiment traced the 429s to a missing or non-browser `User-Agent` header on crumb/options requests (no UA → 429; `OpenQuant.NET/0.1.0` → 429; browser UA → 200 on both crumb and options). Once fixed, a second real bug surfaced: the DTO expected ISO-string `expirationDate`, whereas live Yahoo returns Unix-seconds integer `expirationDate` on entries and `expiration` on contracts. Both are fixed and all 3 live Yahoo option integration tests now **pass**.

## Goal

Add live integration tests for the Yahoo `IOptionsProvider` implementation,
following the existing opt-in pattern in
`tests/OpenQuant.NET.Tests/Providers/YahooFinance/Integration/`.

## Acceptance criteria

1. Extend the existing `YahooFinanceFixture` (or add a sibling fixture in the
   same `Integration/` folder) to expose the provider as
   `IOptionsProvider`.
2. New test class
   `tests/OpenQuant.NET.Tests/Providers/YahooFinance/Integration/YahooOptionsIntegrationTests.cs`
   with `[Trait("Category", "Integration")]` and the existing
   `[Collection("YahooFinance")]` collection, so it runs in the same opt-in
   mode as the existing Yahoo integration tests (real network, no config file
   gate — match the existing behaviour of
   `YahooFinanceProviderIntegrationTests`).
3. Tests (use a liquid, well-known symbol such as `AAPL`):
   - **Unscoped:** `GetOptionPricesAsync("AAPL")` returns a non-empty list;
     every quote has a non-empty `ContractId`, a positive `Strike`, an
     `Expiry` not in the past (relative to `DateTime.UtcNow`), and at least
     one of `Bid`/`Ask`/`Last` non-null.
   - **Scoped:** a scope with a narrow DTE window (e.g. next 1–10 days) and a
     strike band around the current underlying price returns only quotes
     inside the window; assert the DTE/strike/right invariants on the result.
   - **Empty result is legal:** a scope with an impossible DTE window (e.g.
     `MinExpiryDays = 10000`) returns an empty list, not an exception.
4. Tests are resilient to market state: no hard-coded price/expiry assertions
   beyond the invariants above (market hours, liquidity, and expiry calendars
   change).
5. The full test project builds and the unit suite still passes.

## Files / areas

- New: `tests/OpenQuant.NET.Tests/Providers/YahooFinance/Integration/YahooOptionsIntegrationTests.cs`.
- Possibly modified: `tests/OpenQuant.NET.Tests/Providers/YahooFinance/Integration/YahooFinanceFixture.cs`
  (expose `IOptionsProvider`).

## Architecture impact

None — tests only. Validates the live behaviour documented in
`ARCHITECTURE.md` → "Testing strategy".

## Dependencies and order

M2, after Task 4. Runs in parallel with the IB track (Tasks 6–9).

## Verification / tests

- `dotnet test --filter Category=Integration` (or the project's existing
  filter convention for the Yahoo integration tests) — all pass against the
  live endpoint.
- `dotnet test` — full unit suite still green.

## Risks / rollback

- **Risk:** Yahoo rate-limits or blocks the test environment (401/429 loops).
  *Mitigation:* the provider's retry + crumb-refresh handles transient 401s;
  keep the test count low (3 tests); if the environment is blocked, record the
  failure and rely on the unit suite — do not weaken the tests to pass.
- **Risk:** market-closed data (weekend/holiday runs) yields stale but valid
  quotes. *Mitigation:* assert invariants, not freshness.
- **Rollback:** delete the new test file (and the fixture change).
