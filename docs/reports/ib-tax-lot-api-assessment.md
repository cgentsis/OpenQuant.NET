# IB TWS API Tax Lot / Per-Lot Position Data — Assessment Report

**Date:** 2026-12-15
**Scope:** OpenTws.IbApi 9.79.1 surface, OpenQuant.NET codebase
**Constraint:** Only use OpenTws.IbApi surface; no external APIs

---

## 1. Can TWS API expose true tax-lot position data?

**No.** The IB TWS API does **not** expose true tax-lot-level position data through any callback or request.

### Evidence from OpenTws.IbApi 9.79.1 surface

| Callback / Request | Signature | Lot-level data? |
|---|---|---|
| `position` | `position(String account, Contract contract, Double position, Double avgCost)` | **No** — one row per contract, aggregated |
| `positionMulti` | `positionMulti(Int32, String, String, Contract, Double, Double)` | **No** — same, multi-account variant |
| `updatePortfolio` | `updatePortfolio(Contract, Double position, Double marketPrice, Double marketValue, Double averageCost, Double unrealizedPNL, Double realizedPNL, String accountName)` | **No** — aggregated position + cost |
| `pnl` | `pnl(Int32 accountID, Double pnl, Double unrealized, Double realized)` | **No** — aggregate account PnL |
| `pnlSingle` | `pnlSingle(Int32 reqId, Int32 accountID, Double pnl, Double unrealized, Double realized)` | **No** — per-contract PnL, no lot breakdown |
| `accountSummary` | `accountSummary(Int32, String tag, String value, String currency, String accountName)` | **No** — account-level tags only (NetLiquidation, BuyingPower, etc.) |
| `completedOrder` | `completedOrder(Contract, Order, OrderState)` | **No** — order metadata, no cost basis |
| `execDetails` | `execDetails(Int32, Contract, Execution)` | **Fill-level only** — ExecId, Shares, Price, Time, Side |
| `commissionReport` | `commissionReport(CommissionReport report)` | **No lot ID** — Commission, Currency, ExecId, RealizedPNL, Yield, YieldRedemptionDate |

### Request methods that could be relevant

| Request | Signature | Purpose |
|---|---|---|
| `reqExecutions` | `reqExecutions(Int32 clientId, ExecutionFilter filter)` | Retrieve execution history (fill records) |
| `reqPnL` | `reqPnL(Int32 accountID, String modelCode, String container)` | Aggregate PnL for an account |
| `reqPnLSingle` | `reqPnLSingle(Int32 reqId, String accountID, String modelCode, Int32 conId)` | Per-contract PnL |
| `reqContractDetails` | `reqContractDetails(Int32 reqId, Contract contractDetails)` | Contract metadata, no position data |
| `reqAccountSummary` | `reqAccountSummary(Int32 reqId, String thsGroup, String tags)` | Account-level summary tags |

**AccountSummaryTags** contains only: NetLiquidation, EquityWithLoanValue, BuyingPower, AvailableFunds, ExcessLiquidity, SettledCash, CashBalance, TotalCashValue, MaintMarginReq, InitMarginReq, Leveraged, SMA, Cushion, DayTradesRemaining, LookAhead tags, Full* tags. **No tax-basis or lot-related tags.**

**Constants** has no tax-lot, cost-basis, or avg-cost-related constants.

---

## 2. Best supported alternative

### Option A: Reconstruct cost basis from execution history (recommended)

**Mechanism:** `reqExecutions` → `execDetails` callback → per-fill records

```
reqExecutions(clientId, ExecutionFilter{
    Time: "20260101-20261231",  // date range
    Account: "U1234567",         // IB account
    Symbol: "AAPL",              // optional filter
    SecType: "STK",              // optional filter
    Side: "B"                    // optional filter
})
```

Each `execDetails` callback yields an `Execution` object with:

| Property | Type | Description |
|---|---|---|
| `ExecId` | String | Unique execution ID (e.g., "ABC123456") |
| `Shares` | Double | Fill quantity |
| `Price` | Double | Fill price |
| `Time` | String | Execution timestamp (yyyyMMdd HH:mm:ss) |
| `Side` | String | "B" or "S" |
| `AvgPrice` | Double | Average price of this execution (same as Price for single-leg) |
| `OrderId` | Int32 | Associated order ID |
| `PermId` | Int32 | Broker-assigned order ID |
| `Exchange` | String | Execution venue |
| `AcctNumber` | String | Account number (may be pipe-separated) |
| `CumQty` | Double | Cumulative filled quantity |
| `Liquidation` | Int32 | 1 if liquidation fill, 0 otherwise |
| `ModelCode` | String | Model code if applicable |

