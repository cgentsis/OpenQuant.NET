# Canonical Symbol and Instrument Translator

> **Provenance:** Consolidated idea record written to document the motivation, boundaries, and design decisions for PR #41 alongside the implementation. It combines the original plan intent (`docs/plans/2026-12-22-canonical-symbol-translator/index.md`) with review-driven design decisions — notably the strict separation of ticker-only `CanonicalSymbol` from contract-bearing `CanonicalInstrument` made during code review before merging. No separate brainstorm council ran on this artifact.

## Description
Callers of OpenQuant.NET currently identify instruments using provider-native strings (`BRK-B` on Yahoo Finance, `BRK B` on Interactive Brokers, `^GSPC` vs `SPX`, option strings such as `AAPL  261230C00190000` or IB `Contract` objects). Switching a strategy or dashboard from one provider to the other requires manually re-encoding every symbol and guessing how a ticker maps to an exchange, currency, or security type.

The goal is a **provider-neutral vocabulary** for ticker/listing identity (`CanonicalSymbol`) and tradable instrument identity (`CanonicalInstrument`), plus deterministic offline translation between that vocabulary and Yahoo Finance tickers and `IBApi.Contract` objects, exposed through additive provider overloads without breaking existing `string`-based APIs. Where an authoritative Interactive Brokers `ConId` is required (for example, disambiguating cross-listed stocks or routing specific option/future contracts to TWS historical data), a separate opt-in `IIbContractResolver` resolves the contract over live TWS requests.

## Goals and Success Metrics
- Use one provider-neutral ticker (`BRK.B`, `SAP` with MIC `XETR`, `SPX`, `EUR.USD`, `BTC.USD`) for ticker identity and compose it into instruments for candle retrieval across both `YahooFinanceProvider` and `TwsHistoricalDataProvider`.
- Keep `CanonicalSymbol` strictly about ticker/listing identity (`Root`, `Currency`, `ExchangeMic`) and keep product/contract terms (`AssetClass`, `Expiration`, `Strike`, `Right`, `Multiplier`) on `CanonicalInstrument`.
- Guarantee deterministic, zero-network offline translation for all supported cases, covered by deterministic xUnit tests and round-trip value-equality tests where formats are lossless.
- Preserve 100% source compatibility for existing callers of `IMarketDataProvider`, `IInteractiveBrokersClient`, and existing provider constructors and `string` method overloads.
- Build cleanly under `TreatWarningsAsErrors` with StyleCop and SonarAnalyzer (0 warnings, 0 errors), and pass all non-integration tests in CI.
- Support authoritative IB `ConId` resolution (`IIbContractResolver.ResolveContractAsync`) via `reqContractDetails` with strict `FindUniqueMatch` matching and `reqMatchingSymbols` fallback, failing explicitly on ambiguity.

## Audience
- Quant developers and trading algorithms that switch or compare data between Yahoo Finance and Interactive Brokers.
- Portfolio/analytics services that fetch historical candles across asset classes (stocks, indices, options on IB, futures, FX, crypto) using one typed vocabulary.
- Downstream consumers and tests that need a stable, typed instrument identifier as a dictionary key or cache key instead of ad-hoc provider strings.

## Constraints and Non-Goals
- **No breaking changes** to `IMarketDataProvider` or to existing provider `string` overload behavior (no silent change to how legacy `string` calls translate).
- **No silent wrong-instrument guessing** when an input is ambiguous or malformed (unknown exchange MIC suffix, non-matching IB candidate symbol, multiple distinct `ConId`s in a preference tier). Documented exception: syntactically valid unadorned Yahoo ticker strings default to US `Stock`.
- **Offline translation makes no network calls.** Authoritative IB `ConId` resolution is opt-in through `IIbContractResolver` (implemented by `InteractiveBrokersClient` and optionally injected into `TwsHistoricalDataProvider` via its 4th constructor parameter), never hidden inside `ISymbolTranslator`.
- **Out of scope:** external symbol-mapping NuGet packages, symbol-mapping tables loaded from external files at runtime, caching of IB `reqContractDetails` / `reqMatchingSymbols` results, and `CanonicalInstrument` overloads for option-chain quotes (`IOptionsProvider` remains `string` based in this PR).
- **Out of scope on Yahoo:** historical candles for options — Yahoo's chart API does not provide option-chain history, so `ToYahooSymbol` throws `SymbolTranslationException` for options.

