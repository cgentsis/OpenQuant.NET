using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Models;

#pragma warning disable SA1214 // Readonly fields should appear before non-readonly fields — natural grouping of related fields takes precedence
#pragma warning disable SA1204 // Static and instance helpers are grouped by purpose rather than access modifier
#pragma warning disable SA1505 // Opening brace should not be followed by a blank line

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Internal EWrapper implementation that translates IB callbacks into task‑based results.
/// Each request creates a TaskCompletionSource which is completed when the corresponding
/// "end" callback arrives (e.g., <c>accountSummaryEnd</c>, <c>accountDownloadEnd</c>, <c>openOrderEnd</c>,
/// <c>execDetailsEnd</c>). The wrapper performs no I/O; it is a pure callback‑to‑task state machine.
/// </summary>
internal sealed class EWrapperImpl : DefaultEWrapper
{

    /// <summary>
    /// Largest magnitude that converts to <see cref="decimal"/> without rounding above
    /// <see cref="decimal.MaxValue"/> (which is ≈7.9228e28).
    /// </summary>
    private const double MaxDecimalMagnitude = 7.9e28;

    /// <summary>
    /// Default grace period (milliseconds) for contract-details silence completion.
    /// The request completes after this many milliseconds with no new <c>contractDetails</c>
    /// callback for the same request identifier.
    /// </summary>
    private const int ContractDetailsGraceMs = 10_000;

    /// <summary>
    /// Default timeout (milliseconds) for snapshot market-data completion.
    /// The request completes after this many milliseconds even if not all fields arrived.
    /// </summary>
    private const int SnapshotMarketDataTimeoutMs = 5000;

    /// <summary>
    /// IB error codes that mean the connection is unusable and every pending request must fail.
    /// </summary>
    private static readonly HashSet<int> FatalErrorCodes = new()
    {
        502, // Couldn't connect to TWS.
        504, // Not connected.
        1100, // Connectivity between IB and TWS has been lost.
        2110, // Connectivity between TWS and the IB server has been broken.
    };

    /// <summary>
    /// Accepted <see cref="Execution.Time"/> layouts. IB sends local time without an offset.
    /// </summary>
    private static readonly string[] ExecutionTimeFormats =
    {
        "yyyyMMdd HH:mm:ss",
        "yyyyMMdd  HH:mm:ss",
        "yyyyMMdd HH:mm:ss.FFFFFFF",
        "yyyyMMdd  HH:mm:ss.FFFFFFF",
    };

    private readonly Lock _lock = new();

    private readonly Dictionary<int, AccountSummaryState> _accountSummaries = new();

    private readonly Dictionary<int, TradesState> _trades = new();

    private readonly Dictionary<int, ExecutionLotsState> _executionLots = new();

    private readonly Dictionary<string, CommissionReport> _pendingCommissions = new();

    private readonly List<string> _managedAccounts = new();

    private readonly Dictionary<int, OptionParameterState> _optionParameters = new();

    private readonly Dictionary<int, ContractDetailsState> _contractDetails = new();

    private readonly Dictionary<int, MarketDataState> _marketData = new();

    private HoldingsState? _holdings;

    private OpenOrdersState? _openOrdersState;

    private OpenOrdersState? _drainingOpenOrdersState;

    private TaskCompletionSource<bool>? _drainTask;

    private HistoricalDataState? _historicalData;

    private readonly Dictionary<int, TaskCompletionSource<ContractDescription[]>> _symbolSamples = new();

    private TaskCompletionSource<bool> _apiReady = CreateApiReadySource();

    private string _accountCurrency = "USD";

    private string _primaryAccount = string.Empty;

    private string? _lastError;

    /// <summary>
    /// Gets or sets the configurable grace period (milliseconds) for contract-details
    /// silence completion. Default is <see cref="ContractDetailsGraceMs"/>.
    /// </summary>
    internal int ContractDetailsGraceDurationMs { get; set; } = ContractDetailsGraceMs;

    /// <summary>
    /// Gets or sets the configurable timeout (milliseconds) for snapshot market-data
    /// completion. Default is <see cref="SnapshotMarketDataTimeoutMs"/>.
    /// </summary>
    internal int SnapshotMarketDataTimeoutDurationMs { get; set; } = SnapshotMarketDataTimeoutMs;

    /// <summary>
    /// Gets a task that completes once TWS or IB Gateway has finished initialising the API
    /// session (the <c>nextValidId</c> callback). Requests sent before that point are silently
    /// discarded by TWS, so callers must wait for this task before sending anything.
    /// </summary>
    internal Task ApiReadyTask => Volatile.Read(ref _apiReady).Task;

    /// <summary>
    /// Gets the accounts reported by the <c>managedAccounts</c> callback.
    /// </summary>
    internal IReadOnlyList<string> ManagedAccounts
    {
        get
        {
            lock (_lock)
            {
                return _managedAccounts.ToArray();
            }
        }
    }

    /// <summary>
    /// Gets the account identifier learned from IB callbacks, or an empty string when unknown.
    /// </summary>
    internal string PrimaryAccount
    {
        get
        {
            lock (_lock)
            {
                return _primaryAccount;
            }
        }
    }

    /// <summary>
    /// Gets the message of the last fatal or connection error, or <c>null</c> when none occurred.
    /// </summary>
    internal string? LastError
    {
        get
        {
            lock (_lock)
            {
                return _lastError;
            }
        }
    }

    /// <inheritdoc/>
    public override void error(int id, int errorCode, string errorMsg)
    {
        Console.Error.WriteLine($"[IB] error id={id} code={errorCode}: {errorMsg}");

        // IB emits farm/market-data notices with a non-positive id while requests are in flight.
        // Failing those requests would turn healthy queries into spurious errors.
        if (IsInformational(errorCode))
        {
            return;
        }

        var exception = new IbApiErrorException(errorCode, errorMsg);

        lock (_lock)
        {
            if (id > 0)
            {
                // Specific request error — fail only the request registered under this id.
                bool failed = FailAccountSummary(id, exception);
                failed |= FailOptionParameters(id, exception);
                failed |= FailTrades(id, exception);
                failed |= FailExecutions(id, exception);
                failed |= FailHistoricalData(id, exception);
                failed |= FailContractDetails(id, exception);
                failed |= FailSnapshotMarketData(id, exception);
                failed |= FailSymbolSamples(id, exception);

                if (!failed)
                {
                    Console.Error.WriteLine($"[IB] error id={id} does not match a pending request (it is probably an order id).");
                }

                return;
            }

            if (FatalErrorCodes.Contains(errorCode))
            {
                _lastError = exception.Message;
                FailAllPendingLocked(exception);
                FailApiReady(exception);
            }
        }
    }

    /// <inheritdoc/>
    public override void error(Exception e)
    {
        // The IB reader calls this overload when the connection is lost, so pending requests must
        // fail instead of hanging forever.
        Console.Error.WriteLine($"[IB] connection error: {e}");
        var wrapped = new InvalidOperationException("IB connection error: " + e.Message, e);

        lock (_lock)
        {
            _lastError = wrapped.Message;
            FailAllPendingLocked(wrapped);
        }

        FailApiReady(wrapped);
    }

    /// <inheritdoc/>
    public override void connectionClosed()
    {
        var exception = new InvalidOperationException("IB connection was closed.");

        lock (_lock)
        {
            _lastError = exception.Message;
            FailAllPendingLocked(exception);
        }

        FailApiReady(exception);
    }

    /// <inheritdoc/>
    public override void nextValidId(int orderId)
    {
        // IB sends nextValidId once the API session accepts requests. Sending before that point
        // makes TWS discard the request without reporting any error, so this is the readiness gate.
        CompleteApiReady();
    }

    /// <inheritdoc/>
    public override void managedAccounts(string accountsList)
    {
        lock (_lock)
        {
            _managedAccounts.Clear();

            if (!string.IsNullOrWhiteSpace(accountsList))
            {
                foreach (string account in accountsList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    _managedAccounts.Add(account);
                }
            }

            if (_primaryAccount.Length == 0 && _managedAccounts.Count > 0)
            {
                _primaryAccount = _managedAccounts[0];
            }
        }
    }

