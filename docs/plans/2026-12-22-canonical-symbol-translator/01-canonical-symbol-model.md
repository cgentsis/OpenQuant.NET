# 01 — Canonical symbol model and validation

## Goal

Provide two immutable, validated record types in `OpenQuant.Symbols`: `CanonicalSymbol` (ticker/listing identity — root, optional currency, optional MIC) and `CanonicalInstrument` (composes a `CanonicalSymbol` with an `AssetClass` and optional contract terms — expiration, strike, right, multiplier), plus `SymbolTranslationException` as the shared vocabulary for all translator work.

## Acceptance criteria

- `CanonicalSymbol` is a `sealed record` in namespace `OpenQuant.Symbols` with constructor `(string root, string? currency = null, string? exchangeMic = null)` and read-only properties `Root`, `Currency`, `ExchangeMic`.
- `CanonicalInstrument` is a `sealed record` in namespace `OpenQuant.Symbols` with two constructors: convenience `(string root, AssetClass assetClass = AssetClass.Stock, string? currency = null, string? exchangeMic = null, DateOnly? expiration = null, decimal? strike = null, OptionRight? right = null, string? multiplier = null)` and composition `(CanonicalSymbol symbol, AssetClass assetClass = AssetClass.Stock, DateOnly? expiration = null, decimal? strike = null, OptionRight? right = null, string? multiplier = null)`. Properties: `Symbol`, `AssetClass`, `Expiration`, `Strike`, `Right`, `Multiplier`, `Root`, `Currency`, `ExchangeMic`.
- Normalization: root trimmed and uppercased with `InvariantCulture`; currency and exchange MIC uppercased with `InvariantCulture`.
- Validation:
  - null/whitespace/empty root -> `ArgumentException` (via `ArgumentException.ThrowIfNullOrWhiteSpace`); root containing whitespace after trim -> `ArgumentException`.
  - `currency` set and not exactly 3 ASCII letters -> `ArgumentException`.
  - `exchangeMic` set and not exactly 4 ASCII letters/digits -> `ArgumentException`.
  - `CanonicalInstrument` with `AssetClass.Option` requires `Expiration`, `Strike > 0`, and `Right`; `Multiplier` optional positive numeric string if supplied.
  - `CanonicalInstrument` with `AssetClass.Future`: `Expiration` is optional at construction (required only when translating to an IB contract); `Strike`, `Right`, `Multiplier` must be `null`.
  - `CanonicalInstrument` with `AssetClass.Forex`: `Symbol.Root` must match `^[A-Z]{3}\.[A-Z]{3}$` (BASE.QUOTE currency codes); `AssetClass.Crypto`: `Symbol.Root` must match `^[A-Z0-9]{2,6}\.[A-Z]{3}$` (2-6 character alphanumeric base and 3-letter currency quote, e.g. `BTC.USD`, `DOGE.USD`); `Currency` defaults to the QUOTE part when omitted and must equal QUOTE when supplied (`ArgumentException` otherwise); `Expiration`, `Strike`, `Right`, `Multiplier` must be `null`.
  - Undefined enum values are rejected.
- Record value equality works (two symbols/instruments with same normalized values are equal); pass-through properties excluded from equality.
- `SymbolTranslationException` exposes `Symbol` (nullable) and supports `(message, symbol, innerException)`.
- `.Symbol` from `FromYahooSymbol` / `FromIbContract` returns a `CanonicalSymbol` (ticker-only).
- All public types and members have XML documentation; build has 0 warnings, 0 errors.

## Files/areas to change

- `src/OpenQuant.NET/Symbols/CanonicalSymbol.cs` — ticker-only record (rewritten from single-type model)
- `src/OpenQuant.NET/Symbols/CanonicalInstrument.cs` — new: composes `CanonicalSymbol` with asset class and contract terms
- `src/OpenQuant.NET/Symbols/AssetClass.cs`
- `src/OpenQuant.NET/Symbols/SymbolTranslationException.cs`
- `tests/OpenQuant.NET.Tests/Symbols/CanonicalSymbolTests.cs`
- `tests/OpenQuant.NET.Tests/Symbols/CanonicalInstrumentTests.cs`

## Architecture impact

Creates the `OpenQuant.Symbols` foundation documented in `ARCHITECTURE.md` ("Canonical symbol layer"). No changes to existing public types (`OptionRight` reuses `OpenQuant.Models.OptionRight`).

## Dependencies and order

- Depends on: none.
- Blocks: T02, T03.
- Sequence: 1 (can run in parallel with T03 and T04 against the locked contract).

## Verification/tests

- Unit tests cover normalization, every validation failure, option/future requirements, and record equality for both types.
- `dotnet build -c Debug`
- `dotnet test tests/OpenQuant.NET.Tests --no-build --filter "FullyQualifiedName~CanonicalSymbolTests|FullyQualifiedName~CanonicalInstrumentTests"`

## Risks and rollback

- Risk: StyleCop/analyzer warnings on record positional syntax or XML docs. Mitigation: explicit constructor + documented get-only properties; run build early.
- Rollback: revert changes to `src/OpenQuant.NET/Symbols/` (remove `CanonicalInstrument.cs`, restore prior model file if desired) and delete `CanonicalInstrumentTests.cs`.

## Estimate/size

S

## Milestone mapping

M1 — Canonical core