## Assumptions
- Implementation is C# on .NET (`net11.0` test/library target) following the existing provider architecture (`YahooFinanceProvider`, `TwsHistoricalDataProvider`, `InteractiveBrokersClient`, `EWrapperImpl`).
- ISO 10383 MICs are sufficient to disambiguate the curated international equity listings; US MICs (`XNYS`, `XNAS`, `ARCX`) map to `SMART`/`USD` on IB forward translation.
- Yahoo's tickers and IB's `Contract` fields describe full instruments on reverse parsing, so reverse methods (`FromYahooSymbol`, `FromIbContract`) return `CanonicalInstrument`; `.Symbol` yields the ticker-only `CanonicalSymbol`.
- IB `reqHistoricalData` is duration-based (`endDateTime` + `duration` rather than `startDateTime`), so callers cannot assume `candles[0].Timestamp` falls within minutes of a calendar `from` on wide daily-bar windows.

## Decision Log
- **Provider-neutral type shape.** Initially designed as a single `CanonicalSymbol` record carrying `AssetClass` and derivative fields (`Strike`, `Expiration`, etc.). → **Revised by explicit review feedback (user decision):** a symbol must only be a symbol (`MSFT`, `AAPL`), not product terms. Split into ticker-only `CanonicalSymbol` and `CanonicalInstrument` (which composes `CanonicalSymbol` via its `Symbol` property). The split was adopted before merging the PR so no external consumer sees the combined type.
- **Why `Forex` / `Crypto` pair notation lives in `Root`.** `EUR.USD` and `DOGE.USD` use the pair notation that IB itself places in `Contract.Symbol` for CASH (`EUR.USD`), avoiding reassembling `BASE` + `Currency` in every mapping. Forex requires 3-letter currency codes; crypto allows a 2–6 character alphanumeric base with a 3-letter currency quote so bases such as `DOGE` and `AVAX` work.
- **Why `OptionRight` is reused from `OpenQuant.Models`.** Avoids two competing `OptionRight` enums after rebase onto `main` and keeps `CanonicalInstrument.Right` consistent with `OptionQuote.Right`.
- **Why forward translation and provider canonical overloads take `CanonicalInstrument` only (no `CanonicalSymbol` overloads).** A bare ticker like `SPX` or `ES` is ambiguous without asset class; implicitly treating a `CanonicalSymbol` as `Stock` could silently translate an index to a stock ticker. Callers who want equity candles from a `CanonicalSymbol` write `new CanonicalInstrument(symbol)` explicitly.
- **Why `IIbContractResolver` is separate from `IInteractiveBrokersClient`.** Keeps `IInteractiveBrokersClient` (and user/test fakes implementing it) source-compatible while letting `InteractiveBrokersClient` also expose `ResolveContractAsync`.
- **Why `EWrapperImpl` tracks symbol-sample requests per `reqId`.** Concurrent or timed-out/cancelled `reqMatchingSymbols` fallbacks must never fault or complete one another's tasks, and TWS request-specific errors (such as error `200`) must fail promptly instead of hanging for 30 s.
- **Why resolved IB contracts keep full contract terms.** `ResolveContractAsync` matches options/futures by strike/right/expiry and returns a contract that retains those terms (and caller `IncludeExpired`) so passing the resolved `Contract` to `reqHistoricalData` is consistent with what was matched.

## Open Questions / Next Steps
- Follow-up: run the opt-in live IB suite on TWS with `requireHistoricalData: true` on every PR before merging when TWS is available (CI intentionally excludes `Category=Integration`).
- Follow-up on `main` (pre-existing, exposed by `requireHistoricalData: true`):
  - Adjust the pre-existing `HistoricalCandles_VeryWideRange_ReturnsNonEmptySubset` assertion to IB's duration-based semantics (`"365 D"` on `1 day` bars returns ~365 trading-day bars, so oldest candle can precede calendar `from`).
  - Address TWS API warning `2174` (`GetHistoricalCandlesAsync` formats `endDateTime` without timezone suffix; IB warns implied time zones will be removed in a future API release). Changing this affects string APIs on `main` and needs live TWS verification against error `321`.
