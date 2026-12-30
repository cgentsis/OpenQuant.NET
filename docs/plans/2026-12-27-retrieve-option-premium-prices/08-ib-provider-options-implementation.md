# Task 8: IB provider ctor overload + `IOptionsProvider`

- **Milestone:** M3 — Interactive Brokers
- **Size:** M
- **Dependencies:** Tasks 1, 7
- **Status:** ✅ Complete (2026-12-30) — implemented by coder subagent; orchestrator verified line-by-line and simplified the test seam: the subagent's `internal virtual CreateClient` factory was never overridden by any test (the tests used an additionally added internal 3-arg ctor instead), so the orchestrator removed `CreateClient`, re-sealed the class (`Dispose(bool)` became `private` per the canonical sealed-class pattern), and kept the internal test ctor as the single seam. The orchestrator also strengthened the weak legacy-disposal test: the injected fake was not `IDisposable`, so the test could only assert "no exception thrown" — the fake now implements `IDisposable` with a `Disposed` flag and the test asserts the injected client is *not* disposed. Verified: `dotnet build OpenQuant.NET.slnx` clean (0 warnings, 0 errors); unit-only suite (`Category!=Integration`) 369 passed / 0 failed (was 359; +10 new provider tests).

## Goal

Make `InteractiveBrokersProvider` implement `IOptionsProvider` (decision D1)
and add the backward-compatible ctor overload that owns its own connection
(decision D8, user-confirmed).

## Acceptance criteria

1. `InteractiveBrokersProvider` declares
   `: IPortfolioProvider, IOptionsProvider`.
2. **New ctor overload (decision D8):**
   ```csharp
   public InteractiveBrokersProvider(IbConnectionInfo connectionInfo, RetryOptions? retryOptions = null)
   ```
   - Creates and owns its own `InteractiveBrokersClient` (the concrete class,
     not the interface — the provider must dispose what it created).
   - Stores the `IbConnectionInfo` for per-call passing to the client (the
     client's methods all take it as their first parameter).
   - The provider disposes the client it created (implement `IDisposable` if
     not already; if the provider already disposes an owned client, extend that
     path).
3. **Existing ctor preserved:** `(IInteractiveBrokersClient client)` is
   unchanged and does not create or own a client.
4. **`GetOptionPricesAsync` implementation:**
   - On the ctor-owning path: delegates to
     `_client.GetOptionPricesAsync(_connectionInfo, symbol, scope, ct)`.
   - On the legacy ctor path: throws `InvalidOperationException` with a
     message explaining that option retrieval requires the
     `InteractiveBrokersProvider(IbConnectionInfo)` constructor (decision D8 —
     the shared `IOptionsProvider` interface has no connection parameter, so a
     provider built with an externally supplied client cannot know which
     connection to use). This is documented in the interface XML docs
     (Task 1) and the provider XML docs.
5. `RetryOptions` is accepted on the new ctor but passed to the client the
   client needs for its retry policy (the client's retry configuration is set
   via an internal property or the client is constructed with it — pick the
   minimal seam consistent with Task 7's design; if Task 7's client takes
   `RetryOptions` via an internal setter, use that).
6. All existing `IPortfolioProvider` behaviour is untouched; existing tests
   pass unchanged.

## Files / areas

- Modified: `src/OpenQuant.NET/Providers/InteractiveBrokers/InteractiveBrokersProvider.cs`.
- Extended: `tests/OpenQuant.NET.Tests/Providers/InteractiveBrokers/InteractiveBrokersProviderTests.cs`.
- Possibly modified: `src/OpenQuant.NET/IOptionsProvider.cs` (XML docs only —
  document the IB `InvalidOperationException` behaviour on the legacy ctor).

## Architecture impact

`ARCHITECTURE.md` → "Provider architecture → Interactive Brokers →
InteractiveBrokersProvider": the provider now implements `IOptionsProvider`
and the ctor-overload ownership model is as documented (decision D8).

## Dependencies and order

M3, after Task 1 (interface) and Task 7 (client method). Prerequisite for
Task 9. Runs in parallel with the Yahoo track.

## Verification / tests

**Test seam (as implemented).** The owning ctor creates the concrete client
directly, so the provider exposes an `internal` test ctor
`InteractiveBrokersProvider(IbConnectionInfo, RetryOptions?,
IInteractiveBrokersClient?)` that injects a concrete client into the owning
path (`_ownsClient = true` regardless — on this path the provider disposes
what it is given). Deviation from the original spec: the spec suggested an
`internal virtual CreateClient` factory seam exercised by provider
subclassing; the coder added that seam *and* the internal ctor, but the tests
only used the internal ctor (the `CreateClient` override was never exercised,
and subclassing a provider whose base ctor invokes the factory hits the
base-ctor-runs-first pitfall). The orchestrator therefore removed
`CreateClient` and re-sealed the class; the internal ctor is the single seam.
Tests inject a `FakeOwningClient : InteractiveBrokersClient` (overrides the
four `internal virtual` request primitives, cf. `FakeIbClient` in
`InteractiveBrokersClientTests`) or a `FakeEmptyOwningClient`.

**Scenarios implemented** (all in `InteractiveBrokersProviderTests`):

1. Legacy ctor + `GetOptionPricesAsync` → `InvalidOperationException` whose
   message names the required `InteractiveBrokersProvider(IbConnectionInfo)`
   constructor and the externally supplied client.
2. Owning ctor + `GetOptionPricesAsync` → delegates with the stored
   `IbConnectionInfo` (recorded in the fake's `EnsureConnectedAsync`), the
   symbol (recorded in `RequestOptionParametersAsync`), and a scope; returns
   the fake's quotes.
3. `RetryOptions` null → the client receives a default `new RetryOptions()`
   (value equality); supplied → the exact same instance (`Assert.Same`) with
   the configured values.
4. Disposal: owning-ctor provider disposes the created client exactly once
   across two `Dispose()` calls (counted in the fake's `Dispose(bool)`);
   legacy-ctor provider does **not** dispose the injected client — the
   injected fake implements `IDisposable` with a `Disposed` flag so this is
   asserted, not merely "no exception".
5. Empty option parameters → empty result (exercises the real client flow
   end-to-end with faked primitives).
6. All pre-existing `IPortfolioProvider` tests pass unchanged (regression).

- `dotnet build OpenQuant.NET.slnx` clean; `dotnet test OpenQuant.NET.slnx
  --filter "Category!=Integration"` — all pass (369 passed / 0 failed, up
  from 359).

## Risks / rollback

- **Risk:** the `InvalidOperationException` on the legacy ctor is a footgun for
  callers who hold an `IOptionsProvider` reference to a legacy-constructed
  provider. *Mitigation:* the exception message is explicit; the interface
  XML docs state the requirement; the owning ctor is the documented path for
  option retrieval.
- **Risk:** double disposal if the provider disposes a client it does not own.
  *Mitigation:* track ownership with a bool field set in the owning ctor only.
- **Rollback:** revert `InteractiveBrokersProvider.cs`; the provider returns to
  `IPortfolioProvider` only. Task 7's client method may remain unused without
  harm, or be removed together.
