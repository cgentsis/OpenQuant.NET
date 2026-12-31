# Task 1: Option models and `IOptionsProvider`

- **Milestone:** M1 — Public contract & shared infra
- **Size:** S
- **Dependencies:** none (foundation task)
- **Status:** ✅ Complete (2026-12-29) — implemented by coder subagent; verified by orchestrator: `dotnet build OpenQuant.NET.slnx` clean (0 warnings, 0 errors), `dotnet test` 288 passed / 0 failed / 14 skipped (opt-in IB integration). Files: `Models/OptionRight.cs`, `Models/OptionRights.cs`, `Models/OptionQuote.cs`, `Models/OptionScope.cs`, `IOptionsProvider.cs`, `tests/OpenQuant.NET.Tests/Models/OptionModelsTests.cs`. No deviations from spec.

## Goal

Introduce the public contract for option premium retrieval: the `OptionQuote`,
`OptionScope`, `OptionRight`, and `OptionRights` types in `OpenQuant.Models`, and
the `IOptionsProvider` interface in the `OpenQuant` namespace. No provider
implementation in this task — the types and interface only.

## Acceptance criteria

1. `src/OpenQuant.NET/Models/OptionRight.cs` — `public enum OptionRight { Call, Put }`
   with XML docs.
2. `src/OpenQuant.NET/Models/OptionRights.cs` —
   `[Flags] public enum OptionRights { None = 0, Calls = 1, Puts = 2, All = Calls | Puts }`
   with XML docs.
3. `src/OpenQuant.NET/Models/OptionQuote.cs` —
   `public sealed record OptionQuote(string Symbol, string ContractId, double Strike, DateTime Expiry, OptionRight Right, double? Bid, double? Ask, double? Last)`
   with XML docs on every member. `ContractId` is the provider-specific id
   (Yahoo `contractSymbol`, IB `conId`). `Bid`/`Ask`/`Last` are nullable: a
   missing value is `null`, never a fabricated zero (decision D9).
4. `src/OpenQuant.NET/Models/OptionScope.cs` —
   `public sealed record OptionScope` with `init`-only properties:
   `double? MinStrike`, `double? MaxStrike` (inclusive bounds),
   `int? MinExpiryDays`, `int? MaxExpiryDays` (inclusive DTE window; a specific
   expiry is selected by `MinExpiryDays == MaxExpiryDays`; null = unbounded),
   `OptionRights Right { get; init; } = OptionRights.All`. XML docs on every
   property.
5. `src/OpenQuant.NET/IOptionsProvider.cs` — in namespace `OpenQuant`, as a
   sibling of `IMarketDataProvider.cs`:
   ```csharp
   public interface IOptionsProvider
   {
       Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(
           string symbol,
           OptionScope? scope = null,
           CancellationToken cancellationToken = default);
   }
   ```
   with XML docs stating that a null scope returns all expiries, all strikes,
   and both sides.
6. The solution builds clean under `TreatWarningsAsErrors` with StyleCop and
   Sonar analyzers (every public type/member documented).

## Files / areas

- New: `src/OpenQuant.NET/Models/OptionRight.cs`, `OptionRights.cs`,
  `OptionQuote.cs`, `OptionScope.cs`, `src/OpenQuant.NET/IOptionsProvider.cs`.
- No existing file is modified.

## Architecture impact

Adds the public surface documented in `ARCHITECTURE.md` → "Public API surface →
Models" and the `IOptionsProvider` row in the provider-interface table.
Additive only: no existing interface or member is touched.

## Dependencies and order

First task of M1. May run in parallel with Task 2. Every later task (3–10)
depends on the types and interface defined here.

## Verification / tests

- `dotnet build OpenQuant.NET.slnx` — clean, zero warnings.
- Compile-time check that the interface and records are usable: a trivial
  expression-bodied test (e.g. in `tests/OpenQuant.NET.Tests/Models/`) asserting
  `OptionRights.All == OptionRights.Calls | OptionRights.Puts` and that
  `OptionScope` defaults `Right` to `All`. Keep this minimal — provider
  behaviour is tested in Tasks 4/7.

## Risks / rollback

- **Risk:** public API shape is wrong after provider work starts. *Mitigation:*
  the shape is user-confirmed (decisions D1–D4); any later change is a breaking
  change to this task's output and must be re-planned.
- **Rollback:** delete the five new files; nothing else references them yet.
