# Task 10: Hardening — build, tests, 50 ms budget

- **Milestone:** M4 — Hardening
- **Size:** S
- **Dependencies:** Tasks 5, 9
- **Status:** ✅ Complete (2026-12-30) — implemented by coder subagent; orchestrator verified and removed an unnecessary `[Collection("RetryDelaySeam")]` from the budget test class (the test never triggers a retry, so it never touches the static `Retry.DelayFunc` seam) plus an unused `using`. Budget measured with `OptionRetrievalBudgetTests` (warm-up + min of 5 runs, ~1000 quotes/contracts, mocked I/O): **Yahoo 4.25 ms, IB 1.55 ms** — both far under the 50 ms budget (A6); no hot-path fix was needed. Recorded in the plan index "Performance" section. Verified: `dotnet build OpenQuant.NET.slnx -c Release` clean (0 warnings, 0 errors); unit-only suite (`Category!=Integration`) 371 passed / 0 failed (was 369; +2 budget tests); full suite 398 total = 375 passed / 3 failed (pre-existing Yahoo live-integration HTTP 429, environmental) / 20 skipped (opt-in IB integration).

## Goal

Final gate: confirm the whole solution builds clean under the analyzers, the
full test suite (unit + opt-in integration) passes, and the 50 ms library
orchestration budget (decision A6) is met and verified by a dedicated
measurement test.

## Acceptance criteria

1. `dotnet build OpenQuant.NET.slnx -c Release` — clean, zero warnings under
   `TreatWarningsAsErrors` with StyleCop.Analyzers + SonarAnalyzer.
2. `dotnet test` (unit suite) — all pass.
3. Integration tests: when the opt-in config is present,
   `dotnet test --filter Category=Integration` passes for both the Yahoo and
   IB option tests; when absent, they are skipped (not failed).
4. **50 ms budget verification** (decision A6 — library orchestration
   overhead only, not network round-trips): a dedicated unit test measures the
   in-process work of `GetOptionPricesAsync` with a large mocked payload:
   - **Yahoo:** a mocked `HttpClient` returns a canned chain of ~1000 quotes
     (e.g. 10 expiries × 50 strikes × 2 sides). Measure the time from the
     point the response is available to the returned `IReadOnlyList<OptionQuote>`
     (i.e. deserialization + scope filter + mapping). Assert **< 50 ms**.
   - **IB:** a stubbed wrapper/client returns ~1000 in-scope contract details
     and snapshots. Measure the scope filter + mapping + orchestration
     (excluding the simulated snapshot latency). Assert **< 50 ms**.
   - The measurement uses `Stopwatch` and a warm-up run to avoid JIT/cold-cache
     noise; the threshold is asserted with a small margin (e.g. < 50 ms, not
     < 1 ms) so the test is not flaky on slow CI. If the measured overhead
     exceeds 50 ms, profile and fix the hot path (allocation-heavy LINQ,
     repeated allocations) before passing the gate.
5. A short "performance" note is added to the plan index (this file) or the
   idea doc recording the measured overhead so the budget is evidenced, not
   assumed.

## Files / areas

- New: `tests/OpenQuant.NET.Tests/Performance/OptionRetrievalBudgetTests.cs`
  (or an existing performance test location if one exists — follow the
  project's convention).
- Possibly modified: `src/OpenQuant.NET/Providers/YahooFinance/YahooFinanceProvider.cs`
  and/or `src/OpenQuant.NET/Providers/InteractiveBrokers/InteractiveBrokersClient.cs`
  **only if** the budget test reveals a hot path to fix (allocation, LINQ).
- Modified: `docs/plans/2026-12-27-retrieve-option-premium-prices/index.md`
  (record the measured overhead under the budget note).

## Architecture impact

`ARCHITECTURE.md` → "Cross-cutting concerns → Performance": the 50 ms budget
is now evidenced by a test rather than asserted. Any hot-path fix here is
internal and does not change the public API.

## Dependencies and order

M4, after both provider tracks (Tasks 5 and 9) are complete. Final task; no
task depends on it.

## Verification / tests

- `dotnet build OpenQuant.NET.slnx -c Release` — clean.
- `dotnet test` — all unit tests pass, including the new budget tests.
- `dotnet test --filter Category=Integration` — passes (or skips) per the
  opt-in config.
- Record the measured overhead (e.g. "Yahoo: 3.2 ms for 1000 quotes; IB: 4.1 ms
  for 1000 contracts") in the plan index.

## Risks / rollback

- **Risk:** the budget test is flaky on slow CI (JIT, GC, cold cache).
  *Mitigation:* warm-up run, generous threshold (< 50 ms, not < 1 ms), and the
  measurement excludes network/socket latency by design. If still flaky,
  increase the payload or the threshold margin and document the reasoning.
- **Risk:** the hot-path fix changes provider behaviour. *Mitigation:* the fix
  is internal (allocation/LINQ) and must not change the returned values; the
  existing unit tests guard against regression.
- **Rollback:** if the budget cannot be met without a breaking change, record
  the measured overhead and the reason, and escalate — do not silently drop
  the budget. The budget is a non-negotiable requirement (A6).
