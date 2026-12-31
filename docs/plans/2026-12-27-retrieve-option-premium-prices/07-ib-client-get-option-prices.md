# Task 7: IB client `GetOptionPricesAsync`

- **Milestone:** M3 — Interactive Brokers
- **Size:** M
- **Dependencies:** Tasks 1, 2, 6
- **Status:** ✅ Complete (2026-12-30) — code implemented by coder subagent; orchestrator verified line-by-line, fixed the concurrency bug (semaphore slot was acquired *after* issuing the snapshot request — now acquired before, so at most `MaxConcurrentSnapshots` are in flight), replaced a hardcoded `new RetryOptions()` with an internal `RetryOptions` property seam, and applied the canonical `Dispose()`/`Dispose(bool)` pattern (S3881) plus the SA1202 member reordering required by unsealing the class. Tests added by orchestrator: 7 scenarios in `InteractiveBrokersClientTests.cs` via a nested `FakeIbClient : InteractiveBrokersClient` (the `EClientSocket` request methods are non-virtual on abstract base `EClient`, so a fake socket is impossible — the seam is the unsealed client with `internal virtual` primitives; see "Verification / tests" below). Verified: `dotnet build OpenQuant.NET.slnx` clean (0 warnings, 0 errors); unit-only suite (`Category!=Integration`) 359 passed / 0 failed (was 352); full suite 380 total = 363 passed / 3 failed (pre-existing Yahoo live-integration HTTP 429, environmental) / 14 skipped (opt-in IB integration).

> **Live TWS verification update (2026-12-31, decision D16):** running against real TWS refined this flow beyond the original spec bullets below:
> - `EnsureConnectedAsync`: `RunReader` uses its own `_runSignal` separate from the signal owned by `EClientSocket` (sync `eConnect` internal handshake loop) — sharing one single-flag `EReaderMonitorSignal` deadlocked `eConnect` against live TWS. `CleanupFailedConnection` disconnects unconditionally.
> - Underlying `ConId` is resolved first via STK `reqContractDetails` (`reqSecDefOptParams` rejects `conId = 0` with error 321); error `200` on underlying lookup returns empty without retry; `200` and `321` are non-transient in `IsTransientError`.
> - Enumeration is **per `(parameter, expiry)`** using `param.expirations` pre-filtered by DTE (SMART parameter preferred when available; partial contracts carry `TradingClass`, `Multiplier`, `LastTradeDateOrContractMonth`, currency wildcard; `ConId`-deduplicated), paced ≥ `ContractDetailsMinInterval` (default 1100 ms) start-to-start — TWS ignores empty-expiry OPT `reqContractDetails` and soft-throttles bursts for ~60 s.
> - `OptionRights.None` (or `Right` flags with no side bits) returns empty immediately; `OptionSnapshotMarketDataType` (`int?` public property on client and provider) sends `reqMarketDataType` before snapshots; delayed tick fields `66`/`67`/`68` are mapped, `-1` prices ignored, `354`/`10091` informational.

## Goal

Add `GetOptionPricesAsync(IbConnectionInfo, string symbol, OptionScope?,
CancellationToken)` to `IInteractiveBrokersClient` / `InteractiveBrokersClient`
implementing the full option chain flow over the TWS API, with scoping applied
*before* market-data requests (decision D6) and retry via the shared helper
(decision D7).

## Acceptance criteria

1. `IInteractiveBrokersClient` gains:
   ```csharp
   Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(
       IbConnectionInfo connectionInfo,
       string symbol,
       OptionScope? scope,
       CancellationToken cancellationToken);
   ```