**Reconstruction approach:**
1. Fetch execution history via `reqExecutions` with a date range
2. Group fills by `Contract` (ConId + Symbol + LocalSymbol)
3. For each contract, apply a cost-basis method (FIFO, Average, Specific-ID):
   - **FIFO:** Sort fills by `Time` ascending; when selling, match against earliest buys
   - **Average:** Maintain running average cost across all buys; sell at that average
4. Maintain a running "lot book" in OpenQuant.NET to track unrealized lots

**Pros:**
- Uses official IB API surface (no external dependencies)
- `ExecId` is a stable identifier per fill
- `commissionReport` (via `reqExecStatus`) provides realized PnL per execution
- Works for all account types

**Cons:**
- **No true lot IDs** — IB does not expose lot identifiers via TWS API
- Requires maintaining cost-basis state locally
- Historical data is limited by IB's retention policy (typically ~90 days for real-time, longer for archived)
- Must handle partial fills, cancellations, and order modifications

### Option B: Use `completedOrders` for recently filled orders

**Mechanism:** `reqCompletedOrders` → `completedOrder` callback

```
reqCompletedOrders(true, "20260101-20261231")
```

Provides `Order` + `OrderState` for completed orders. **However:**
- `Order` has no cost-basis or lot fields
- `OrderState` has `Commission`, `CommissionCurrency`, `CompletedStatus`, `CompletedTime` — no per-lot cost
- Only useful for recent orders; no historical depth

### Option C: Subscribe to real-time `commissionReport` via `reqExecStatus`

**Mechanism:** `reqExecStatus(clientId, orderId, account, exchange)` → `commissionReport` callback

Provides per-execution:
- `Commission` (fee)
- `RealizedPNL` (realized PnL for that execution)
- `Yield`, `YieldRedemptionDate` (for fixed income)

**Use case:** Real-time cost-basis tracking for new fills only.

---

## 3. Recommended approach for OpenQuant.NET

### 3.1 Architecture

```
OpenQuant.NET
├── Models/
│   ├── TaxLot.cs                    ← NEW
│   └── CostBasisMethod.cs           ← NEW (enum)
├── Providers/InteractiveBrokers/
│   ├── InteractiveBrokersClient.cs  ← MODIFY (add reqExecutions, execDetails handling)
│   ├── EWrapperImpl.cs              ← MODIFY (add execDetails, commissionReport handlers)
│   └── ExecutionReconstructor.cs    ← NEW (reconstruct lots from fills)
└── IPortfolioProvider.cs            ← MODIFY (add GetTaxLotsAsync)
```

### 3.2 New types

```csharp
namespace OpenQuant.Models;

/// <summary>
/// Cost basis calculation method.
/// </summary>
public enum CostBasisMethod
{
    /// <summary>FIFO (First In, First Out).</summary>
    Fifo,
    /// <summary>Average cost across all lots.</summary>
    Average,
    /// <summary>Specific share identification (IB Internal ID).</summary>
    SpecificId
}

/// <summary>
/// Represents a single tax lot for a position.
/// A lot is a group of shares acquired in the same transaction (or partial fill).
/// </summary>
public sealed record TaxLot
{
    /// <summary>The unique execution ID from IB for this lot's acquisition.</summary>
    public required string ExecId { get; init; }

    /// <summary>The ticker symbol for the lot's instrument.</summary>
    public required string Symbol { get; init; }

    /// <summary>The contract ID (ConId) for the lot's instrument.</summary>
    public required int ConId { get; init; }

    /// <summary>The instrument identity for the lot.</summary>
    public required Instrument Instrument { get; init; }

    /// <summary>The quantity of shares/contracts in this lot.</summary>
    public required decimal Quantity { get; init; }

    /// <summary>The unit cost (price) at which this lot was acquired.</summary>
    public required decimal UnitCost { get; init; }

    /// <summary>The total cost basis (Quantity * UnitCost).</summary>
    public decimal TotalCost => Quantity * UnitCost;

    /// <summary>The date/time the lot was acquired.</summary>
    public required DateTimeOffset AcquisitionDate { get; init; }

    /// <summary>The remaining quantity still held (after partial sells). Zero if fully disposed.</summary>
    public decimal RemainingQuantity => Quantity - ClosedQuantity;

    /// <summary>The quantity of this lot that has been closed (sold).</summary>
    public required decimal ClosedQuantity { get; init; }

    /// <summary>The average price at which this lot was closed.</summary>
    public required decimal ClosedAveragePrice { get; init; }

    /// <summary>The realized PnL for the closed portion of this lot.</summary>
    public required decimal RealizedPnL { get; init; }

    /// <summary>Whether this lot is fully closed.</summary>
    public bool IsClosed => RemainingQuantity <= 0m;
}
```

