# 02 — Translator interfaces and default rules

## Goal

Implement provider-neutral translator interfaces and `DefaultSymbolTranslator` with deterministic offline rules covering US stocks, international equities, indices, FX, crypto, options, and futures, plus reverse mapping and explicit failure on unsupported/ambiguous input. All translator methods operate on `CanonicalInstrument` (forward) and return `CanonicalInstrument` (reverse); callers extract the ticker via `.Symbol` (a `CanonicalSymbol`).

## Acceptance criteria

- `IYahooSymbolTranslator`, `IIbContractTranslator`, `ISymbolTranslator`, and `DefaultSymbolTranslator` match the locked API contract in `index.md`:
  - `ToYahooSymbol(CanonicalInstrument instrument) -> string`
  - `FromYahooSymbol(string symbol) -> CanonicalInstrument`
  - `ToIbContract(CanonicalInstrument instrument) -> Contract`
  - `FromIbContract(Contract contract) -> CanonicalInstrument`
- `DefaultSymbolTranslator.Instance` returns a shared stateless instance; public parameterless constructor also works.
- All mapping rules in `index.md` ("Mapping rules") are implemented in both forward directions (`ToYahooSymbol`, `ToIbContract`) and reverse directions (`FromYahooSymbol`, `FromIbContract`) where supported:
  - US class shares: `BRK.B` -> `BRK-B` / `Contract { Symbol = "BRK B", SecType = "STK", Currency = "USD", Exchange = "SMART" }`.
  - Curated MIC table (9 entries) for international equities, both directions.
  - Index table (5 entries), both directions.
  - Generic FX `<BASE>.<QUOTE>` and crypto `<BASE>.<QUOTE>` rules, both directions.
  - Options -> IB `Contract` (expiry `yyyyMMdd`, right `C`/`P`, default multiplier `"100"` when `Multiplier` is null; custom `Multiplier` supported); Yahoo throws `SymbolTranslationException`.
  - Futures -> IB `Contract` (mapped exchange, expiry `yyyyMMdd`) and Yahoo `...=F` for curated roots (`ES`, `NQ`, `YM`, `CL`, `GC`); unmapped throws. Reverse IB `FUT` accepts `yyyyMMdd` or `yyyyMM` `LastTradeDateOrContractMonth` (month-only normalizes to the 1st of the month).
- `CanonicalInstrument.Symbol` on reverse results is a `CanonicalSymbol` (ticker-only, no asset class or derivative fields).
- Unsupported, ambiguous, or malformed input throws `SymbolTranslationException` with the offending symbol in `Symbol` (inner `ArgumentException`s from model validation are wrapped in `SymbolTranslationException` by `FromYahooSymbol` and `FromIbContract`). Syntactically valid unadorned ticker strings default to US `Stock` (`USD`, `ExchangeMic = null`); malformed strings (stray `.`/`-` separators, leftover `=X`/`=F` that aren't valid derivatives, unknown exchange suffixes) throw `SymbolTranslationException` with `Symbol` set. Yahoo reverse parsing (`FromYahooSymbol`) is case-insensitive across all ticker categories (`brk-b`, `btc-usd`, `eurusd=x`, `es=f`, `sap.de`).
- Round-trip tests pass for supported cases in both directions.
- Null arguments to public methods throw `ArgumentNullException`.
- All public types and members have XML documentation; build has 0 warnings, 0 errors.

## Files/areas to change

- `src/OpenQuant.NET/Symbols/IYahooSymbolTranslator.cs`
- `src/OpenQuant.NET/Symbols/IIbContractTranslator.cs`
- `src/OpenQuant.NET/Symbols/ISymbolTranslator.cs`
- `src/OpenQuant.NET/Symbols/DefaultSymbolTranslator.cs`
- `tests/OpenQuant.NET.Tests/Symbols/DefaultSymbolTranslatorTests.cs`

## Architecture impact

Implements the translation layer described in `ARCHITECTURE.md` ("Canonical symbol layer" and "Design rules"). Adds no dependencies to existing providers.

## Dependencies and order

- Depends on: T01 (`CanonicalSymbol`, `AssetClass`, `OptionRight`, `SymbolTranslationException`).
- Blocks: T03, T04.
- Sequence: 2 (after T01 lands; T03/T04 can be drafted in parallel against the locked contract).

## Verification/tests

- Table-driven xUnit tests for every mapping entry (forward + reverse), class-share normalization, options, futures, FX, crypto, and error cases (unknown suffix, unknown MIC, unsupported Yahoo option, ambiguous/null input, round-trip equality).
- `dotnet build -c Debug`
- `dotnet test tests/OpenQuant.NET.Tests --no-build --filter "FullyQualifiedName~DefaultSymbolTranslatorTests"`

## Risks and rollback

- Risk: IB `Contract` fields not populated consistently (e.g. missing `Exchange` causes TWS to discard requests, as seen in the PR #40 work). Mitigation: every `ToIbContract` result sets `Symbol`, `SecType`, `Currency`, and `Exchange`; assert this in tests.
- Risk: ambiguous reverse mapping of `BRK B` vs a company whose name contains a space. Mitigation: restrict class-share space rule to a single trailing token matching `[A-Z]` and document the heuristic; throw on multi-token ambiguity.
- Rollback: delete the five new files; providers remain unchanged.

## Estimate/size

L

## Milestone mapping

M1 — Canonical core
