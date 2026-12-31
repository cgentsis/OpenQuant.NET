# Task 4: Yahoo provider `IOptionsProvider` implementation

- **Milestone:** M2 — Yahoo Finance
- **Size:** M
- **Dependencies:** Tasks 1, 2, 3
- **Status:** ✅ Complete (2026-12-30) — implemented by coder subagent; orchestrator fixed three spec deviations and re-verified: `dotnet build` clean (0 warnings, 0 errors), `dotnet test` 321 passed / 0 failed / 14 skipped (opt-in IB integration), two consecutive runs. Deviations fixed by orchestrator: (1) `IsTransient`/`ParseRetryAfter` now inspect the failed response (`.NET 11` `HttpRequestException` has no `Response` property — the subagent's original claim was correct; the summary note was wrong), carried via new internal `OptionsRequestException : HttpRequestException` (`Providers/YahooFinance/OptionsRequestException.cs`) thrown by `FetchOptionChainAsync` with the response; (2) `FetchOptionChainAsync` disposes the response in `try/finally` and the 401-refresh path disposes the first response before re-issuing; (3) `ProcessContracts` takes nullable `entryExpiry` + `now` and resolves per-contract expiry from `LastTradeDate` (unix seconds) when the entry-level `ExpirationDate` is absent, with the DTE filter applied per contract. Tests: 429 test now asserts the `Retry-After: 2` header delay (2 s) instead of default backoff; 401-twice test uses `ThrowsAnyAsync<HttpRequestException>` (xUnit `ThrowsAsync` asserts exact type); new `GetOptionPricesAsync_MissingEntryExpiry_UsesContractLastTradeDateFallback` test with `FallbackExpiryOptionsJson` fixture. `ARCHITECTURE.md` Yahoo section updated with the exception detail.

## Goal

Implement `IOptionsProvider` on `YahooFinanceProvider`: cookie + crumb
acquisition, the v7 options request, crumb refresh on 401, retry via the shared
helper, and the in-memory `OptionScope` filter (decision D6: Yahoo filters its
single response in memory).

## Acceptance criteria

> Post-review note (2026-12-31): Yahoo requires a browser User-Agent on cookie/crumb/options requests (otherwise HTTP 429), and entry-level expirationDate is numeric (Unix seconds), with per-contract expiry in "expiration". Both are now implemented.

1. `YahooFinanceProvider` declares `: IMarketDataProvider, IOptionsProvider`.
2. Constructor: the existing `(HttpClient httpClient, Uri? baseUri = null)`
   ctor is preserved and gains one optional trailing parameter:
   `(HttpClient httpClient, Uri? baseUri = null, RetryOptions? retryOptions = null)`.
   The stored `RetryOptions` defaults to `new RetryOptions()` when null.
   Existing call sites compile unchanged.
3. Injectable clock (decision D10): an internal `Func<DateTime> _now`
   (default `DateTime.UtcNow`) with an internal setter/property so unit tests
   can pin "today" for DTE assertions. The public ctor surface is unchanged
   beyond the optional `retryOptions` parameter.
4. `GetOptionPricesAsync(string symbol, OptionScope? scope, CancellationToken ct)`:
   - Validates `symbol` (null/empty → `ArgumentException`), consistent with the
     provider's existing validation style.
   - **Auth flow:** `GET https://fc.yahoo.com` (expect a 404 — the point is the
     set-cookie), then `GET {baseUri}/v1/test/getcrumb` with the cookie to
     obtain the crumb (plain-text body).
   - **Request:** `GET {baseUri}/v7/finance/options/{symbol}?crumb={crumb}`;
     deserialize into `YahooOptionChainResponse`.
   - **401 handling:** on a 401 response, refresh cookie + crumb once and
     re-issue the options request; a second 401 propagates as
     `HttpRequestException` (or the provider's existing HTTP error exception
     type — match existing behaviour).
   - **Retry (decision D7):** the whole auth + request sequence is wrapped in
     `Retry.RunAsync` with:
     - `isTransient`: `HttpRequestException` (including connection failures)
       and HTTP status 429 or 5xx.
     - `retryAfterProvider`: parses the `Retry-After` header (seconds or HTTP
       date) from the failed `HttpResponseMessage` when available; `null`
       otherwise.
   - **Scope filter (in memory):** from `optionChain.result[0].options[]`,
     for each expiry entry: compute DTE = `(expiryDate.Date - now.Date).Days`
      (entry-level `ExpirationDate` Unix seconds; when absent, per-contract `Expiration` Unix seconds, then last-resort `LastTradeDate`), keep the expiry when
     `MinExpiryDays`/`MaxExpiryDays` (both inclusive) allow it (null bound =
     unbounded); within kept expiries, keep calls when
     `scope.Right.HasFlag(OptionRights.Calls)` and puts when
     `scope.Right.HasFlag(OptionRights.Puts)`; keep a contract when
     `MinStrike`/`MaxStrike` (both inclusive) allow its strike. A null scope
     keeps everything.
   - **Mapping:** each kept contract →
     `new OptionQuote(symbol, contractSymbol, strike, expiry, right, bid, ask,
     lastPrice)`. A contract with a null `contractSymbol` or null `strike` is
     skipped (defensive; the live API always supplies both). Results are sorted
     by expiry → strike → right (shared `OptionQuoteComparer`; Call before Put)
     before return. `Bid`/`Ask`/
     `Last` map through as-is (null stays null — decision D9).
   - Returns `IReadOnlyList<OptionQuote>`; an empty chain (no `result`, or all
     filtered out) returns an empty list, not an exception.
5. No new public members other than the interface implementation and the
   optional ctor parameter.

## Files / areas

- Modified: `src/OpenQuant.NET/Providers/YahooFinance/YahooFinanceProvider.cs`.
- Modified/extended:
  `tests/OpenQuant.NET.Tests/Providers/YahooFinance/YahooFinanceProviderTests.cs`
  (add the new test class or section for options — follow the existing
  mocked-`HttpClient` pattern).

## Architecture impact

`ARCHITECTURE.md` → "Provider architecture → Yahoo Finance": the provider now
implements `IOptionsProvider`; the v7 flow, 401 refresh, and in-memory scoping
are as documented there. The optional `retryOptions` ctor parameter is the
A5/D7 configuration seam.

## Dependencies and order

M2, after Tasks 1 (models/interface), 2 (retry helper), 3 (DTOs). Prerequisite
for Task 5.

## Verification / tests

Unit tests (mocked `HttpClient` handler returning canned responses + JSON
constants, pinned internal clock):

- Happy path: full chain returned, mapped to `OptionQuote`s with correct
  `Symbol`, `ContractId`, `Strike`, `Expiry`, `Right`, `Bid`/`Ask`/`Last`.
- Auth sequence: cookie request → crumb request → options request, in order,
  with the crumb query parameter present.
- 401 → cookie + crumb refreshed once, request re-issued, success.
- 401 twice → exception propagates.
- Retry: 429 with `Retry-After` header → retried after the header delay
  (assert attempt count and that the delay honoured the header via a small
  delay); 500 → retried with computed backoff; transient then success.
- Scope filtering:
  - DTE window (inclusive bounds; specific expiry via `Min == Max`; null
    window keeps all) with a pinned clock.
  - Strike range (inclusive).
  - Side: calls only, puts only, both.
  - Combined scope.
- Null/absent fields: contract with null `lastPrice` → `Last` is null; empty
  `result` → empty list.
- Invalid symbol (null/empty) → `ArgumentException`.
- Cancellation token observed (request not issued when already cancelled).

- `dotnet build` clean; `dotnet test` — all pass.

## Risks / rollback

- **Risk:** cookie/crumb flow is fragile to Yahoo changes. *Mitigation:*
  isolated behind the provider's request path; integration test (Task 5)
  verifies against the live endpoint; 401 refresh covers crumb expiry.
- **Risk:** retrying the whole auth sequence doubles latency on transient
  failure. *Mitigation:* accepted — correctness over latency; backoff keeps
  attempts bounded.
- **Rollback:** revert `YahooFinanceProvider.cs` to its pre-task state (the
  class returns to `IMarketDataProvider` only); DTOs from Task 3 may remain
  unused without harm, or be removed together.
