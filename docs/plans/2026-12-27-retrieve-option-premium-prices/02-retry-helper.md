# Task 2: Retry-with-backoff helper

- **Milestone:** M1 — Public contract & shared infra
- **Size:** M
- **Dependencies:** none (parallel with Task 1)
- **Status:** ✅ Complete (2026-12-29) — implemented by coder subagent; verified by orchestrator: `dotnet build OpenQuant.NET.slnx` clean (0 warnings, 0 errors), `dotnet test` 302 passed / 0 failed / 14 skipped (opt-in IB integration), verified across multiple runs. Files: `Infrastructure/RetryOptions.cs`, `Infrastructure/Retry.cs`, `tests/OpenQuant.NET.Tests/Infrastructure/RetryTests.cs` (10 deterministic tests). `RunAsync<T>` signature matches spec exactly. Backoff/MaxDelay/Retry-After tests assert exact recorded delay sequences via the spec-sanctioned internal `Retry.DelayFunc` seam (deterministic; a first timing-based iteration was found flaky — `MaxDelay_CapsComputedDelay` failed at 148.5 ms vs a 145 ms bound under load — and was replaced). No deviations from spec.

## Goal

Introduce the shared internal retry-with-backoff helper that both providers use
(decision D7). No retry logic exists in `src` today, so this is built from
scratch and fully unit-tested.

## Acceptance criteria

1. `src/OpenQuant.NET/Infrastructure/RetryOptions.cs` —
   `internal sealed record RetryOptions` with `init`-only properties and
   defaults:
   - `int MaxRetries { get; init; } = 3;` — retries *after* the initial attempt.
   - `TimeSpan BaseDelay { get; init; } = TimeSpan.FromMilliseconds(250);`
   - `double BackoffMultiplier { get; init; } = 2.0;`
   - `TimeSpan? MaxDelay { get; init; } = TimeSpan.FromSeconds(10);` — cap on a
     single backoff delay; `null` means uncapped.
2. `src/OpenQuant.NET/Infrastructure/Retry.cs` —
   `internal static class Retry` with:
   ```csharp
   public static async Task<T> RunAsync<T>(
       Func<CancellationToken, Task<T>> action,
       Func<Exception, bool> isTransient,
       RetryOptions options,
       Func<Exception, TimeSpan?>? retryAfterProvider = null,
       CancellationToken cancellationToken = default);
   ```
   - Runs `action` once, then up to `options.MaxRetries` additional times.
   - A failure is retried only when `isTransient(ex)` returns `true`.
   - Delay before retry `n` (1-based) is
     `min(MaxDelay ?? ∞, BaseDelay * BackoffMultiplier^(n-1))`; if
     `retryAfterProvider` returns a non-null `TimeSpan` for the exception, that
     value is used instead of the computed backoff (this is how Yahoo honours
     the `Retry-After` header; IB call sites pass `null`).
   - A non-transient failure propagates immediately.
   - If all retries are exhausted, the last exception propagates.
   - Cancellation: `cancellationToken` is observed during every delay; a
     cancelled wait throws `OperationCanceledException` (the original failure is
     not swallowed).
   - No logging dependency is introduced; the helper is pure orchestration.
3. `RetryOptions` and `Retry` are `internal` — not part of the public API.
   Call sites configure them via constructor parameters (see Tasks 4 and 8).

## Files / areas

- New: `src/OpenQuant.NET/Infrastructure/RetryOptions.cs`,
  `src/OpenQuant.NET/Infrastructure/Retry.cs`.
- New: `tests/OpenQuant.NET.Tests/Infrastructure/RetryTests.cs`.

## Architecture impact

New cross-cutting internal facility documented in `ARCHITECTURE.md` →
"Cross-cutting concerns → Retry with backoff". No public API change. The
`Infrastructure/` folder is new.

## Dependencies and order

M1, parallel with Task 1. Prerequisite for Task 4 (Yahoo) and Task 7 (IB
client). The exact `RunAsync` signature above is the contract the later tasks
code against — do not change it without updating Tasks 4 and 7.

## Verification / tests

`tests/OpenQuant.NET.Tests/Infrastructure/RetryTests.cs` (xUnit; tests are
deterministic — use a fake/scaled clock or sub-10 ms delays, never real
seconds-long waits):

- Succeeds on first attempt → `action` invoked exactly once, no delay.
- Transient failure then success → retried, result returned, attempt count 2.
- All attempts transient → last exception propagates after `MaxRetries + 1`
  invocations.
- Non-transient failure → propagates after the first invocation.
- Backoff sequence: with `BaseDelay=10ms`, `BackoffMultiplier=2`, delays are
  10 ms, 20 ms, 40 ms (verify by timing bounds or by injecting the delay
  function — prefer an internal `Func<int, TimeSpan> delayProvider` seam if
  needed for determinism, keeping the public `RunAsync` signature unchanged).
- `MaxDelay` caps the computed delay.
- `retryAfterProvider` value overrides computed backoff; `null` return falls
  back to computed backoff.
- Cancellation during a delay → `OperationCanceledException`.
- `MaxRetries = 0` → single attempt, no retry.

- `dotnet test` — all pass.

## Risks / rollback

- **Risk:** real-time delays make tests flaky/slow. *Mitigation:* keep default
  delays small in tests; if wall-clock timing is flaky, add the internal delay
  seam described above (tests-only, does not change `RunAsync`).
- **Risk:** retrying a non-idempotent action. *Mitigation:* both call sites
  (option retrieval) are idempotent read-only snapshots; document in the
  `RunAsync` XML docs that actions must be safe to repeat.
- **Rollback:** delete the two new source files and the test file; no other
  code references them until Tasks 4/7.