    /// <inheritdoc/>
    public override void accountSummary(int reqId, string account, string tag, string value, string currency)
    {
        lock (_lock)
        {
            if (!_accountSummaries.TryGetValue(reqId, out AccountSummaryState? state))
            {
                Console.Error.WriteLine($"[IB] accountSummary for unknown reqId {reqId}.");
                return;
            }

            state.Data[tag] = (value, currency);

            if (!string.IsNullOrWhiteSpace(account))
            {
                // The callback carries the real IB account id; never fabricate one from the connection.
                state.AccountId = account;

                if (_primaryAccount.Length == 0)
                {
                    _primaryAccount = account;
                }
            }
        }
    }

    /// <inheritdoc/>
    public override void accountSummaryEnd(int reqId)
    {
        lock (_lock)
        {
            if (!_accountSummaries.Remove(reqId, out AccountSummaryState? state))
            {
                // The client intentionally cancels in finally (abandoning local state) and then
                // sends cancelAccountSummary; TWS may still answer with accountSummaryEnd after the
                // reqId has been removed from our tracking dictionary. This is expected noise.
                return;
            }

            state.Completion.TrySetResult(
                new SummaryResult(new Dictionary<string, (string value, string currency)>(state.Data), state.AccountId));
        }
    }

    /// <inheritdoc/>
    public override void updateAccountValue(string key, string value, string currency, string accountName)
    {
        lock (_lock)
        {
            if (string.Equals(key, "Currency", StringComparison.Ordinal))
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    _accountCurrency = value;
                }
            }
            else if (string.Equals(key, "AccountCode", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(value))
            {
                _primaryAccount = value;
            }
        }
    }

    /// <inheritdoc/>
    public override void updatePortfolio(
        Contract contract,
        double position,
        double marketPrice,
        double marketValue,
        double averageCost,
        double unrealizedPNL,
        double realizedPNL,
        string accountName)
    {
        lock (_lock)
        {
            if (_holdings is not { } state)
            {
                Console.Error.WriteLine($"[IB] updatePortfolio for account '{accountName}' with no pending holdings request.");
                return;
            }

            if (!MatchesAccount(state.AccountId, accountName))
            {
                Console.Error.WriteLine($"[IB] ignored updatePortfolio for account '{accountName}' because request is scoped to '{state.AccountId}'.");
                return;
            }

            if (!TryToDecimal(position, out decimal quantity)
                || !TryToDecimal(averageCost, out decimal averagePrice)
                || !TryToDecimal(marketPrice, out decimal price)
                || !TryToDecimal(unrealizedPNL, out decimal unrealized)
                || !TryToDecimal(realizedPNL, out decimal realized))
            {
                FailHoldingsStateLocked(state, "IB portfolio update contained a non-numeric quantity, price, or P&L value.");
                return;
            }

            state.Holdings.Add(new PortfolioHolding
            {
                Symbol = ResolveSymbol(contract),
                Quantity = quantity,
                AveragePrice = averagePrice,
                MarketPrice = price,
                UnrealizedPnL = unrealized,
                RealizedPnL = realized,
                Currency = NonEmpty(contract?.Currency) ?? _accountCurrency,
                AccountId = NonEmpty(accountName) ?? _primaryAccount ?? string.Empty,
                Instrument = ResolveInstrument(contract),
            });
        }
    }

    /// <inheritdoc/>
    public override void accountDownloadEnd(string account)
    {
        lock (_lock)
        {
            if (_holdings is not { } state)
            {
                Console.Error.WriteLine($"[IB] accountDownloadEnd for account '{account}' with no pending holdings request.");
                return;
            }

            if (!MatchesAccount(state.AccountId, account))
            {
                Console.Error.WriteLine($"[IB] ignored accountDownloadEnd for account '{account}' because request is scoped to '{state.AccountId}'.");
                return;
            }

            if (!string.IsNullOrWhiteSpace(account))
            {
                _primaryAccount = account;
            }

            _holdings = null;
            state.Complete();
        }
    }

    /// <inheritdoc/>
    public override void openOrder(int orderId, Contract contract, Order order, OrderState orderState)
    {
        lock (_lock)
        {
            // Accept late callbacks for the abandoned (draining) generation.
            if (_drainingOpenOrdersState is { } drainState)
            {
                string drainCallbackAccount = NonEmpty(order?.Account) ?? string.Empty;
                if (!MatchesAccount(drainState.AccountId, drainCallbackAccount))
                {
                    Console.Error.WriteLine($"[IB] ignored openOrder {orderId} for account '{drainCallbackAccount}' because drain request is scoped to '{drainState.AccountId}'.");
                    return;
                }

                if (!TryToDecimal(order?.TotalQuantity ?? 0, out decimal drainQuantity)
                    || !TryConvertUnsetFilledQuantity(order?.FilledQuantity ?? 0, out decimal drainFilledQuantity))
                {
                    drainState.Error = new InvalidOperationException($"IB open order {orderId} contained a non-numeric quantity.");
                    return;
                }

                int drainResolvedId = orderId;
                if (drainResolvedId <= 0 && order?.PermId > 0)
                {
                    drainResolvedId = order.PermId;
                }

                drainState.Orders.Add(new OpenOrder
                {
                    OrderId = drainResolvedId,
                    Symbol = ResolveSymbol(contract),
                    Quantity = drainQuantity,
                    LimitPrice = order is not null && TryConvertPrice(order.LmtPrice, out decimal drainLimitPrice) ? drainLimitPrice : null,
                    Status = NonEmpty(orderState?.Status) ?? "Unknown",
                    SubmittedAt = DateTimeOffset.UtcNow,
                    AccountId = drainCallbackAccount,
                    Action = NonEmpty(order?.Action) ?? string.Empty,
                    OpenClose = NonEmpty(order?.OpenClose),
                    FilledQuantity = drainFilledQuantity,
                    RemainingQuantity = ComputeRemainingQuantity(drainQuantity, drainFilledQuantity),
                    Instrument = ResolveInstrument(contract),
                });
                return;
            }

            if (_openOrdersState is not { } state)
            {
                Console.Error.WriteLine($"[IB] openOrder {orderId} with no pending open orders request.");
                return;
            }

            string callbackAccount = NonEmpty(order?.Account) ?? string.Empty;
            if (!MatchesAccount(state.AccountId, callbackAccount))
            {
                Console.Error.WriteLine($"[IB] ignored openOrder {orderId} for account '{callbackAccount}' because request is scoped to '{state.AccountId}'.");
                return;
            }

            if (!TryToDecimal(order?.TotalQuantity ?? 0, out decimal quantity)
                || !TryConvertUnsetFilledQuantity(order?.FilledQuantity ?? 0, out decimal filledQuantity))
            {
                state.Error = new InvalidOperationException($"IB open order {orderId} contained a non-numeric quantity.");
                return;
            }

            // IB may send orderId=0 for manually-placed orders that predate the API session.
            // In that case fall back to the stable PermId (per-order permanent id assigned by IB).
            int resolvedId = orderId;
            if (resolvedId <= 0 && order?.PermId > 0)
            {
                resolvedId = order.PermId;
            }

            state.Orders.Add(new OpenOrder
            {
                OrderId = resolvedId,
                Symbol = ResolveSymbol(contract),
                Quantity = quantity,
                LimitPrice = order is not null && TryConvertPrice(order.LmtPrice, out decimal limitPrice) ? limitPrice : null,
                Status = NonEmpty(orderState?.Status) ?? "Unknown",

                // IB does not supply the submission time in this callback; record when it was observed.
                SubmittedAt = DateTimeOffset.UtcNow,
                AccountId = callbackAccount,
                Action = NonEmpty(order?.Action) ?? string.Empty,
                OpenClose = NonEmpty(order?.OpenClose),
                FilledQuantity = filledQuantity,
                RemainingQuantity = ComputeRemainingQuantity(quantity, filledQuantity),
                Instrument = ResolveInstrument(contract),
            });
        }
    }

    /// <inheritdoc/>
    public override void openOrderEnd()
    {
        lock (_lock)
        {
            // Complete the drain if one is in progress — late callbacks for the abandoned
            // generation stop arriving once the drain completes.
            if (_drainingOpenOrdersState is { } drainState)
            {
                _drainingOpenOrdersState = null;
                drainState.Complete();
                _drainTask?.TrySetResult(true);
                _drainTask = null;
                return;
            }

            if (_openOrdersState is not { } state)
            {
                // May arrive after the client abandons the request and cancels locally.
                return;
            }

            _openOrdersState = null;
            state.Complete();
        }
    }

    /// <inheritdoc/>
    public override void execDetails(int reqId, Contract contract, Execution execution)
    {
        lock (_lock)
        {
            if (!TryToDecimal(execution.Shares, out decimal shares)
                || !TryToDecimal(execution.Price, out decimal price)
                || !TryToDecimal(execution.CumQty, out decimal cumulativeQuantity)
                || !TryToDecimal(execution.AvgPrice, out decimal averagePrice))
            {
                var error = new InvalidOperationException($"IB execution '{execution.ExecId}' contained a non-numeric quantity or price.");
                if (_trades.ContainsKey(reqId))
                {
                    FailTrades(reqId, error);
                }

                if (_executionLots.ContainsKey(reqId))
                {
                    FailExecutions(reqId, error);
                }

                return;
            }

            string execId = execution.ExecId ?? string.Empty;
            string callbackAccount = NonEmpty(execution.AcctNumber) ?? string.Empty;
            DateTimeOffset? executionTime = ParseExecutionTime(execution.Time);

            // Populate TradesState for GetTradesAsync callers.
            if (_trades.TryGetValue(reqId, out TradesState? tradesState))
            {
                if (!MatchesAccount(tradesState.AccountId, callbackAccount))
                {
                    Console.Error.WriteLine($"[IB] ignored execution '{execId}' for account '{callbackAccount}' because request is scoped to '{tradesState.AccountId}'.");
                }
                else
                {
                    tradesState.Trades.Add(new Trade
                    {
                        // IB has no dedicated integer execution id. PermId is the stable per-order id, while
                        // ExecId remains the execution-level unique key.
                        TradeId = execution.PermId != 0 ? execution.PermId : execution.OrderId,
                        ExecId = execId,
                        AccountId = callbackAccount,
                        Symbol = ResolveSymbol(contract),
                        Quantity = shares,
                        Price = price,
                        ExecutionTime = executionTime,
                        Side = NonEmpty(execution.Side) ?? "Unknown",
                        Instrument = ResolveInstrument(contract),
                    });
                }
            }

            // Populate ExecutionLotsState for GetExecutionsAsync callers.
            if (_executionLots.TryGetValue(reqId, out ExecutionLotsState? lotsState))
            {
                if (!MatchesAccount(lotsState.AccountId, callbackAccount))
                {
                    Console.Error.WriteLine($"[IB] ignored execution fill '{execId}' for account '{callbackAccount}' because request is scoped to '{lotsState.AccountId}'.");
                }
                else
                {
                    // Apply a commission that arrived before execDetails for this ExecId.
                    _pendingCommissions.Remove(execId, out CommissionReport? buffered);

                    lotsState.ExecutionFills.Add(new ExecutionFill
                    {
                        OrderId = execution.OrderId,
                        PermId = execution.PermId,
                        ClientId = execution.ClientId,
                        ExecId = execId,
                        Time = executionTime,
                        Account = callbackAccount,
                        Exchange = NonEmpty(execution.Exchange) ?? string.Empty,
                        Side = NonEmpty(execution.Side) ?? string.Empty,
                        Quantity = shares,
                        Price = price,
                        CumulativeQuantity = cumulativeQuantity,
                        AveragePrice = averagePrice,
                        Symbol = ResolveSymbol(contract),
                        Instrument = ResolveInstrument(contract),
                        Commission = buffered is null ? 0m : ToDecimal(buffered.Commission),
                        CommissionCurrency = NonEmpty(buffered?.Currency) ?? string.Empty,
                        RealizedPnL = buffered is null ? 0m : ToDecimal(buffered.RealizedPNL),
                        Yield = buffered is null ? 0m : ToDecimal(buffered.Yield),
                        YieldRedemptionDate = buffered?.YieldRedemptionDate ?? 0,
                        ModelCode = NonEmpty(execution.ModelCode) ?? string.Empty,
                        OrderReference = NonEmpty(execution.OrderRef) ?? string.Empty,
                        EconomicValueRule = execution.EvRule,
                        EconomicValueMultiplier = execution.EvMultiplier,
                        LastLiquidity = execution.LastLiquidity?.ToString() ?? string.Empty,
                    });
                }
            }
        }
    }

    /// <inheritdoc/>
    public override void execDetailsEnd(int reqId)
    {
        lock (_lock)
        {
            // Handle trades request completion.
            if (_trades.Remove(reqId, out TradesState? tradeState))
            {
                tradeState.Completion.TrySetResult(tradeState.Trades.AsReadOnly());
                return;
            }

            // Handle execution fills request completion.
            if (_executionLots.Remove(reqId, out ExecutionLotsState? lotsState))
            {
                ApplyBufferedCommissionsLocked(lotsState);
                lotsState.Completion.TrySetResult(lotsState.ExecutionFills.AsReadOnly());
            }
        }
    }

    /// <inheritdoc/>
    public override void symbolSamples(int reqId, ContractDescription[] contractDescriptions)
    {
        lock (_lock)
        {
            if (!_symbolSamples.Remove(reqId, out var tcs))
            {
                Console.Error.WriteLine($"[IB] symbolSamples for reqId {reqId} with no pending request.");
                return;
            }

            tcs.TrySetResult(contractDescriptions ?? Array.Empty<ContractDescription>());
        }
    }

    /// <inheritdoc/>
    public override void historicalData(int reqId, IBApi.Bar bar)
    {
        lock (_lock)
        {
            if (_historicalData is not { } state)
            {
                Console.Error.WriteLine($"[IB] historicalData for reqId {reqId} with no pending request.");
                return;
            }

            if (!TryParseBar(state, bar))
            {
                FailHistoricalDataLocked(state, "IB historical data contained a non-numeric bar value.");
            }
        }
    }

    /// <inheritdoc/>
    public override void historicalDataUpdate(int reqId, IBApi.Bar bar)
    {
        lock (_lock)
        {
            if (_historicalData is not { } state)
            {
                Console.Error.WriteLine($"[IB] historicalDataUpdate for reqId {reqId} with no pending request.");
                return;
            }

            if (!TryParseBar(state, bar))
            {
                FailHistoricalDataLocked(state, "IB historical data update contained a non-numeric bar value.");
            }
        }
    }

    /// <inheritdoc/>
    public override void historicalDataEnd(int reqId, string start, string end)
    {
        lock (_lock)
        {
            if (_historicalData is not { } state)
            {
                Console.Error.WriteLine($"[IB] historicalDataEnd for reqId {reqId} with no pending request.");
                return;
            }

            _historicalData = null;
            state.Completion.TrySetResult(state.Bars.AsReadOnly());
        }
    }

    /// <inheritdoc/>
    public override void commissionReport(CommissionReport commissionReport)
    {
        lock (_lock)
        {
            string execId = commissionReport.ExecId ?? string.Empty;
            bool applied = false;

            // Commission reports are not correlated by reqId. Apply to every pending fill with
            // this ExecId, then buffer unmatched reports for a later execDetails callback.
            // Snapshot the lists because replacing a fill increments the list version.
            IEnumerable<(ExecutionLotsState State, ExecutionFill[] Fills)> snapshots = _executionLots.Values
                .Select(state => (state, state.ExecutionFills.ToArray()));
            foreach ((ExecutionLotsState state, ExecutionFill[] fills) in snapshots)
            {
                for (int index = 0; index < fills.Length; index++)
                {
                    if (string.Equals(fills[index].ExecId, execId, StringComparison.Ordinal))
                    {
                        state.ExecutionFills[index] = WithCommission(fills[index], commissionReport);
                        applied = true;
                    }
                }
            }

            if (!applied)
            {
                _pendingCommissions[execId] = commissionReport;
            }
        }
    }

    /// <inheritdoc/>
    public override void securityDefinitionOptionParameter(
        int reqId,
        string exchange,
        int underlyingConId,
        string tradingClass,
        string multiplier,
        HashSet<string> expirations,
        HashSet<double> strikes)
    {
        lock (_lock)
        {
            if (!_optionParameters.TryGetValue(reqId, out OptionParameterState? state))
            {
                return;
            }

            // The empty-collections callback signals the end of the parameter list.
            // Complete before adding the sentinel so the caller does not see a
            // spurious parameter with empty collections.
            if (expirations.Count == 0 && strikes.Count == 0)
            {
                _optionParameters.Remove(reqId, out _);
                state.Completion.TrySetResult(state.Parameters.ToArray().AsReadOnly());
                return;
            }

            state.Parameters.Add(new OptionParameter(
                exchange,
                underlyingConId,
                tradingClass,
                multiplier,
                expirations.ToList(),
                strikes.Select(s => s.ToString(CultureInfo.InvariantCulture)).ToList()));
        }
    }

    /// <inheritdoc/>
    public override void securityDefinitionOptionParameterEnd(int reqId)
    {
        lock (_lock)
        {
            if (_optionParameters.Remove(reqId, out OptionParameterState? state))
            {
                state.Completion.TrySetResult(state.Parameters.ToArray().AsReadOnly());
            }
        }
    }

    /// <inheritdoc/>
    public override void contractDetails(int reqId, ContractDetails contractDetails)
    {
        lock (_lock)
        {
            if (!_contractDetails.TryGetValue(reqId, out ContractDetailsState? state))
            {
                Console.Error.WriteLine($"[IB] contractDetails for unknown reqId {reqId}.");
                return;
            }

            state.Details.Add(contractDetails);
            ResetContractDetailsGraceTimer(state);
        }
    }

    /// <inheritdoc/>
    public override void contractDetailsEnd(int reqId)
    {
        lock (_lock)
        {
            if (_contractDetails.Remove(reqId, out ContractDetailsState? state))
            {
                CancelContractDetailsGraceTimer(state);
                state.Completion.TrySetResult(state.Details.ToArray().AsReadOnly());
            }
        }
    }

    /// <inheritdoc/>
    public override void tickPrice(int tickerId, int field, double price, TickAttrib attribs)
    {
        // TWS sends -1 for unavailable tick fields — treat negative / non-finite values as missing.
        if (price < 0 || double.IsNaN(price) || double.IsInfinity(price))
        {
            return;
        }

        lock (_lock)
        {
            if (!_marketData.TryGetValue(tickerId, out MarketDataState? state))
            {
                return;
            }

            switch (field)
            {
                case TickType.BID:
                case TickType.DELAYED_BID:
                    state.Bid = price;
                    break;
                case TickType.ASK:
                case TickType.DELAYED_ASK:
                    state.Ask = price;
                    break;
                case TickType.LAST:
                case TickType.DELAYED_LAST:
                    state.Last = price;
                    break;
            }

            // Complete immediately when all three fields have been received.
            if (state.Bid is not null && state.Ask is not null && state.Last is not null)
            {
                _marketData.Remove(tickerId, out _);
                CancelSnapshotMarketDataTimeout(state);
                state.Completion.TrySetResult(new OptionSnapshot(state.Bid, state.Ask, state.Last));
            }
        }
    }

    /// <inheritdoc/>
    public override void tickSnapshotEnd(int tickerId)
    {
        lock (_lock)
        {
            if (!_marketData.Remove(tickerId, out MarketDataState? state))
            {
                return;
            }

            CancelSnapshotMarketDataTimeout(state);
            state.Completion.TrySetResult(new OptionSnapshot(state.Bid, state.Ask, state.Last));
        }
    }

    /// <summary>
    /// Registers a pending account summary request.
    /// </summary>
    /// <param name="reqId">The request identifier sent to IB.</param>
    /// <returns>A task completed by <c>accountSummaryEnd</c> or faulted by an error callback.</returns>
    internal Task<SummaryResult> RequestAccountSummaryAsync(int reqId)
    {
        lock (_lock)
        {
            if (_accountSummaries.Remove(reqId, out AccountSummaryState? existing))
            {
                existing.Completion.TrySetException(new InvalidOperationException($"Account summary request {reqId} is already pending."));
            }

            var state = new AccountSummaryState();
            _accountSummaries[reqId] = state;
            return state.Completion.Task;
        }
    }

    /// <summary>
    /// Removes a pending account summary request and cancels its task.
    /// </summary>
    /// <param name="reqId">The request identifier to abandon.</param>
    internal void AbandonAccountSummaryRequest(int reqId)
    {
        lock (_lock)
        {
            if (_accountSummaries.Remove(reqId, out AccountSummaryState? state))
            {
                state.Completion.TrySetCanceled();
            }
        }
    }

    /// <summary>
    /// Registers a pending holdings request, completed by the account update download.
    /// </summary>
    /// <param name="accountId">Account to accept, or <c>null</c> to accept all accounts.</param>
    /// <returns>A task completed by <c>accountDownloadEnd</c>.</returns>
    internal Task<IReadOnlyList<PortfolioHolding>> RequestHoldingsAsync(string? accountId = null)
    {
        lock (_lock)
        {
            if (_holdings is { } previous)
            {
                previous.Completion.TrySetException(new InvalidOperationException("A holdings request is already pending."));
            }

            var state = new HoldingsState(accountId);
            _holdings = state;
            return state.Completion.Task;
        }
    }

    /// <summary>
    /// Removes the pending holdings request and cancels its task.
    /// </summary>
    internal void AbandonHoldingsRequest()
    {
        lock (_lock)
        {
            if (_holdings is { } state)
            {
                _holdings = null;
                state.Completion.TrySetCanceled();
            }
        }
    }

    /// <summary>
    /// Registers a pending open orders request.
    /// </summary>
    /// <param name="accountId">Account to accept, or <c>null</c> to accept all accounts.</param>
    /// <returns>A task completed by <c>openOrderEnd</c>.</returns>
    internal Task<IReadOnlyList<OpenOrder>> RequestOpenOrdersAsync(string? accountId = null)
    {
        lock (_lock)
        {
            if (_openOrdersState is { } previous)
            {
                previous.Completion.TrySetException(new InvalidOperationException("An open orders request is already pending."));
            }

            var state = new OpenOrdersState(accountId);
            _openOrdersState = state;
            return state.Completion.Task;
        }
    }

    /// <summary>
    /// Moves the active open-orders request into a draining generation. The caller's original task is
    /// left pending so a cancelled/timed-out caller can observe its own token, while late callbacks are
    /// absorbed until <c>openOrderEnd</c>, a fatal failure, or an explicit drain timeout.
    /// </summary>
    /// <returns>A task that completes when the drain finishes.</returns>
    internal Task AbandonOpenOrdersRequest()
    {
        lock (_lock)
        {
            if (_drainingOpenOrdersState is not null)
            {
                return _drainTask?.Task ?? Task.CompletedTask;
            }

            if (_openOrdersState is { } state)
            {
                _drainingOpenOrdersState = state;
                _drainTask = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _openOrdersState = null;
                return _drainTask.Task;
            }

            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Forces a timed-out open-orders drain to complete so request serialization cannot hang forever.
    /// Late callbacks after this point are no longer associated with the abandoned generation.
    /// </summary>
    /// <param name="exception">The timeout/failure to surface to the abandoned request.</param>
    internal void FailOpenOrdersDrain(Exception exception)
    {
        lock (_lock)
        {
            if (_drainingOpenOrdersState is not { } drainState)
            {
                return;
            }

            _drainingOpenOrdersState = null;
            _drainTask?.TrySetResult(true);
            _drainTask = null;
            drainState.Completion.TrySetException(exception);
        }
    }

    /// <summary>
    /// Registers a pending executions (trades) request.
    /// </summary>
    /// <param name="reqId">The request identifier sent to IB.</param>
    /// <param name="accountId">Account to accept, or <c>null</c> to accept all accounts.</param>
    /// <returns>A task completed by <c>execDetailsEnd</c> or faulted by an error callback.</returns>
    internal Task<IReadOnlyList<Trade>> RequestTradesAsync(int reqId, string? accountId = null)
    {
        lock (_lock)
        {
            if (_trades.Remove(reqId, out TradesState? existing))
            {
                existing.Completion.TrySetException(new InvalidOperationException($"Trades request {reqId} is already pending."));
            }

            var state = new TradesState(accountId);
            _trades[reqId] = state;
            return state.Completion.Task;
        }
    }

    /// <summary>
    /// Removes a pending executions request and cancels its task.
    /// </summary>
    /// <param name="reqId">The request identifier to abandon.</param>
    internal void AbandonTradesRequest(int reqId)
    {
        lock (_lock)
        {
            if (_trades.Remove(reqId, out TradesState? state))
            {
                state.Completion.TrySetCanceled();
            }
        }
    }

    /// <summary>
    /// Registers a pending executions request.
    /// </summary>
    /// <param name="reqId">The request identifier sent to IB.</param>
    /// <param name="accountId">Account to accept, or <c>null</c> to accept all accounts.</param>
    /// <returns>A task completed by <c>execDetailsEnd</c> or faulted by an error callback.</returns>
    internal Task<IReadOnlyList<ExecutionFill>> RequestExecutionsAsync(int reqId, string? accountId = null)
    {
        lock (_lock)
        {
            if (_executionLots.Remove(reqId, out ExecutionLotsState? existing))
            {
                existing.Completion.TrySetException(new InvalidOperationException($"Execution fills request {reqId} is already pending."));
            }

            var state = new ExecutionLotsState(accountId);
            _executionLots[reqId] = state;
            return state.Completion.Task;
        }
    }

    /// <summary>
    /// Removes a pending executions request and cancels its task.
    /// </summary>
    /// <param name="reqId">The request identifier to abandon.</param>
    internal void AbandonExecutionsRequest(int reqId)
    {
        lock (_lock)
        {
            if (_executionLots.Remove(reqId, out ExecutionLotsState? state))
            {
                state.Completion.TrySetCanceled();

                // Remove only the commissions associated with this abandoned request's fills.
                // Do not clear _pendingCommissions entirely — other pending lots requests may
                // still need those buffered commissions.
                foreach (ExecutionFill fill in state.ExecutionFills)
                {
                    _pendingCommissions.Remove(fill.ExecId, out _);
                }
            }
        }
    }

    /// <summary>
    /// Registers a pending historical data request.
    /// </summary>
    /// <param name="reqId">The request identifier sent to IB.</param>
    /// <returns>A task completed by <c>historicalDataEnd</c> or faulted by an error callback.</returns>
    internal Task<IReadOnlyList<Candle>> RequestHistoricalDataAsync(int reqId)
    {
        lock (_lock)
        {
            if (_historicalData is { } previous)
            {
                previous.Completion.TrySetException(new InvalidOperationException("A historical data request is already pending."));
            }

            var state = new HistoricalDataState();
            _historicalData = state;
            return state.Completion.Task;
        }
    }

    /// <summary>
    /// Removes the pending historical data request and cancels its task.
    /// </summary>
    internal void AbandonHistoricalDataAsync()
    {
        lock (_lock)
        {
            if (_historicalData is { } state)
            {
                _historicalData = null;
                state.Completion.TrySetCanceled();
            }
        }
    }

    /// <summary>
    /// Registers a pending option parameters request.
    /// </summary>
    /// <param name="reqId">The request identifier sent to IB (used as the conId key).</param>
    /// <returns>A task completed by <c>securityDefinitionOptionParameterEnd</c> (or by the empty-collections callback).</returns>
    internal Task<IReadOnlyList<OptionParameter>> RequestOptionParametersAsync(int reqId)
    {
        lock (_lock)
        {
            if (_optionParameters.Remove(reqId, out OptionParameterState? existing))
            {
                existing.Completion.TrySetException(new InvalidOperationException($"Option parameters request {reqId} is already pending."));
            }

            var state = new OptionParameterState();
            _optionParameters[reqId] = state;
            return state.Completion.Task;
        }
    }

    /// <summary>
    /// Removes a pending option parameters request and cancels its task.
    /// </summary>
    /// <param name="reqId">The request identifier to abandon.</param>
    internal void AbandonOptionParametersRequest(int reqId)
    {
        lock (_lock)
        {
            if (_optionParameters.Remove(reqId, out OptionParameterState? state))
            {
                state.Completion.TrySetCanceled();
            }
        }
    }

    /// <summary>
    /// Registers a pending contract details request.
    /// </summary>
    /// <param name="reqId">The request identifier sent to IB.</param>
    /// <returns>A task completed by <c>contractDetailsEnd</c>, after the grace period of silence, or on an error callback.</returns>
    internal Task<IReadOnlyList<ContractDetails>> RequestContractDetailsAsync(int reqId)
    {
        lock (_lock)
        {
            if (_contractDetails.Remove(reqId, out ContractDetailsState? existing))
            {
                existing.Completion.TrySetException(new InvalidOperationException($"Contract details request {reqId} is already pending."));
            }

            var state = new ContractDetailsState();
            state.GraceDurationMs = ContractDetailsGraceDurationMs;
            state.RequestId = reqId;
            _contractDetails[reqId] = state;
            StartContractDetailsGraceTimer(state);
            return state.Completion.Task;
        }
    }

    /// <summary>
    /// Removes a pending contract details request and cancels its task.
    /// </summary>
    /// <param name="reqId">The request identifier to abandon.</param>
    internal void AbandonContractDetailsRequest(int reqId)
    {
        lock (_lock)
        {
            if (_contractDetails.Remove(reqId, out ContractDetailsState? state))
            {
                CancelContractDetailsGraceTimer(state);
                state.Completion.TrySetCanceled();
            }
        }
    }

    /// <summary>
    /// Registers a pending snapshot market-data request.
    /// </summary>
    /// <param name="reqId">The request identifier sent to IB (used as the tickerId key).</param>
    /// <returns>A task completed when all fields arrive, <c>mktDataEnd</c> arrives, or the timeout elapses.</returns>
    internal Task<OptionSnapshot> RequestSnapshotMktDataAsync(int reqId)
    {
        lock (_lock)
        {
            if (_marketData.Remove(reqId, out MarketDataState? existing))
            {
                existing.Completion.TrySetException(new InvalidOperationException($"Snapshot market data request {reqId} is already pending."));
            }

            var state = new MarketDataState
            {
                TimeoutDurationMs = SnapshotMarketDataTimeoutDurationMs,
            };
            _marketData[reqId] = state;
            StartSnapshotMarketDataTimeout(state);
            return state.Completion.Task;
        }
    }

    /// <summary>
    /// Removes a pending snapshot market-data request and cancels its task.
    /// </summary>
    /// <param name="reqId">The request identifier to abandon.</param>
    internal void AbandonSnapshotMktDataRequest(int reqId)
    {
        lock (_lock)
        {
            if (_marketData.Remove(reqId, out MarketDataState? state))
            {
                CancelSnapshotMarketDataTimeout(state);
                state.Completion.TrySetCanceled();
            }
        }
    }

    /// <summary>
    /// Removes a pending symbol samples request and cancels its task.
    /// </summary>
    /// <param name="reqId">The request identifier to abandon.</param>
    internal void AbandonSymbolSamplesRequest(int reqId)
    {
        lock (_lock)
        {
            if (_symbolSamples.Remove(reqId, out var tcs))
            {
                tcs.TrySetCanceled();
            }
        }
    }

    /// <summary>
    /// Discards commission reports that never matched an execution fill. Used on disposal.
    /// </summary>
    internal void ClearBufferedCommissions()
    {
        lock (_lock)
        {
            _pendingCommissions.Clear();
        }
    }

    /// <summary>
    /// Fails every pending request. Used on disposal and when the reader detects a lost connection.
    /// </summary>
    /// <param name="exception">The exception to surface to callers.</param>
    internal void FailAllPending(Exception exception)
    {
        lock (_lock)
        {
            FailAllPendingLocked(exception);
        }

        FailApiReady(exception);
    }

    /// <summary>
    /// Returns whether a symbol samples request is still pending for the specified request ID.
    /// </summary>
    /// <param name="reqId">The request identifier.</param>
    /// <returns><c>true</c> if the request is still pending; otherwise <c>false</c>.</returns>
    internal bool HasPendingSymbolSamplesRequest(int reqId)
    {
        lock (_lock)
        {
            return _symbolSamples.ContainsKey(reqId);
        }
    }

    /// <summary>
    /// Registers a pending symbol samples request.
    /// </summary>
    /// <param name="reqId">The request identifier sent to IB.</param>
    /// <returns>A task completed by <c>symbolSamples</c> or faulted by an error callback.</returns>
    internal Task<ContractDescription[]> RequestSymbolSamplesAsync(int reqId)
    {
        lock (_lock)
        {
            if (_symbolSamples.Remove(reqId, out var existing))
            {
                existing.TrySetException(new InvalidOperationException($"Symbol samples request {reqId} is already pending."));
            }

            var tcs = new TaskCompletionSource<ContractDescription[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            _symbolSamples[reqId] = tcs;
            return tcs.Task;
        }
    }

    /// <summary>
    /// Starts a new API readiness cycle. Call before connecting, because TWS only sends
    /// <c>nextValidId</c> once per connection.
    /// </summary>
    internal void ResetApiReady()
    {
        lock (_lock)
        {
            // A fatal error from the previous connection must not poison the next readiness wait.
            _lastError = null;
        }

        Volatile.Write(ref _apiReady, CreateApiReadySource());
    }

    /// <summary>
    /// Creates the notifier used for one connection's API readiness.
    /// </summary>
    /// <returns>A fresh completion source.</returns>
    private static TaskCompletionSource<bool> CreateApiReadySource() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Computes the remaining quantity for an order, clamped to non-negative.
    /// IB does not expose RemainingQuantity; it must be derived from TotalQuantity - FilledQuantity.
    /// </summary>
    /// <param name="total">The validated total quantity.</param>
    /// <param name="filled">The validated filled quantity.</param>
    /// <returns>The remaining quantity, never negative.</returns>
    private static decimal ComputeRemainingQuantity(decimal total, decimal filled) =>
        total > filled ? total - filled : 0m;

    /// <summary>
    /// Determines whether an IB error code is an informational notice rather than a failure.
    /// </summary>
    /// <param name="errorCode">The IB error code.</param>
    /// <returns><c>true</c> when the code only needs to be logged.</returns>
    private static bool IsInformational(int errorCode) =>
        (errorCode >= 2100 && errorCode < 2200) || errorCode is 354 or 10091 or 10167 or 10168 or 10197;

    /// <summary>
    /// Determines whether a callback belongs to the requested account scope.
    /// </summary>
    /// <param name="requestedAccount">Requested account, or <c>null</c> for all accounts.</param>
    /// <param name="callbackAccount">Account reported by IB.</param>
    /// <returns><c>true</c> when the callback should be accepted.</returns>
    private static bool MatchesAccount(string? requestedAccount, string? callbackAccount) =>
        string.IsNullOrWhiteSpace(requestedAccount)
        || string.Equals(requestedAccount, callbackAccount, StringComparison.Ordinal);

    /// <summary>
    /// Creates a fill with commission values from a report without mutating a published record.
    /// </summary>
    /// <param name="fill">The original fill.</param>
    /// <param name="report">The commission report.</param>
    /// <returns>A new fill carrying the commission data.</returns>
    private static ExecutionFill WithCommission(ExecutionFill fill, CommissionReport report) =>
        fill with
        {
            Commission = ToDecimal(report.Commission),
            CommissionCurrency = NonEmpty(report.Currency) ?? string.Empty,
            RealizedPnL = ToDecimal(report.RealizedPNL),
            Yield = ToDecimal(report.Yield),
            YieldRedemptionDate = report.YieldRedemptionDate,
        };

    /// <summary>
    /// Fails a holdings state after an invalid required numeric value. Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="state">The pending holdings state.</param>
    /// <param name="detail">The failure detail.</param>
    private void FailHoldingsStateLocked(HoldingsState state, string detail)
    {
        _holdings = null;
        state.Completion.TrySetException(new InvalidOperationException(detail));
    }

    /// <summary>
    /// Applies buffered commissions to the fills of one request. Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="state">The completed executions state.</param>
    private void ApplyBufferedCommissionsLocked(ExecutionLotsState state)
    {
        for (int index = 0; index < state.ExecutionFills.Count; index++)
        {
            ExecutionFill fill = state.ExecutionFills[index];
            if (_pendingCommissions.Remove(fill.ExecId, out CommissionReport? report))
            {
                state.ExecutionFills[index] = WithCommission(fill, report);
            }
        }
    }

    /// <summary>
    /// Converts an open order's filled quantity, treating IB's <see cref="double.MaxValue"/>
    /// "not set" sentinel as zero while rejecting other non-numeric values.
    /// </summary>
    /// <param name="raw">The raw quantity from the IB order.</param>
    /// <param name="value">The converted quantity.</param>
    /// <returns><c>true</c> when the quantity is usable.</returns>
    private static bool TryConvertUnsetFilledQuantity(double raw, out decimal value)
    {
        if (!double.IsInfinity(raw) && raw >= double.MaxValue)
        {
            value = 0m;
            return true;
        }

        return TryToDecimal(raw, out value);
    }

    /// <summary>
    /// Converts an IB optional price to a decimal, treating the library sentinels as "not set".
    /// </summary>
    /// <param name="raw">The raw double from the IB order.</param>
    /// <param name="value">The converted price when it is set.</param>
    /// <returns><c>true</c> when the price is usable.</returns>
    private static bool TryConvertPrice(double raw, out decimal value)
    {
        // Order.LmtPrice/AuxPrice default to double.MaxValue (not NaN) when unset, and casting that
        // sentinel to decimal throws OverflowException inside the reader callback.
        if (!IsConvertible(raw))
        {
            value = 0m;
            return false;
        }

        value = ToDecimal(raw);
        return true;
    }

    /// <summary>
    /// Determines whether a double can be represented as a decimal without overflow.
    /// </summary>
    /// <param name="value">The IB value.</param>
    /// <returns><c>true</c> when the value can be converted.</returns>
    private static bool IsConvertible(double value) =>
        !double.IsNaN(value)
        && !double.IsInfinity(value)
        && value < double.MaxValue
        && value > double.MinValue
        && Math.Abs(value) <= MaxDecimalMagnitude;

    /// <summary>
    /// Attempts to convert an IB double to a decimal without overflowing on non-finite values.
    /// </summary>
    /// <param name="value">The IB value.</param>
    /// <param name="result">The converted value when successful.</param>
    /// <returns><c>true</c> when the value is representable as a decimal.</returns>
    private static bool TryToDecimal(double value, out decimal result)
    {
        if (!IsConvertible(value))
        {
            result = 0m;
            return false;
        }

        // Writing the shortest round-trippable form first removes binary floating point noise
        // (casting 123.45d directly yields 123.45000000000000284217m).
        return decimal.TryParse(
            value.ToString(CultureInfo.InvariantCulture),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out result);
    }

    /// <summary>
    /// Converts an optional IB double to a decimal. Required quantities and prices use
    /// <see cref="TryToDecimal"/> so invalid values never masquerade as real zeros.
    /// </summary>
    /// <param name="value">The IB value.</param>
    /// <returns>The decimal value, or zero when the optional input is not representable.</returns>
    private static decimal ToDecimal(double value) =>
        TryToDecimal(value, out decimal result) ? result : 0m;

    /// <summary>
    /// Resolves a display symbol from a contract.
    /// </summary>
    /// <param name="contract">The IB contract, which may be null.</param>
    /// <returns>The symbol, the local symbol as a fallback, or an empty string.</returns>
    private static string ResolveSymbol(Contract? contract)
    {
        if (contract is null)
        {
            return string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(contract.Symbol))
        {
            return contract.Symbol;
        }

        return string.IsNullOrWhiteSpace(contract.LocalSymbol) ? string.Empty : contract.LocalSymbol;
    }

    /// <summary>
    /// Resolves contract identity and option-specific fields from an IB <see cref="Contract"/>.
    /// </summary>
    /// <param name="contract">The IB contract, which may be null.</param>
    /// <returns>An <see cref="Instrument"/> populated from the contract, or a default instance when the contract is absent.</returns>
    private static Instrument ResolveInstrument(Contract? contract)
    {
        if (contract is null)
        {
            return new Instrument
            {
                SecurityType = string.Empty,
                ConId = 0,
                LocalSymbol = string.Empty,
                Exchange = string.Empty,
                TradingClass = string.Empty,
                PrimaryExchange = string.Empty,
            };
        }

        return new Instrument
        {
            SecurityType = NonEmpty(contract.SecType) ?? string.Empty,
            ConId = contract.ConId,
            LocalSymbol = NonEmpty(contract.LocalSymbol) ?? string.Empty,
            Exchange = NonEmpty(contract.Exchange) ?? string.Empty,
            LastTradeDateOrContractMonth = NonEmpty(contract.LastTradeDateOrContractMonth),
            Strike = contract.Strike > 0 && TryConvertPrice(contract.Strike, out decimal strikePrice) ? strikePrice : null,
            Right = NonEmpty(contract.Right),
            Multiplier = NonEmpty(contract.Multiplier),
            Currency = NonEmpty(contract.Currency),
            TradingClass = NonEmpty(contract.TradingClass),
            PrimaryExchange = NonEmpty(contract.PrimaryExch),
        };
    }

    /// <summary>
    /// Returns the value when it carries content, otherwise <c>null</c>.
    /// </summary>
    /// <param name="value">The candidate value.</param>
    /// <returns>The value or <c>null</c>.</returns>
    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// Parses an IB execution timestamp, which is TWS-local time without an offset.
    /// </summary>
    /// <param name="raw">The raw execution time string.</param>
    /// <returns>The parsed timestamp, or <c>null</c> when unparseable.</returns>
    private static DateTimeOffset? ParseExecutionTime(string? raw)
    {
        if (!string.IsNullOrWhiteSpace(raw)
            && DateTimeOffset.TryParseExact(raw, ExecutionTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTimeOffset parsed))
        {
            return parsed;
        }

        // Do not invent a timestamp; null is the explicit "unknown" value.
        Console.Error.WriteLine($"[IB] could not parse execution time '{raw}'.");
        return null;
    }

    /// <summary>
    /// Marks the API session as ready to accept requests.
    /// </summary>
    private void CompleteApiReady() => Volatile.Read(ref _apiReady).TrySetResult(true);

    /// <summary>
    /// Fails the API readiness wait so callers do not have to wait out the whole timeout.
    /// </summary>
    /// <param name="exception">The exception to surface.</param>
    private void FailApiReady(Exception exception) =>
        Volatile.Read(ref _apiReady).TrySetException(exception);

    /// <summary>
    /// Fails and removes every pending request. Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="exception">The exception to surface.</param>
    private void FailAllPendingLocked(Exception exception)
    {
        foreach (AccountSummaryState state in _accountSummaries.Values)
        {
            state.Completion.TrySetException(exception);
        }

        _accountSummaries.Clear();

        foreach (TradesState state in _trades.Values)
        {
            state.Completion.TrySetException(exception);
        }

        _trades.Clear();

        foreach (ExecutionLotsState state in _executionLots.Values)
        {
            state.Completion.TrySetException(exception);
        }

        _executionLots.Clear();

        _holdings?.Completion.TrySetException(exception);
        _holdings = null;

        _openOrdersState?.Completion.TrySetException(exception);
        _openOrdersState = null;

        if (_drainingOpenOrdersState is { } drainState)
        {
            _drainingOpenOrdersState = null;
            _drainTask?.TrySetResult(true);
            _drainTask = null;
            drainState.Completion.TrySetException(exception);
        }

        _historicalData?.Completion.TrySetException(exception);
        _historicalData = null;

        foreach (OptionParameterState state in _optionParameters.Values)
        {
            state.Completion.TrySetException(exception);
        }

        _optionParameters.Clear();

        foreach (ContractDetailsState state in _contractDetails.Values)
        {
            CancelContractDetailsGraceTimer(state);
            state.Completion.TrySetException(exception);
        }

        _contractDetails.Clear();

        foreach (MarketDataState state in _marketData.Values)
        {
            CancelSnapshotMarketDataTimeout(state);
            state.Completion.TrySetException(exception);
        }

        _marketData.Clear();

        foreach (TaskCompletionSource<ContractDescription[]> tcs in _symbolSamples.Values)
        {
            tcs.TrySetException(exception);
        }

        _symbolSamples.Clear();
    }

    /// <summary>
    /// Fails a pending account summary request. Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="reqId">The request identifier.</param>
    /// <param name="exception">The exception to surface.</param>
    /// <returns><c>true</c> when a request was failed.</returns>
    private bool FailAccountSummary(int reqId, Exception exception)
    {
        if (!_accountSummaries.Remove(reqId, out AccountSummaryState? state))
        {
            return false;
        }

        state.Completion.TrySetException(exception);
        return true;
    }

    /// <summary>
    /// Fails a pending executions request. Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="reqId">The request identifier.</param>
    /// <param name="exception">The exception to surface.</param>
    /// <returns><c>true</c> when a request was failed.</returns>
    private bool FailTrades(int reqId, Exception exception)
    {
        if (!_trades.Remove(reqId, out TradesState? state))
        {
            return false;
        }

        state.Completion.TrySetException(exception);
        return true;
    }

    /// <summary>
    /// Fails a pending executions request. Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="reqId">The request identifier.</param>
    /// <param name="exception">The exception to surface.</param>
    /// <returns><c>true</c> when a request was failed.</returns>
    private bool FailExecutions(int reqId, Exception exception)
    {
        if (!_executionLots.Remove(reqId, out ExecutionLotsState? state))
        {
            return false;
        }

        state.Completion.TrySetException(exception);
        return true;
    }

    /// <summary>
    /// Fails the pending historical data request if one is active. Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="reqId">The request identifier (used for logging).</param>
    /// <param name="exception">The exception to surface.</param>
    /// <returns><c>true</c> when a request was failed.</returns>
    private bool FailHistoricalData(int reqId, Exception exception)
    {
        if (_historicalData is not { } state)
        {
            return false;
        }

        Console.Error.WriteLine($"[IB] historical data error id={reqId}: {exception.Message}");
        _historicalData = null;
        state.Completion.TrySetException(exception);
        return true;
    }

    /// <summary>
    /// Fails a pending historical data request. Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="state">The pending historical data state.</param>
    /// <param name="detail">The failure detail.</param>
    private void FailHistoricalDataLocked(HistoricalDataState state, string detail)
    {
        _historicalData = null;
        state.Completion.TrySetException(new InvalidOperationException(detail));
    }

    /// <summary>
    /// Fails a pending option parameters request. Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="reqId">The request identifier.</param>
    /// <param name="exception">The exception to surface.</param>
    /// <returns><c>true</c> when a request was failed.</returns>
    private bool FailOptionParameters(int reqId, Exception exception)
    {
        if (!_optionParameters.Remove(reqId, out OptionParameterState? state))
        {
            return false;
        }

        state.Completion.TrySetException(exception);
        return true;
    }

    /// <summary>
    /// Fails a pending contract-details request. Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="reqId">The request identifier.</param>
    /// <param name="exception">The exception to surface.</param>
    /// <returns><c>true</c> when a request was failed.</returns>
    private bool FailContractDetails(int reqId, Exception exception)
    {
        if (!_contractDetails.Remove(reqId, out ContractDetailsState? state))
        {
            return false;
        }

        CancelContractDetailsGraceTimer(state);
        state.Completion.TrySetException(exception);
        return true;
    }

    /// <summary>
    /// Fails a pending snapshot market-data request. Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="reqId">The request identifier.</param>
    /// <param name="exception">The exception to surface.</param>
    /// <returns><c>true</c> when a request was failed.</returns>
    private bool FailSnapshotMarketData(int reqId, Exception exception)
    {
        if (!_marketData.Remove(reqId, out MarketDataState? state))
        {
            return false;
        }

        CancelSnapshotMarketDataTimeout(state);
        state.Completion.TrySetException(exception);
        return true;
    }

    /// <summary>
    /// Fails a pending symbol-samples request. Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="reqId">The request identifier.</param>
    /// <param name="exception">The exception to surface.</param>
    /// <returns><c>true</c> when a request was failed.</returns>
    private bool FailSymbolSamples(int reqId, Exception exception)
    {
        if (!_symbolSamples.Remove(reqId, out var tcs))
        {
            return false;
        }

        tcs.TrySetException(exception);
        return true;
    }

    /// <summary>
    /// Starts (or restarts) the silence grace timer for a contract-details request.
    /// Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="state">The pending contract-details state.</param>
    private void StartContractDetailsGraceTimer(ContractDetailsState state)
    {
        state.Timer = new Timer(
            state =>
            {
                var s = (ContractDetailsState)state!;
                lock (_lock)
                {
                    if (s.Timer is not null && !s.Completion.Task.IsCompleted)
                    {
                        s.Timer.Dispose();
                        s.Timer = null;
                        _contractDetails.Remove(s.RequestId, out _);
                        s.Completion.TrySetResult(s.Details.ToArray().AsReadOnly());
                    }
                }
            },
            state,
            state.GraceDurationMs,
            Timeout.Infinite);
    }

    /// <summary>
    /// Resets the grace timer so it fires again after the configured duration.
    /// Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="state">The pending contract-details state.</param>
    private void ResetContractDetailsGraceTimer(ContractDetailsState state)
    {
        lock (_lock)
        {
            if (state.Timer is not null)
            {
                state.Timer.Change(state.GraceDurationMs, Timeout.Infinite);
            }
        }
    }

    /// <summary>
    /// Cancels the grace timer for a contract-details request.
    /// Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="state">The pending contract-details state.</param>
    private void CancelContractDetailsGraceTimer(ContractDetailsState state)
    {
        lock (_lock)
        {
            state.Timer?.Dispose();
            state.Timer = null;
        }
    }

    /// <summary>
    /// Starts the timeout timer for a snapshot market-data request.
    /// Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="state">The pending snapshot market-data state.</param>
    private void StartSnapshotMarketDataTimeout(MarketDataState state)
    {
        state.Timer = new Timer(
            state =>
            {
                var s = (MarketDataState)state!;
                lock (_lock)
                {
                    if (s.Timer is not null && !s.Completion.Task.IsCompleted)
                    {
                        s.Timer.Dispose();
                        s.Timer = null;
                        s.Completion.TrySetResult(new OptionSnapshot(s.Bid, s.Ask, s.Last));
                    }
                }
            },
            state,
            state.TimeoutDurationMs,
            Timeout.Infinite);
    }

    /// <summary>
    /// Cancels the timeout timer for a snapshot market-data request.
    /// Callers must hold <see cref="_lock"/>.
    /// </summary>
    /// <param name="state">The pending snapshot market-data state.</param>
    private void CancelSnapshotMarketDataTimeout(MarketDataState state)
    {
        lock (_lock)
        {
            state.Timer?.Dispose();
            state.Timer = null;
        }
    }

    /// <summary>
    /// Parses an IB <see cref="IBApi.Bar"/> into a <see cref="Candle"/> and appends it
    /// to the pending bar list. Returns <c>false</c> when any bar value is non-numeric.
    /// </summary>
    /// <param name="state">The pending historical data state.</param>
    /// <param name="bar">The raw bar from IB.</param>
    /// <returns><c>true</c> when the bar was successfully parsed.</returns>
    private static bool TryParseBar(HistoricalDataState state, IBApi.Bar bar)
    {
        if (bar is null)
        {
            return false;
        }

        // Parse the IB timestamp (format: "yyyyMMdd HH:mm:ss" or "yyyyMMdd" for daily bars).
        if (string.IsNullOrWhiteSpace(bar.Time)
            || !DateTimeOffset.TryParseExact(
                bar.Time,
                new[] { "yyyyMMdd HH:mm:ss", "yyyyMMdd" },
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal,
                out DateTimeOffset timestamp))
        {
            Console.Error.WriteLine($"[IB] could not parse historical bar timestamp '{bar.Time}'.");
            return false;
        }

        // Convert OHLCV values using the same safe decimal conversion as other callbacks.
        if (!TryToDecimal(bar.Open, out decimal open)
            || !TryToDecimal(bar.High, out decimal high)
            || !TryToDecimal(bar.Low, out decimal low)
            || !TryToDecimal(bar.Close, out decimal close)
            || bar.Volume < 0)
        {
            return false;
        }

        state.Bars.Add(new Candle
        {
            Timestamp = timestamp,
            Open = open,
            High = high,
            Low = low,
            Close = close,
            Volume = bar.Volume,
        });

        return true;
    }

    /// <summary>
    /// Mutable state for a single account summary request.
    /// </summary>
    private sealed class AccountSummaryState
    {
        public AccountSummaryState()
        {
            Completion = new TaskCompletionSource<SummaryResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public TaskCompletionSource<SummaryResult> Completion { get; }

        public Dictionary<string, (string value, string currency)> Data { get; } = new(StringComparer.Ordinal);

        public string AccountId { get; set; } = string.Empty;
    }

    /// <summary>
    /// Mutable state for a single executions request.
    /// </summary>
    private sealed class TradesState
    {
        public TradesState(string? accountId)
        {
            AccountId = accountId;
            Completion = new TaskCompletionSource<IReadOnlyList<Trade>>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public string? AccountId { get; }

        public TaskCompletionSource<IReadOnlyList<Trade>> Completion { get; }

        public List<Trade> Trades { get; } = new();
    }

    /// <summary>
    /// Mutable state for a single execution fills request.
    /// </summary>
    private sealed class ExecutionLotsState
    {
        public ExecutionLotsState(string? accountId)
        {
            AccountId = accountId;
            Completion = new TaskCompletionSource<IReadOnlyList<ExecutionFill>>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public string? AccountId { get; }

        public TaskCompletionSource<IReadOnlyList<ExecutionFill>> Completion { get; }

        public List<ExecutionFill> ExecutionFills { get; } = new();
    }

    /// <summary>
    /// Mutable state for the holdings download driven by account updates.
    /// </summary>
    private sealed class HoldingsState
    {
        public HoldingsState(string? accountId)
        {
            AccountId = accountId;
            Completion = new TaskCompletionSource<IReadOnlyList<PortfolioHolding>>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public string? AccountId { get; }

        public TaskCompletionSource<IReadOnlyList<PortfolioHolding>> Completion { get; }

        public List<PortfolioHolding> Holdings { get; } = new();

        public void Complete() => Completion.TrySetResult(Holdings.AsReadOnly());
    }

    /// <summary>
    /// Mutable state and generation token for a single open-orders request. <c>openOrder</c>
    /// callbacks carry no request id, so only callbacks for the active state instance are accepted.
    /// Replacing the state on abandon or completion isolates a later snapshot from late callbacks.
    /// </summary>
    private sealed class OpenOrdersState
    {
        public OpenOrdersState(string? accountId)
        {
            AccountId = accountId;
            Completion = new TaskCompletionSource<IReadOnlyList<OpenOrder>>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public string? AccountId { get; }

        public TaskCompletionSource<IReadOnlyList<OpenOrder>> Completion { get; }

        public List<OpenOrder> Orders { get; } = new();

        public Exception? Error { get; set; }

        public void Complete()
        {
            if (Error is { } error)
            {
                Completion.TrySetException(error);
                return;
            }

            Completion.TrySetResult(new List<OpenOrder>(Orders).AsReadOnly());
        }
    }

    /// <summary>
    /// Mutable state for a single historical data request.
    /// </summary>
    private sealed class HistoricalDataState
    {
        public HistoricalDataState()
        {
            Completion = new TaskCompletionSource<IReadOnlyList<Candle>>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public TaskCompletionSource<IReadOnlyList<Candle>> Completion { get; }

        public List<Candle> Bars { get; } = new();
    }

    /// <summary>
    /// Mutable state for a single option parameters request.
    /// </summary>
    private sealed class OptionParameterState
    {
        public OptionParameterState()
        {
            Completion = new TaskCompletionSource<IReadOnlyList<OptionParameter>>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public TaskCompletionSource<IReadOnlyList<OptionParameter>> Completion { get; }

        public List<OptionParameter> Parameters { get; } = new();
    }

    /// <summary>
    /// Mutable state for a single contract-details request.
    /// </summary>
    private sealed class ContractDetailsState
    {
        public ContractDetailsState()
        {
            Completion = new TaskCompletionSource<IReadOnlyList<ContractDetails>>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public TaskCompletionSource<IReadOnlyList<ContractDetails>> Completion { get; }

        public List<ContractDetails> Details { get; } = new();

        /// <summary>
        /// Gets or sets the request identifier for this pending contract-details request.
        /// </summary>
        public int RequestId { get; set; }

        /// <summary>
        /// Gets or sets the configured grace duration in milliseconds.
        /// </summary>
        public int GraceDurationMs { get; set; }

        /// <summary>
        /// Gets or sets the silence grace timer.
        /// </summary>
        public Timer? Timer { get; set; }
    }

    /// <summary>
    /// Mutable state for a single snapshot market-data request.
    /// </summary>
    private sealed class MarketDataState
    {
        public MarketDataState()
        {
            Completion = new TaskCompletionSource<OptionSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
            TimeoutDurationMs = 5000;
        }

        public TaskCompletionSource<OptionSnapshot> Completion { get; }

        /// <summary>
        /// Gets or sets the latest bid price, or <c>null</c> if not yet received.
        /// </summary>
        public double? Bid { get; set; }

        /// <summary>
        /// Gets or sets the latest ask price, or <c>null</c> if not yet received.
        /// </summary>
        public double? Ask { get; set; }

        /// <summary>
        /// Gets or sets the latest last/trade price, or <c>null</c> if not yet received.
        /// </summary>
        public double? Last { get; set; }

        /// <summary>
        /// Gets or sets the configured timeout duration in milliseconds.
        /// </summary>
        public int TimeoutDurationMs { get; set; }

        /// <summary>
        /// Gets or sets the snapshot timeout timer.
        /// </summary>
        public Timer? Timer { get; set; }
    }
}
