# 03 — Canonical provider APIs

## Goal

Expose `CanonicalInstrument` overloads on both market-data providers via `ICanonicalMarketDataProvider` without breaking `IMarketDataProvider` or existing string-based behavior.

## Acceptance criteria

- `src/OpenQuant.NET/ICanonicalMarketDataProvider.cs` defines `ICanonicalMarketDataProvider : IMarketDataProvider` with the three `CanonicalInstrument` overloads specified in `index.md`.
- `YahooFinanceProvider` implements `ICanonicalMarketDataProvider`:
  - Constructor `YahooFinanceProvider(HttpClient httpClient, Uri? baseUri = null, RetryOptions? retryOptions = null, ISymbolTranslator? translator = null)` (existing call sites compile unchanged; `RetryOptions` is `public sealed record` in `OpenQuant.Infrastructure`).
  - Canonical overloads translate via `_translator.ToYahooSymbol(instrument)` and delegate to the existing string methods.
  - Existing string methods keep their exact current behavior (no translation).
- `TwsHistoricalDataProvider` implements `ICanonicalMarketDataProvider`:
  - Constructor `TwsHistoricalDataProvider(IInteractiveBrokersClient client, IbConnectionInfo connectionInfo, ISymbolTranslator? translator = null, IIbContractResolver? contractResolver = null)`.
  - Canonical `GetHistoricalCandlesAsync` translates via `_translator.ToIbContract(instrument)`. When `contractResolver` is non-null it first resolves an authoritative `ConId` contract via `await _contractResolver.ResolveContractAsync(_connectionInfo, contract, cancellationToken)` (preserving derivative terms from `CanonicalInstrument` / candidate contract), then calls `_client.GetHistoricalCandlesAsync(_connectionInfo, resolvedContract, from, to, cancellationToken)`; when `contractResolver` is null it calls `_client.GetHistoricalCandlesAsync` directly with the translated contract.
  - Canonical `GetCandlesAsync` and `GetLatestCandleAsync` delegate through the same canonical `GetHistoricalCandlesAsync`, so they also use `contractResolver` when injected. Existing string methods never call `contractResolver` or `_translator`.
  - Canonical `GetCandlesAsync` and `GetLatestCandleAsync` reuse the same calendar-day buffer (1.3x + 5) and 2-hour lookback logic as the string versions, without duplicating logic (extract a private helper taking a range-fetch delegate).
  - Existing string methods and `BuildContract` remain unchanged.
- Null `translator` argument explicitly falls back to `DefaultSymbolTranslator.Instance`; a supplied custom translator is used for canonical calls only.
- `cancellationToken = default` overloads validate `instrument` with `ArgumentNullException.ThrowIfNull(instrument)` and validate `count` on `GetCandlesAsync` with `ArgumentOutOfRangeException.ThrowIfLessThan(count, 1)` (matching the `count` rule of the string versions); string overloads keep `ArgumentException.ThrowIfNullOrWhiteSpace(symbol)`.
- Unit tests verify canonical calls pass the translated ticker/contract to the underlying `HttpMessageHandler` / fake `IInteractiveBrokersClient`, and that custom translators are honored.
- All public types and members have XML documentation; build has 0 warnings, 0 errors.

## Files/areas to change

- `src/OpenQuant.NET/ICanonicalMarketDataProvider.cs` (new)
- `src/OpenQuant.NET/Providers/YahooFinance/YahooFinanceProvider.cs`
- `src/OpenQuant.NET/Providers/InteractiveBrokers/TwsHistoricalDataProvider.cs`
- `tests/OpenQuant.NET.Tests/Providers/YahooFinance/YahooFinanceProviderTests.cs`
- `tests/OpenQuant.NET.Tests/Providers/InteractiveBrokers/TwsHistoricalDataProviderTests.cs`

## Architecture impact

Adds the `ICanonicalMarketDataProvider` interface and injects `ISymbolTranslator` into both providers, as documented in `ARCHITECTURE.md` ("Canonical symbol layer", "Dependency direction").

## Dependencies and order

- Depends on: T01 types and T02 translator interfaces/rules (compile-time). Can be authored in parallel against the locked contract in `index.md`.
- Blocks: T04, T05.
- Sequence: 3.

## Verification/tests

- `dotnet build -c Debug`
- `dotnet test tests/OpenQuant.NET.Tests --no-build --filter "FullyQualifiedName~YahooFinanceProviderTests|FullyQualifiedName~TwsHistoricalDataProviderTests"`
- `dotnet test -c Debug --filter "Category!=Integration"` (all 276 existing tests still pass plus new ones).

## Risks and rollback

- Risk: adding an optional constructor parameter breaks binary compatibility for compiled consumers (source compatibility is preserved). Accepted for this pre-1.0 library; documented in README migration note.
- Risk: duplicating count/latest logic leads to divergence. Mitigation: shared private helper.
- Rollback: revert the two provider files and delete `ICanonicalMarketDataProvider.cs` and added tests.

## Estimate/size

M

## Milestone mapping

M2 — Provider integration
