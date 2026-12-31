# Retrieve Option Premium Prices

## Description
Retrieve the **current option premium prices** (bid, ask, last) for each available strike price of a given stock symbol. The data should be obtainable for a specific expiry or for **all expiries**. The implementation will operate in **both the Interactive Brokers client and the Yahoo Finance client** already present in the library.

## Goals and Success Metrics
- Enable a trading algorithm to **find the next best investment** and **evaluate the current market value of a portfolio** using up‑to‑date option price data.
- Provide data to **individual analysts**, **down‑stream systems**, and **dashboards**.
- **Full test coverage** (unit + integration) with **all tests passing** in the CI pipeline.
- **Performance target**: API call latency should be **request time + ≤ 50 ms**.

## Audience
- Individual analysts performing ad‑hoc option analysis.
- Down‑stream services or systems that consume option price feeds.
- Dashboard visualisations showing live option premiums.

## Constraints and Non‑Goals
- **Performance**: Retrieval must be reasonably fast (≤ 50 ms overhead beyond the underlying API response time).
- **Scope limited to data retrieval only** – no analytical logic, no “next‑best‑investment” calculation, no persistence of historical data, no charting/UI, and no support for brokers other than **Interactive Brokers** and **Yahoo Finance** unless added later.

## Assumptions
- Implementation will be in **C#/.NET**, consistent with the existing codebase.
- Valid API credentials / connectivity are available for both Interactive Brokers and Yahoo Finance.
- The existing IB and Yahoo Finance client libraries expose the necessary methods to fetch option chains and price quotes.
- Rate limits of the IB and Yahoo Finance APIs are acceptable for the intended request volume.

## Decision Log
- **Devil’s Advocate:** “No special constraints except reasonable performance.” → **Resolution:** Adopt a concrete performance target of *API time + 50 ms*.
- **Devil’s Advocate:** “Everything except data retrieval is out of scope.” → **Resolution:** Clearly listed non‑goals.
- **Devil’s Advocate:** “Specify error handling and security.” → **Resolution:** Added details below in the implementation plan.

## Open Questions / Next Steps
*None – all open items have been resolved.*

## Implementation Details (not part of the artifact, but documented for developers)
- **Exact API** (verified during implementation; the initial brainstorm names were placeholders): IB — `reqSecDefOptParams` → `reqContractDetails` (per option parameter) → `reqMktData` snapshot per in-scope contract (completed by `tickPrice`/`tickSnapshotEnd`); Yahoo — `GET /v7/finance/options/{symbol}` with cookie + crumb auth.
- **Error handling**: Implement retries with exponential back‑off when a failure does not include a `Retry-After` header, respecting a configurable maximum retry count.
- **Security**: Follow each API’s required authentication mechanism (environment variables, secret store, or OAuth as appropriate).

## Council Sign‑off
- **Brainstormer:** ✅
- **Devil’s Advocate:** ✅

---

## Solution

### Chosen approach

**Approach A — a new unified `IOptionsProvider` interface implemented by both the Interactive Brokers and Yahoo Finance clients.**

A single, minimal contract exposes option premium retrieval to callers regardless of which broker/data source is configured:

```csharp
public interface IOptionsProvider
{
    /// <summary>
    /// Returns current bid/ask/last for the available option contracts of <paramref name="symbol"/>,
    /// narrowed by <paramref name="scope"/> (strike range, expiry-days window, and side).
    /// A null <paramref name="scope"/> returns all expiries, all strikes, and both sides.
    /// </summary>
    Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(
        string symbol,
        OptionScope? scope = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Optional scoping for <see cref="IOptionsProvider.GetOptionPricesAsync"/>.</summary>
public sealed record OptionScope
{
    /// <summary>Inclusive lower strike bound, or null for unbounded.</summary>
    public double? MinStrike { get; init; }

    /// <summary>Inclusive upper strike bound, or null for unbounded.</summary>
    public double? MaxStrike { get; init; }

    /// <summary>Minimum days-to-expiry (relative to the current date), or null for no lower bound.</summary>
    public int? MinExpiryDays { get; init; }

    /// <summary>Maximum days-to-expiry (relative to the current date), or null for no upper bound.</summary>
    public int? MaxExpiryDays { get; init; }

    /// <summary>Which sides to return (default both).</summary>
    public OptionRights Right { get; init; } = OptionRights.All;
}

/// <summary>Flags selecting which option sides to retrieve.</summary>
[Flags]
public enum OptionRights
{
    None  = 0,
    Calls = 1,
    Puts  = 2,
    All   = Calls | Puts,
}
```

