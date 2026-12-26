# 04 — README and docs

## Goal

Document the canonical symbol vocabulary, translation rules, provider usage, and limitations for library consumers.

## Acceptance criteria

- `README.md` gains a "Canonical Symbols" section (near the market-data provider / API reference sections) that:
  - Explains `CanonicalSymbol` fields (`Root`, `AssetClass`, `Currency`, `ExchangeMic`, derivative fields) and the `.` class-share convention (`BRK.B`).
  - Shows copy-pasteable C# examples for `ICanonicalMarketDataProvider` with both `YahooFinanceProvider` and `TwsHistoricalDataProvider` using the same `CanonicalSymbol`.
  - Summarizes the mapping rules (US stocks, curated international MICs, indices, FX, crypto, options/futures) and links to `ARCHITECTURE.md` for details.
  - States explicitly that existing `string` overloads remain provider-native (`BRK-B` on Yahoo, `BRK B` on IB) and that Yahoo options are unsupported.
- `ARCHITECTURE.md` matches the implemented namespaces, types, and injection points (update if implementation differed from the planned contract).
- No stale or contradictory symbol examples remain in README.
- Markdown follows repo conventions: single `#` H1, logical heading levels, language-labeled code fences, short lines.

## Files/areas to change

- `README.md`
- `ARCHITECTURE.md` (only if implementation details differ from the plan)

## Architecture impact

Documentation only; no runtime behavior change. Keeps `ARCHITECTURE.md` accurate with T01–T03.

## Dependencies and order

- Depends on: T02 mapping rules, T03 provider constructor signatures. Can be drafted in parallel against the locked contract, then verified against the final code.
- Blocks: T05.
- Sequence: 4.

## Verification/tests

- Read README section and confirm code snippets match actual public API signatures.
- `git diff --check`
- `dotnet build -c Debug` (DocFX/README packaging not affected by content, but verify project builds).

## Risks and rollback

- Risk: README code snippet drift from actual API. Mitigation: verify against final compiled signatures in T05.
- Rollback: revert README/ARCHITECTURE.md only.

## Estimate/size

S

## Milestone mapping

M2 — Provider integration