### 3.3 Changes to existing types

#### `IPortfolioProvider.cs` — Add method

```csharp
/// <summary>Retrieves tax-lot-level position data for the account.</summary>
Task<IReadOnlyList<TaxLot>> GetTaxLotsAsync(
    IbConnectionInfo connectionInfo,
    CancellationToken cancellationToken = default);
```

#### `PortfolioHolding.cs` — No changes required

Current `PortfolioHolding` already provides aggregated data. It remains useful for display. Consider adding a `TaxLots` collection property as a convenience:

```csharp
public IReadOnlyList<TaxLot> TaxLots { get; init; } = [];
```

#### `InteractiveBrobersClient.cs` — Add methods

```csharp
// NEW: Request execution history
public async Task<IReadOnlyList<Execution>> GetExecutionsAsync(
    IbConnectionInfo connectionInfo,
    string startDate = "",
    string endDate = "",
    string symbol = "",
    string secType = "STK",
    string side = "",
    CancellationToken cancellationToken = default)
{
    // Uses reqExecutions + waits for execDetailsEnd
    // Returns all Execution objects received
}

// NEW: Reconstruct tax lots from executions + current positions
public async Task<IReadOnlyList<TaxLot>> GetTaxLotsAsync(
    IbConnectionInfo connectionInfo,
    CancellationToken cancellationToken = default)
{
    var executions = await GetExecutionsAsync(connectionInfo);
    var positions = await GetPositionsAsync(connectionInfo); // existing
    return ExecutionReconstructor.Reconstruct(executions, positions);
}
```

#### `EWrapperImpl.cs` — Add handlers

```csharp
// NEW: Handle execution details
public void execDetails(int reqId, Contract contract, Execution execution)
{
    // Store/replay Execution to InteractiveBrokersClient
}

// NEW: Signal end of execution stream
public void execDetailsEnd(int reqId)
{
    // Signal InteractiveBrokersClient that all executions received
}

// MODIFY: commissionReport handler (if not present)
public void commissionReport(CommissionReport commissionReport)
{
    // Store commission data keyed by ExecId
}
```

#### `ExecutionReconstructor.cs` — NEW file

```csharp
namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Reconstructs tax lots from execution history and current positions.
/// Supports FIFO and Average cost-basis methods.
/// </summary>
public static class ExecutionReconstructor
{
    public static IReadOnlyList<TaxLot> Reconstruct(
        IReadOnlyList<Execution> executions,
        IReadOnlyDictionary<string, PositionData> currentPositions,
        CostBasisMethod method = CostBasisMethod.Fifo)
    {
        // Group by instrument
        // Apply cost-basis method
        // Return open lots (RemainingQuantity > 0)
    }
}
```

### 3.4 Data flow

```
1. Client calls GetTaxLotsAsync()
2. reqExecutions(clientId, filter) sent to TWS
3. TWS streams execDetails callbacks (one per fill)
4. EWrapperImpl.execDetails() collects Execution objects
5. execDetailsEnd() signals completion
6. ExecutionReconstructor processes fills:
   a. Groups by ConId
   b. Sorts by Time ascending
   c. Applies FIFO: earliest buys matched first against sells
   d. Computes remaining lots with open quantities
7. Returns TaxLot[] to caller
```

---

## 4. Risks and limitations

### 4.1 API-level risks

| Risk | Severity | Mitigation |
|---|---|---|
| **No true lot IDs** | High | Document clearly that "lots" are reconstructed from fills, not from IB's internal lot IDs |
| **Execution history is limited** | Medium | IB retains executions for ~90 days via API; beyond that, users must have been tracking locally |
| **Partial fills create multiple lots** | Medium | Handle correctly in reconstructors; each partial fill is a separate lot |
| **Order modifications (amend/cancel)** | Medium | Only confirmed fills count; use `execDetails` not `openOrder` |
| **Concurrent requests conflict** | Medium | Use unique `reqId` per `reqExecutions` call; track state per reqId |
| **Throttle limits** | Low | IB API has rate limits; batch requests appropriately |