- **`OptionQuote`** is a new public model in `OpenQuant.NET/Models` — a flat record carrying `Symbol`, `Expiry`, `Strike`, `Right` (call/put), `Bid`, `Ask`, `Last`, and a provider-specific `ContractId` (Yahoo `contractSymbol`, IB `conId`). Each quote carries its own `Expiry`, so the result is a flat list rather than a structure grouped by expiry.
- **Scoping is a filter, not pagination.** The caller narrows the *subset* retrieved (strike range, side, and expiry window) rather than paging through arbitrary chunks. Neither underlying API supports pagination, so exposing pages would be artificial; scoping maps cleanly onto what each API can do (see Trade-offs and Risks).
- **Expiry scoping is a days-to-expiry (DTE) window.** `MinExpiryDays`/`MaxExpiryDays` select expiries by days-to-expiry relative to the current date (e.g. "expiries in the next 5–45 days"). A *specific* expiry is selected by setting `MinExpiryDays == MaxExpiryDays` to that expiry's DTE; a null window includes every expiry. This single mechanism covers both the "specific expiry" and "all expiries" requirements without a redundant second form.
- **`InteractiveBrokersProvider`** implements `IOptionsProvider` in addition to its existing `IPortfolioProvider` role. A new backward-compatible constructor overload accepts `IbConnectionInfo` (host/port/client id) so the provider can open its own connection; the existing constructor remains for callers that supply a pre-connected client.
- **`YahooFinanceProvider`** implements `IOptionsProvider` in addition to its existing `IMarketDataProvider` role, using its existing `HttpClient`.
- **Connection and authentication configuration lives in the provider constructors** (IB: `IbConnectionInfo`; Yahoo: the injected `HttpClient` plus the cookie/crumb flow). Callers never pass credentials per request.
- **Retrieval is a one-shot snapshot**: each call returns the current bid/ask/last and completes. No live streaming, no subscription, no polling loop owned by the library.
- **A shared, generic retry-with-backoff helper** is introduced (no such logic exists in `src` today). It retries on transient failures with exponential backoff; when the response carries a `Retry-After` header the delay is taken from it. The maximum retry count is configurable via a constructor options record. `Retry-After` handling is Yahoo-specific (IB failures surface as API errors, not HTTP headers), but the helper is generic and both providers use it.

### Alternatives considered and why rejected

- **B — per-provider methods, no shared surface.** Add `GetOptionPricesAsync` directly to each provider class with no common interface. *Rejected:* callers cannot program against a single abstraction; every new data source duplicates the call-site pattern; the two implementations drift apart.
- **C — extend `IMarketDataProvider`.** Add the option method to the existing market-data interface. *Rejected:* interface bloat — `IMarketDataProvider` is a candles contract, and forcing option semantics onto it couples two unrelated concerns and forces every existing implementer to touch the interface.
- **D — facade/repository over the providers.** Introduce a new options repository/fade that wraps both providers. *Rejected:* adds a DI layer and an indirection that the current library does not use anywhere; the providers are already the unit of configuration and connection, so a facade is premature.
- **Live streaming / subscription model.** *Rejected by the user:* the stated need is a one-shot snapshot to power a decision and value a portfolio, not a continuous feed.

### Trade-offs

