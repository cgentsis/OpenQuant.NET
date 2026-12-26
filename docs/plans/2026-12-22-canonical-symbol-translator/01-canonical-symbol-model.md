# 01 — Canonical symbol model and validation

## Goal

Provide an immutable, validated `CanonicalSymbol` value type, `AssetClass` and `OptionRight` enums, and `SymbolTranslationException` as the shared vocabulary for all translator work.

## Acceptance criteria

- `CanonicalSymbol` is a `sealed record` in namespace `OpenQuant.Symbols` with the exact constructor and read-only properties specified in `index.md` ("Locked API contract").
- Normalization: root trimmed and uppercased with `InvariantCulture`; currency and exchange MIC uppercased with `InvariantCulture`.
- Validation:
  - null/whitespace/empty root -> `ArgumentException` (via `ArgumentException.ThrowIfNullOrWhiteSpace`); root containing whitespace after trim -> `ArgumentException`.
  - `currency` set and not exactly 3 ASCII letters -> `ArgumentException`.
  - `exchangeMic` set and not exactly 4 ASCII letters/digits -> `ArgumentException`.
  - `AssetClass.Option` requires `Expiration`, `Strike > 0`, and `Right`; otherwise `ArgumentException`.
  - `AssetClass.Future` requires `Expiration`; otherwise `ArgumentException`.
  - Non-derivative asset classes reject non-null `Expiration`, `Strike`, `Right`, `Multiplier`.
  - Undefined enum values are rejected.
- Record value equality works (two symbols with same normalized values are equal).
- `SymbolTranslationException` exposes `Symbol` (nullable) and supports `(message, symbol, innerException)`.
- All public types and members have XML documentation; build has 0 warnings, 0 errors.

## Files/areas to change

- `src/OpenQuant.NET/Symbols/CanonicalSymbol.cs`
- `src/OpenQuant.NET/Symbols/AssetClass.cs`
- `src/OpenQuant.NET/Symbols/OptionRight.cs`
- `src/OpenQuant.NET/Symbols/SymbolTranslationException.cs`
- `tests/OpenQuant.NET.Tests/Symbols/CanonicalSymbolTests.cs`

## Architecture impact

Creates the `OpenQuant.Symbols` foundation documented in `ARCHITECTURE.md` ("Planned symbol layer"). No changes to existing types.

## Dependencies and order

- Depends on: none.
- Blocks: T02, T03.
- Sequence: 1 (can run in parallel with T03 and T04 against the locked contract).

## Verification/tests

- Unit tests cover normalization, every validation failure, option/future requirements, and record equality.
- `dotnet build -c Debug`
- `dotnet test tests/OpenQuant.NET.Tests --no-build --filter "FullyQualifiedName~CanonicalSymbolTests"`

## Risks and rollback

- Risk: StyleCop/analyzer warnings on record positional syntax or XML docs. Mitigation: explicit constructor + documented get-only properties; run build early.
- Rollback: delete the five new files; nothing else depends on them until T02/T03 merge.

## Estimate/size

S

## Milestone mapping

M1 — Canonical core