### 4.2 Cost-basis risks

| Risk | Severity | Mitigation |
|---|---|---|
| **FIFO may not match user's tax jurisdiction** | High | Allow user to configure cost-basis method; document that Specific-ID requires IB's internal lot IDs (unavailable via API) |
| **Wash sale rules not handled** | Medium | Document as out of scope; users must handle tax-specific rules |
| **Currency conversion** | Medium | IB provides FX rates separately; conversion adds complexity |
| **Corporate actions (splits, mergers)** | High | Requires `ContractDetails` + historical data to adjust lots; significant complexity |
| **Short sales** | Medium | Short lots have different cost-basis rules; distinguish Long/Short lots |

### 4.3 Performance risks

| Risk | Severity | Mitigation |
|---|---|---|
| **Large execution history = slow reconstruction** | Medium | Paginate by date; cache reconstructed lots; incremental updates |
| **Memory usage for lot book** | Medium | Only keep open lots; archive closed lots to persistent storage |
| **Socket timeout on large requests** | Medium | Set reasonable date ranges; use `reqExecStatus` for real-time updates |

### 4.4 Compatibility risks

| Risk | Severity | Mitigation |
|---|---|---|
| **Existing `PortfolioHolding` semantics change** | Low | Keep `PortfolioHolding` as-is; add `TaxLot` as supplementary |
| **`Instrument` model changes** | Low | Already stable (PR #36); `TaxLot` uses `Instrument` |
| **OpenTws.IbApi version upgrade breaks types** | Low | Pin OpenTws.IbApi version; add integration tests |

---

## 5. Recommendation

**Implement Option A (execution reconstruction) with the following priorities:**

1. **Phase 1 — Core:** Add `TaxLot` model, `GetTaxLotsAsync` to `IPortfolioProvider`, `reqExecutions` + `execDetails` handling in client. Support FIFO cost-basis.
2. **Phase 2 — Real-time:** Add `reqExecStatus` subscription for real-time `commissionReport` updates; maintain live lot book.
3. **Phase 3 — Advanced:** Support Average cost-basis, short-sale lots, corporate-action adjustments.

**Do NOT attempt to:**
- Claim tax-lot accuracy (it is reconstructed, not authoritative)
- Handle tax-specific rules (wash sale, jurisdictional differences)
- Replace `PortfolioHolding` (keep for aggregated display)

---

## 6. Files to change (summary)

| File | Action | Description |
|---|---|---|
| `src/OpenQuant.NET/Models/TaxLot.cs` | **CREATE** | Tax lot model (new) |
| `src/OpenQuant.NET/Models/CostBasisMethod.cs` | **CREATE** | Cost-basis enum (new) |
| `src/OpenQuant.NET/IPortfolioProvider.cs` | **MODIFY** | Add `GetTaxLotsAsync` method |
| `src/OpenQuant.NET/Providers/InteractiveBrokers/ExecutionReconstructor.cs` | **CREATE** | Lot reconstruction logic (new) |
| `src/OpenQuant.NET/Providers/InteractiveBrokers/EWrapperImpl.cs` | **MODIFY** | Add `execDetails`, `execDetailsEnd`, `commissionReport` handlers |
| `src/OpenQuant.NET/Providers/InteractiveBrokers/InteractiveBrokersClient.cs` | **MODIFY** | Add `GetExecutionsAsync`, `GetTaxLotsAsync` methods |
| `src/OpenQuant.NET/Models/PortfolioHolding.cs` | **MODIFY** (optional) | Add `TaxLots` property for convenience |
| `tests/OpenQuant.NET/Providers/InteractiveBrokers/ExecutionReconstructorTests.cs` | **CREATE** | Unit tests for reconstruction logic (new) |

---

## 7. Verification steps (post-implementation)

1. `dotnet build -c Debug` — zero warnings
2. `dotnet test -c Debug --filter "Category!=Integration"` — all pass
3. Manual smoke test: connect to TWS/Gateway, call `GetTaxLotsAsync()`, verify:
   - Lots are returned for contracts with open positions
   - Quantity sums match `PortfolioHolding.Quantity`
   - UnitCost values match known fill prices
   - FIFO ordering is correct (earliest lots first)
4. Edge case tests:
   - Partial fills (same order, multiple fills)
   - Full sell of a lot (RemainingQuantity = 0)
   - Partial sell of a lot (RemainingQuantity > 0)
   - Empty portfolio (no lots)
   - Short positions