- **Flat list vs. grouped-by-expiry result.** Chosen: flat list where each quote carries its own `Expiry`. *Trade-off:* callers that want a per-expiry view must group in memory; the trade is accepted because it keeps the contract minimal and avoids a nested DTO the caller rarely needs.
- **One method with an optional scope vs. multiple methods.** Chosen: one method, all scoping via an optional `OptionScope`. *Trade-off:* a single method with an optional record is less discoverable than several small methods; accepted because it keeps the surface to one method and the record's named properties are self-documenting.
- **Scoped `OptionScope` record vs. flat optional parameters.** Chosen: a single `OptionScope` record. *Trade-off:* an extra type and a slightly less "positional" call style; accepted because five scoping values as flat optional parameters would be unwieldy at call sites, the record is extensible, and it matches the options-record pattern already used for retry configuration.
- **Days-to-expiry window only vs. a specific expiry date.** Chosen: only the DTE window (`MinExpiryDays`/`MaxExpiryDays`). *Trade-off:* callers must compute days-to-expiry to select a specific expiry (set `MinExpiryDays == MaxExpiryDays`); accepted because it removes a redundant second expiry form and its precedence rule, keeps the scope to a single expiry mechanism, and the date arithmetic is trivial and deterministic.
- **Shared generic retry helper vs. per-provider retry.** Chosen: one shared helper. *Trade-off:* the helper must be generic enough to serve both an HTTP client and a callback-based IB client; accepted because the backoff/retry-count policy is identical and a single implementation is easier to test.
- **Provider-owned connection (IB ctor takes `IbConnectionInfo`) vs. caller-managed connection.** Chosen: provider owns the connection via a new ctor overload. *Trade-off:* the provider now has connection lifecycle responsibility; accepted because it matches how the Yahoo provider already owns its `HttpClient`, and the existing ctor is preserved for callers who manage the socket themselves.

### Risks and mitigations

- **IB option-chain flow is multi-step and callback-driven** (`reqSecDefOptParams` → option-parameter callbacks → `reqContractDetails` → `reqMktData` snapshot per contract → `tickPrice` callbacks → `cancelMktData`). *Mitigation:* extend `EWrapperImpl` with the new request/callback pairs following the existing `RequestXxxAsync`/`AbandonXxxRequest`/`FailXxx` pattern; snapshot-only market data keeps the flow bounded and deterministic; integration tests against a live TWS/IB Gateway cover the real callback sequence.
- **Yahoo v7 options endpoint requires cookie + crumb auth** and can return 401. *Mitigation:* implement the verified cookie (`fc.yahoo.com`) + crumb (`v1/test/getcrumb`) flow, then `GET .../v7/finance/options/{symbol}?crumb={crumb}`; refresh the crumb on a 401; unit tests mock the `HttpClient` and integration tests hit the live endpoint.
- **Transient failures and rate limits on both APIs.** *Mitigation:* the shared retry helper with exponential backoff and a configurable max retry count; `Retry-After` honoured when present (Yahoo); IB transient errors retried per the same policy.
- **Performance target (API time + ≤ 50 ms overhead).** *Mitigation:* the 50 ms budget is library orchestration overhead only, not network round-trips; the flat-list mapping and retry helper are allocation-light and non-blocking; no extra round-trips are introduced beyond what each API requires. Scoping directly reduces the dominant IB latency cost — fewer strikes/sides/expiries means fewer `reqMktData` snapshot calls — while Yahoo pays a single request regardless and filters in memory.
- **Expiry-days window depends on the current date.** *Mitigation:* days-to-expiry (DTE) is computed at retrieval time from each API's expiry dates and the current date; the window is inclusive on both ends; with `MinExpiryDays` ≥ 0, past/expired expiries are naturally excluded. An injectable clock is used so DTE filtering is deterministic in unit tests.
- **IB snapshot market data may not return a tick for a field that is not currently quoted** (e.g. a stale or illiquid strike). *Mitigation:* `OptionQuote` fields are nullable; a missing tick is represented as `null` rather than a fabricated value, and the provider does not throw for an individual missing field.
- **Public API surface growth.** *Mitigation:* `IOptionsProvider` and `OptionQuote` are additive; the new IB ctor overload is backward-compatible; existing interfaces and members are untouched.