2. `InteractiveBrokersClient` implements it following the existing method
   pattern (`ThrowIfDisposed` → `EnsureConnectedAsync` → `NextRequestId()` →
   wrapper request → `Send(...)` → await):
   - **Enumerate contracts:** build a partial option `Contract`
     (`SecType = "OPT"`, `Symbol`, `Currency = "USD"`, `Exchange = <exchange
     from the option-parameter response>`) for each parameter from the
     `reqSecDefOptParams` result. (Deviation, accepted: the partial contract
     does not set `Multiplier = "1"` — TWS resolves it; no SMART fallback is
     needed because an empty parameter list short-circuits to an empty
     result.) Details requests are issued **sequentially** — one
     `RequestOptionContractDetailsAsync(partialContract, ct)` per parameter,
     awaited before the next — because the virtual primitive is per-request
     (see "Verification / tests"); each primitive abandons its own request in
     a `finally`, so the old abandon-all-on-cancellation machinery is not
     needed. A non-cancellation failure of one parameter's details request
     skips that parameter (`continue`); a cancellation rethrows
     `OperationCanceledException`.
   - **Scope filter:** from the returned `ContractDetails` list, keep contracts
     whose DTE (shared `ExpiryDays.DaysToExpiry` — calendar-day difference,
     0 = expires today, injectable clock — decision D10) is within
     `MinExpiryDays`/`MaxExpiryDays`, whose `Strike` is within
     `MinStrike`/`MaxStrike`, and whose right matches `scope.Right`. Contracts
     whose expiry cannot be parsed or whose right is neither "C" nor "P"
     (null-safe) are always skipped, regardless of scope — no sentinel quotes
     (council review fix, 2026-12-31). A null scope keeps everything. Results
     are sorted with the shared `OptionQuoteComparer` (expiry → strike →
     right) before return.
   - **Snapshot prices:** for each in-scope contract, acquire a semaphore
     slot **before** issuing the request (so at most `MaxConcurrentSnapshots`
     snapshots are in flight at any time), allocate a request id, and call
     the internal virtual primitive `RequestOptionSnapshotAsync(reqId,
     contract, ct)`, which wraps `_wrapper.RequestSnapshotMktDataAsync(reqId)`
     + `Send(() => _socket.reqMktData(reqId, contract, string.Empty, true,
     false, null))` + `AbandonSnapshotMktDataRequest(reqId)` in `finally`.
     **Correction to the original spec:** the snapshot flag must be `true` —
     with `snapshot = false` this would be a live subscription and
     `tickSnapshotEnd` (the deterministic completion in `opentws.ibapi`)
     would never fire. There is no explicit `cancelMktData` send: the
     `AbandonSnapshotMktDataRequest` in the primitive's `finally` handles
     completion/cleanup. Snapshot requests for different contracts run
     **concurrently** (bounded parallelism — `SemaphoreSlim` with an internal
     `MaxConcurrentSnapshots` property, default 8, read per call so tests can
     set 1) to keep total latency low. A per-contract snapshot failure is
     tolerated: `RequestOptionSnapshotWithToleranceAsync` maps success to an
     `OptionQuote` via `MapToQuote`, rethrows `OperationCanceledException`
     when the token is cancelled, and logs to the console + returns `null`
     (contract skipped) for any other exception.
   - **Mapping:** each in-scope contract →
     `new OptionQuote(symbol, conId.ToString(), strike, expiry, right, bid,
     ask, last)`. `conId` is the `ContractDetails.ConId` (decision: provider
     id is the numeric conId as a string). A contract whose snapshot fails with
     a per-request error is skipped with a warning-level log (do not fail the
     whole call for one bad contract — document this behaviour in the method
     XML docs).
   - **Retry (decision D7):** the whole enumeration + snapshot sequence is
     wrapped in `Retry.RunAsync` with `isTransient` = `IsTransientError` =
     `OperationCanceledException | TimeoutException | InvalidOperationException
     | AggregateException` and `retryAfterProvider = null` (IB has no
     `Retry-After` — assumption A2). `InvalidOperationException` is
     intentional: `EWrapperImpl.error` surfaces IB errors as
     `InvalidOperationException` and `EnsureConnectedAsync` throws it on
     connect timeout — both are transient-retry-worthy. The policy comes from
     an internal `RetryOptions` property seam (default `new RetryOptions()`),
     not a hardcoded instance.
   - **Cancellation:** `cancellationToken` is observed at every await point.
     Each primitive abandons its own wrapper request in a `finally`
     (`AbandonOptionParametersRequest` / `AbandonContractDetailsRequest` /
     `AbandonSnapshotMktDataRequest`), so nothing leaks on cancellation.
     `OperationCanceledException` is rethrown as-is at the details loop and in
     the snapshot tolerance wrapper when the token is cancelled, and
     `Retry.RunAsync` rethrows without retrying when
     `cancellationToken.IsCancellationRequested`.
   - **Empty result:** a symbol with no option contracts (empty parameters or
     TWS error 200, non-transient — no retry) returns an empty list.
3. The injectable clock (internal property `Func<DateTime> Now`, default
   `DateTime.UtcNow`) lives on the client (not the provider), since DTE
   filtering happens here.
4. `OptionScope` validation (null/empty symbol → `ArgumentException`) matches
   the existing client validation style.

## Files / areas

- Modified: `src/OpenQuant.NET/Providers/InteractiveBrokers/IInteractiveBrokersClient.cs`.
- Modified: `src/OpenQuant.NET/Providers/InteractiveBrokers/InteractiveBrokersClient.cs`.
- Extended: `tests/OpenQuant.NET.Tests/Providers/InteractiveBrokers/InteractiveBrokersClientTests.cs`.

