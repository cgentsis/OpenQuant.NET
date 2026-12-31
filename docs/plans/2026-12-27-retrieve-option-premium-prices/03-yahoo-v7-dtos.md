# Task 3: Yahoo v7 option-chain DTOs

- **Milestone:** M2 — Yahoo Finance
- **Size:** S
- **Dependencies:** Task 1
- **Status:** ✅ Complete (2026-12-29) — implemented by coder subagent; verified by orchestrator: `dotnet build OpenQuant.NET.slnx` clean (0 warnings, 0 errors), `dotnet test` 302 passed / 0 failed / 14 skipped (opt-in IB integration). Files: `Dto/YahooOptionChainResponse.cs`, `Dto/YahooOptionChain.cs`, `Dto/YahooOptionChainResult.cs`, `Dto/YahooOptionExpiration.cs`, `Dto/YahooOptionContract.cs`, `tests/OpenQuant.NET.Tests/Providers/YahooFinance/YahooOptionDtoTests.cs` (4 tests: full deserialization, null/absent `lastPrice`, absent-field tolerance, missing `optionChain` → null). All DTOs `internal sealed record` mirroring the `YahooChartResponse`/`YahooChart`/`YahooChartResult` layout; no existing files modified. No deviations from spec.

## Goal

Add the internal JSON DTOs for the Yahoo Finance v7 options endpoint
(`GET https://query1.finance.yahoo.com/v7/finance/options/{symbol}?crumb={crumb}`)
following the existing `Providers/YahooFinance/Dto/` pattern (`internal sealed
record` + `[JsonPropertyName]`).

## Acceptance criteria

New files under `src/OpenQuant.NET/Providers/YahooFinance/Dto/`, mirroring the
verified JSON shape (`optionChain.result[0]`):

1. `YahooOptionChainResponse.cs` —
   `internal sealed record YahooOptionChainResponse` with
   `[JsonPropertyName("optionChain")] YahooOptionChain? OptionChain { get; init; }`
   (and the wrapper record `YahooOptionChain` with
   `[JsonPropertyName("result")] List<YahooOptionChainResult>? Result { get; init; }`,
   either nested or in its own file — follow the existing DTO file layout).
2. `YahooOptionChainResult.cs` —
   `internal sealed record YahooOptionChainResult` with:
   - `[JsonPropertyName("underlyingSymbol")] string? UnderlyingSymbol`
   - `[JsonPropertyName("expirationDates")] List<long>? ExpirationDates` (unix
     seconds)
   - `[JsonPropertyName("strikes")] List<double>? Strikes`
   - `[JsonPropertyName("options")] List<YahooOptionExpiration>? Options`
3. `YahooOptionExpiration.cs` —
   `internal sealed record YahooOptionExpiration` with:
   - `[JsonPropertyName("expirationDate")] long? ExpirationDate` (Unix seconds,
     e.g. `1798588800`; corrected 2026-12-31 after live verification — numeric in API)
   - `[JsonPropertyName("calls")] List<YahooOptionContract>? Calls`
   - `[JsonPropertyName("puts")] List<YahooOptionContract>? Puts`
4. `YahooOptionContract.cs` —
   `internal sealed record YahooOptionContract` with the fields the provider
   needs (all nullable, all `[JsonPropertyName]`):
   - `contractSymbol` → `string? ContractSymbol`
   - `strike` → `double? Strike`
   - `currency` → `string? Currency`
   - `lastPrice` → `double? LastPrice`
   - `bid` → `double? Bid`
   - `ask` → `double? Ask`
   - `expiration` → `long? Expiration` (unix seconds; per-contract expiry field,
     preferred fallback when entry `expirationDate` is absent)
   - `lastTradeDate` → `long? LastTradeDate` (unix seconds of last trade; only a
     last-resort expiry fallback when both `expirationDate` and `expiration` absent)
5. All DTOs are `internal`, build clean under the analyzers, and deserialize
   the verified v7 JSON shape (round-trip verified by a unit test with a JSON
   constant — see Verification).

## Files / areas

- New: the four (or five) DTO files listed above under
  `src/OpenQuant.NET/Providers/YahooFinance/Dto/`.
- New: `tests/OpenQuant.NET.Tests/Providers/YahooFinance/YahooOptionDtoTests.cs`.
- No existing file is modified.

## Architecture impact

Extends the Yahoo `Dto/` folder documented in `ARCHITECTURE.md` → "Provider
architecture → Yahoo Finance". Internal only; no public API change.

## Dependencies and order

M2, after Task 1 (uses `OpenQuant.Models` only indirectly — DTOs are pure JSON
shells and do not reference the models; the dependency on Task 1 is for
namespace/build context and ordering discipline). Prerequisite for Task 4.

## Verification / tests

- `tests/OpenQuant.NET.Tests/Providers/YahooFinance/YahooOptionDtoTests.cs`:
  deserialize a realistic JSON constant (trimmed from the verified live
  response: one `result` entry, two expiries, a few calls/puts per expiry,
  including one contract with a null `lastPrice`) and assert the mapped values,
  including null handling for absent fields.
- `dotnet test` — all pass.

## Risks / rollback

- **Risk:** live JSON shape drifts (Yahoo is unversioned in practice).
  *Mitigation:* all fields are nullable and deserialization is tolerant of
  absent members; the integration test (Task 5) catches shape changes against
  the live endpoint.
- **Rollback:** delete the new DTO files and the test file.