### High-level steps or components

Enough to plan from; not an implementation.

1. **Models.** Add `OptionQuote` (public record), an `OptionRight` enum (Call/Put), the `OptionScope` record (MinStrike, MaxStrike, MinExpiryDays, MaxExpiryDays, Right), and the `OptionRights` flags enum (None/Calls/Puts/All) under `OpenQuant.NET/Models`.
2. **Interface.** Add `IOptionsProvider` in the `OpenQuant` namespace as a sibling of `IMarketDataProvider`, with `GetOptionPricesAsync(string symbol, OptionScope? scope = null, CancellationToken ct = default)`.
3. **Retry helper.** Add a shared generic retry-with-backoff utility (exponential backoff, optional `Retry-After`, configurable max attempts) under a common internal location both providers can use.
4. **IB low-level client.** Extend `IInteractiveBrokersClient`/`InteractiveBrokersClient` with `GetOptionPricesAsync(IbConnectionInfo, symbol, OptionScope?, ct)`; extend `EWrapperImpl` with the option-parameter, contract-details, and snapshot-market-data request/callback pairs. Apply the scope *before* requesting market data: filter expiries (DTE window), strikes (range), and sides so only in-scope contracts get `reqMktData` snapshots.
5. **IB provider.** Add a backward-compatible `InteractiveBrokersProvider` ctor overload holding `IbConnectionInfo`; implement `IOptionsProvider` by delegating the scope to the client.
6. **Yahoo DTOs.** Add internal option-chain DTOs (`[JsonPropertyName]` records) under `Providers/YahooFinance/Dto` matching the verified v7 JSON shape.
7. **Yahoo provider.** Implement `IOptionsProvider` on `YahooFinanceProvider`: cookie+crumb acquisition, `v7/finance/options/{symbol}?crumb=`, then apply the scope as an in-memory filter (DTE window, strike range, side) before mapping to `OptionQuote`; crumb refresh on 401; retry helper.
8. **Unit tests.** IB: `InteractiveBrokersClientTests`, `EWrapperImplTests`, `InteractiveBrokersProviderTests` patterns for the new methods and callbacks, including scope filtering (strike range, side, DTE window with an injectable clock). Yahoo: `YahooFinanceProviderTests` patterns with a mocked `HttpClient` and JSON constants, including the crumb flow, retry behaviour, and scope filtering.
9. **Integration tests.** IB: extend the `IbIntegration*` fixture for a live option-chain snapshot with a scope. Yahoo: extend `YahooFinanceProviderIntegrationTests` for the live v7 endpoint with a scope.
10. **Verification.** Build, run the full unit + integration suite, and confirm the 50 ms overhead budget is met by the orchestration path.

### Assumptions

- **A1.** IB connection info (host/port/client id) is supplied to the provider via a new constructor overload; the existing constructor is preserved.
- **A2.** One shared generic retry helper serves both providers; `Retry-After` handling is Yahoo-only because IB failures are not HTTP responses.
- **A3.** The result carries bid/ask/last plus a provider-specific contract id (Yahoo `contractSymbol`, IB `conId`); volume and open interest are out of scope.
- **A4.** A single method with an optional `OptionScope` record covers all-expiries and scoped (strike range / side / expiry-days window) retrieval; a null scope returns everything. A specific expiry is selected by setting `MinExpiryDays == MaxExpiryDays` to that expiry's days-to-expiry.
- **A5.** Retry configuration (max attempts, backoff) is provided via a constructor options record.
- **A6.** The 50 ms performance budget applies to library orchestration overhead only, not network round-trips.
- **A7.** IBApi 9.79.1 surface is as verified by reflection: `TickType` is a static class of int constants (BID=1, ASK=2, LAST=4); `EClientSocket.BaseType` is `IBApi.EClient`; snapshot-only `reqMktData` is the data-acquisition mode.
- **A8.** Scoping is a filter, not pagination; neither underlying API supports pagination, so no page parameters are exposed. For IB, scoping reduces the number of `reqMktData` snapshot calls (server-side reduction); for Yahoo, scoping is applied as an in-memory filter on the single response.
- **A9.** Days-to-expiry (DTE) is computed relative to the current date at retrieval time; the expiry-days window is inclusive on both ends; a specific expiry is selected by setting `MinExpiryDays == MaxExpiryDays` to that expiry's DTE, and a null window includes every expiry.