## Architecture impact

`ARCHITECTURE.md` → "Provider architecture → Interactive Brokers": the client
method and its flow (option parameters → contract details → scoped snapshot
mktData, completed by `tickSnapshotEnd`) are as documented. The client is the
only layer that touches the TWS socket for options; the provider (Task 8)
stays a thin delegate. Unsealing the client for the `internal virtual` test
seams is a testability detail, not an architecture change (the public surface
is unchanged apart from the new method).

## Dependencies and order

M3, after Task 1 (models), Task 2 (retry helper), Task 6 (wrapper pairs).
Prerequisite for Task 8. Runs in parallel with the Yahoo track.

## Verification / tests

**Test seam (as implemented).** A fake `EClientSocket` is impossible: all
request methods (`reqSecDefOptParams`, `reqContractDetails`, `reqMktData`,
`cancelMktData`) are **non-virtual** on the abstract base `EClient`
(reflection-verified), so a socket subclass cannot intercept them. The seam is
therefore at the client level: `InteractiveBrokersClient` is **unsealed** and
exposes `internal virtual` primitives — `EnsureConnectedAsync`,
`RequestOptionParametersAsync`, `RequestOptionContractDetailsAsync`,
`RequestOptionSnapshotAsync` — plus internal property seams `Now`,
`MaxConcurrentSnapshots`, and `RetryOptions`. `RequestOptionSnapshotAsync`
returns the raw `OptionSnapshot` and throws on failure; the non-virtual
`RequestOptionSnapshotWithToleranceAsync` wraps it (map / OCE-rethrow /
log+null) so unit tests exercise the real `MapToQuote` and the real
exception→null tolerance. Tests use a nested `private sealed class
FakeIbClient : InteractiveBrokersClient` (repo pattern, cf.
`FakeHttpMessageHandler`) overriding the four primitives with in-memory data
and request counters; the inherited ctor's background reader thread is inert
because `EnsureConnectedAsync` is overridden (no connection is ever made).

**Scenarios implemented** (all in `InteractiveBrokersClientTests`, clock pinned
via `client.Now` for DTE determinism):

1. Happy path: 6 contracts across DTE/strike/right boundaries → scope
   (DTE 3–3, strike 100–110, calls) → exactly 3 snapshot requests, 3 quotes
   with correct `ContractId` (conId string), `Strike`, `Expiry`, `Right`, and
   tick values.
2. Scope applied before snapshots: 4 contracts, DTE window 3–3 → exactly 2
   snapshot requests (< 4 total details), 2 quotes.
3. Empty option parameters (empty list or error 200 path) → empty result, 0 details and 0
   snapshot requests (details/snapshot fakes throw if invoked).
4. One snapshot fails (fake throws for one contract) → that contract is
   skipped via the real tolerance wrapper, the other two quotes are present.
5. Transient failure on enumeration: fake `RequestOptionParametersAsync`
   throws `TimeoutException` twice, then succeeds → 3 attempts and the exact
   default back-off delay sequence (250 ms, 500 ms) captured via the
   `Retry.DelayFunc` seam.
6. Cancellation mid-flow (fake parameters request completes only on
   cancellation) → `OperationCanceledException` (as `TaskCanceledException`)
   propagates as-is, not swallowed or retried.
7. Concurrency: `MaxConcurrentSnapshots = 1` with 4 contracts, fake snapshot
   awaits a short delay while tracking in-flight count → max in-flight is
   exactly 1 (all 4 quotes still returned).

**Test independence:** scenarios 5 and 6 mutate the static `Retry.DelayFunc`
seam, shared with `RetryTests` and `YahooFinanceProviderTests`; all three
classes carry `[Collection("RetryDelaySeam")]` so xunit serializes them.

- `dotnet build OpenQuant.NET.slnx` clean; `dotnet test OpenQuant.NET.slnx
  --filter "Category!=Integration"` — all pass (359 passed / 0 failed, up
  from 352).

## Risks / rollback

- **Risk:** the partial-contract `reqContractDetails` call returns contracts
  beyond the intended universe (e.g. all exchanges). *Mitigation:* filter by
  the exchange from the option-parameter response; verify against live TWS in
  Task 9; document the fallback.
- **Risk:** many concurrent `reqMktData` calls hit TWS rate limits.
  *Mitigation:* bounded parallelism (default 8); retry helper covers transient
  failures; the bound is tunable.
- **Risk:** `conId` is 0 for some contract details responses. *Mitigation:*
  treat `ConId == 0` as an invalid contract and skip it (defensive).
- **Rollback:** revert the client and interface files; Task 6's wrapper pairs
  may remain unused without harm, or be removed together.