- Follow-up: share `_contractDetailsPacingGate` in `ResolveContractAsync` and consider bounded caching of `reqContractDetails` / `reqMatchingSymbols` resolutions for high-volume callers.
- Follow-up: add `CanonicalInstrument` support or dedicated underlying-`CanonicalSymbol` overloads to option-chain premium retrieval if callers want typed symbols there.

---

## Solution

### Chosen approach
Two small immutable value records in `OpenQuant.Symbols` plus two additive interfaces and opt-in IB resolution:

- **`CanonicalSymbol`** — `sealed record` `(string root, string? currency = null, string? exchangeMic = null)` with read-only `Root`, `Currency`, `ExchangeMic`. Root is trimmed and uppercased with no internal whitespace; currency is 3 ASCII letters; MIC is 4 letters/digits.
- **`CanonicalInstrument`** — `sealed record` composing `CanonicalSymbol Symbol` with `AssetClass`, `Expiration`, `Strike`, `Right`, `Multiplier`. Also provides a convenience `(string root, AssetClass assetClass = ..., string? currency = ..., ...)` constructor and `Root`/`Currency`/`ExchangeMic` pass-throughs excluded from record equality.
- **Interfaces:**
  - `ISymbolTranslator : IYahooSymbolTranslator, IIbContractTranslator`:
    - `ToYahooSymbol(CanonicalInstrument instrument)`, `FromYahooSymbol(string symbol) -> CanonicalInstrument`
    - `ToIbContract(CanonicalInstrument instrument)`, `FromIbContract(IBApi.Contract contract) -> CanonicalInstrument`
  - `ICanonicalMarketDataProvider : IMarketDataProvider`: `GetHistoricalCandlesAsync`, `GetCandlesAsync`, `GetLatestCandleAsync` taking `CanonicalInstrument` (implemented by `YahooFinanceProvider` and `TwsHistoricalDataProvider` via optional trailing `ISymbolTranslator? translator = null` ctor parameter).
  - `IIbContractResolver`: `ResolveContractAsync(IbConnectionInfo, IBApi.Contract candidate, CancellationToken)` returning `Task<IBApi.Contract>` with a positive `ConId` and preserved contract terms.

### Alternatives considered and why rejected
- **Single `CanonicalSymbol` record with asset class and derivative fields.** *Rejected by user review:* conflates ticker identity with product/contract terms (`CanonicalSymbol.Strike` for options), harder to reason about and reuse as a pure ticker key.
- **Put derivative fields into a magic ticker string (e.g. `"MSFT20270618C200"`).** *Rejected:* requires fragile string concatenation and parsing; loses type safety on `Strike`, `Expiration`, `Right`; encodes OCC quirks rather than provider-neutral structure.
- **Extend `IMarketDataProvider` or `IInteractiveBrokersClient` in place.** *Rejected:* breaks existing implementers and test fakes. Additive child interface (`ICanonicalMarketDataProvider`) and separate resolver interface (`IIbContractResolver`) avoid that breakage.
- **Have `ISymbolTranslator` perform live IB `reqContractDetails` lookups.** *Rejected:* mixes deterministic offline translation with network I/O, makes unit tests non-deterministic, and surprises callers with connection requirements on a symbol mapper.

### Detailed architecture and execution plan links
- Current architecture reference: [`ARCHITECTURE.md`](../../ARCHITECTURE.md) (`## Canonical symbol layer`).
- Task breakdown, validation rules, and mapping tables: [`docs/plans/2026-12-22-canonical-symbol-translator/index.md`](../plans/2026-12-22-canonical-symbol-translator/index.md) and tasks `01`–`05` alongside it.
- User-facing examples and mapping summary: [`README.md`](../../README.md) (`## Canonical Symbols and Instruments`).