### Decision log

- **Devil’s Advocate:** “A shared interface forces both providers to expose the same method even though their underlying flows differ.” → **Resolution:** The interface is intentionally minimal (one method); the differing flows are fully encapsulated behind it, which is the point of the abstraction.
- **Devil’s Advocate:** “A flat list makes per-expiry consumption awkward.” → **Resolution:** Accepted; each quote carries its own `Expiry`, and grouping in memory is trivial. A nested DTO was rejected as speculative complexity.
- **Devil’s Advocate:** “A single method with a nullable expiry is a hidden branch and a source of bugs.” → **Resolution:** Scoping is now an optional `OptionScope` record; a null scope is a small, documented “return everything” branch. The alternative (multiple methods) was considered and rejected to keep the surface to one method.
- **Devil’s Advocate:** “One retry helper cannot serve both an HTTP client and a callback-based client.” → **Resolution:** The helper is generic over a delegate and a retry policy; the IB and Yahoo call sites adapt their failure detection to it. Backoff and max-attempt policy are identical, so a single implementation is justified.
- **Devil’s Advocate:** “Having the IB provider own the connection changes its lifecycle responsibilities and could break existing callers.” → **Resolution:** A new backward-compatible ctor overload is added; the existing constructor is untouched, so existing callers are unaffected.
- **Devil’s Advocate:** “IB snapshot market data may not return a tick for a field, which could produce misleading zeros.” → **Resolution:** `OptionQuote` fields are nullable; a missing tick is `null`, never a fabricated zero, and the provider does not throw for a single missing field.
- **Devil’s Advocate:** “The 50 ms target is ambiguous — does it include network time?” → **Resolution:** Confirmed as library orchestration overhead only, not network round-trips; documented as assumption A6.
- **Devil’s Advocate:** “Given the amount of data to be retrieved, shouldn’t the interface support pagination?” → **Resolution:** No. Neither underlying API supports pagination — Yahoo returns the whole chain in a single response and IB’s callback flow is aggregated by the library — so page boundaries would be artificial. The real volume concern is IB fetch latency, which is addressed by scoping (fewer `reqMktData` snapshot calls) and internal efficiency, not paging. Scoping parameters (strike range, side, expiry-days window) were added instead; documented as assumption A8.
- **Devil’s Advocate:** “Five scoping values as flat optional parameters is unwieldy at call sites and hard to extend.” → **Resolution:** Aggregated into a single optional `OptionScope` record with named properties; consistent with the options-record pattern used for retry configuration and more extensible than five optional parameters.
- **Devil’s Advocate:** “Removing the specific expiry date loses the ability to request a single expiry, which was part of the original requirement.” → **Resolution:** A specific expiry is still selectable by setting `MinExpiryDays == MaxExpiryDays` to that expiry's days-to-expiry; the DTE window is the single expiry mechanism, which removes a redundant second form and its precedence rule while preserving both the "specific expiry" and "all expiries" cases.

### Open questions / next steps

- **Next step:** produce an implementation plan from this solution (load `implementation-planning` with the solution artifact path).
- No unresolved design questions remain; all open items from the idea document were resolved during brainstorming.

### Council sign-off

- **Brainstormer:** ✅ — the chosen approach is feasible, minimal, and consistent with the existing codebase.
- **Devil’s Advocate:** ✅ — all raised risks have documented mitigations; no remaining contradictions.
