using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Models;

#pragma warning disable SA1214 // Readonly fields should appear before non-readonly fields — natural grouping of related fields takes precedence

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
    private readonly List<OpenOrder> _openOrders = new();
    private HoldingsState? _holdings;
    private TaskCompletionSource<IReadOnlyList<OpenOrder>>? _openOrdersCompletion;
    private TaskCompletionSource<bool> _apiReady = CreateApiReadySource();
    private string _accountCurrency = "USD";
    private string _primaryAccount = string.Empty;
    private string? _lastError;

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

        var exception = new InvalidOperationException($"IB error {errorCode}: {errorMsg}");

        lock (_lock)
        {
            if (id > 0)
            {
                // Specific request error — fail only the request registered under this id.
                bool failed = FailAccountSummary(id, exception);
                failed |= FailTrades(id, exception);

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
            if (_holdings is null)
            {
                Console.Error.WriteLine($"[IB] updatePortfolio for account '{accountName}' with no pending holdings request.");
                return;
            }

            _holdings.Holdings.Add(new PortfolioHolding
            {
                Symbol = ResolveSymbol(contract),
                Quantity = ToDecimal(position),
                AveragePrice = ToDecimal(averageCost),
                MarketPrice = ToDecimal(marketPrice),
                UnrealizedPnL = ToDecimal(unrealizedPNL),
                RealizedPnL = ToDecimal(realizedPNL),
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
            if (!string.IsNullOrWhiteSpace(account))
            {
                _primaryAccount = account;
            }

            if (_holdings is null)
            {
                Console.Error.WriteLine($"[IB] accountDownloadEnd for account '{account}' with no pending holdings request.");
                return;
            }

            HoldingsState state = _holdings;
            _holdings = null;
            state.Completion.TrySetResult(state.Holdings.AsReadOnly());
        }
    }

    /// <inheritdoc/>
    public override void openOrder(int orderId, Contract contract, Order order, OrderState orderState)
    {
        lock (_lock)
        {
            if (_openOrdersCompletion is null)
            {
                Console.Error.WriteLine($"[IB] openOrder {orderId} with no pending open orders request.");
                return;
            }

            // IB may send orderId=0 for manually-placed orders that predate the API session.
            // In that case fall back to the stable PermId (per-order permanent id assigned by IB).
            int resolvedId = orderId;
            if (resolvedId <= 0 && order?.PermId > 0)
            {
                resolvedId = order.PermId;
            }

            _openOrders.Add(new OpenOrder
            {
                OrderId = resolvedId,
                Symbol = ResolveSymbol(contract),
                Quantity = ToDecimal(order?.TotalQuantity ?? 0),
                LimitPrice = order is not null && TryConvertPrice(order.LmtPrice, out decimal limitPrice) ? limitPrice : null,
                Status = NonEmpty(orderState?.Status) ?? "Unknown",

                // IB does not supply the submission time in this callback; record when it was observed.
                SubmittedAt = DateTimeOffset.UtcNow,
                AccountId = NonEmpty(order?.Account) ?? string.Empty,
                Action = NonEmpty(order?.Action) ?? string.Empty,
                OpenClose = NonEmpty(order?.OpenClose),
                FilledQuantity = ToDecimal(order?.FilledQuantity ?? 0),
                RemainingQuantity = ComputeRemainingQuantity(order),
                Instrument = ResolveInstrument(contract),
            });
        }
    }

    /// <inheritdoc/>
    public override void openOrderEnd()
    {
        lock (_lock)
        {
            if (_openOrdersCompletion is null)
            {
                // May arrive after the client abandons the request and cancels locally.
                return;
            }

            TaskCompletionSource<IReadOnlyList<OpenOrder>> completion = _openOrdersCompletion;
            _openOrdersCompletion = null;
            completion.TrySetResult(new List<OpenOrder>(_openOrders).AsReadOnly());
            _openOrders.Clear();
        }
    }

    /// <inheritdoc/>
    public override void execDetails(int reqId, Contract contract, Execution execution)
    {
        lock (_lock)
        {
            // Populate TradesState for GetTradesAsync callers.
            if (_trades.TryGetValue(reqId, out TradesState? tradesState))
            {
                tradesState.Trades.Add(new Trade
                {
                    // IB has no dedicated integer execution id. PermId is the stable per-order id, while
                    // ExecId remains the execution-level unique key.
                    TradeId = execution.PermId != 0 ? execution.PermId : execution.OrderId,
                    ExecId = execution.ExecId ?? string.Empty,
                    Symbol = ResolveSymbol(contract),
                    Quantity = ToDecimal(execution.Shares),
                    Price = ToDecimal(execution.Price),
                    ExecutionTime = ParseExecutionTime(execution.Time),
                    Side = NonEmpty(execution.Side) ?? "Unknown",
                    Instrument = ResolveInstrument(contract),
                });
            }

            // Populate ExecutionLotsState for GetExecutionLotsAsync callers.
            if (_executionLots.TryGetValue(reqId, out ExecutionLotsState? lotsState))
            {
                lotsState.ExecutionFills.Add(new ExecutionFill
                {
                    OrderId = execution.OrderId,
                    PermId = execution.PermId,
                    ClientId = execution.ClientId,
                    ExecId = execution.ExecId ?? string.Empty,
                    Time = ParseExecutionTime(execution.Time),
                    Account = NonEmpty(execution.AcctNumber) ?? string.Empty,
                    Exchange = NonEmpty(execution.Exchange) ?? string.Empty,
                    Side = NonEmpty(execution.Side) ?? string.Empty,
                    Quantity = ToDecimal(execution.Shares),
                    Price = ToDecimal(execution.Price),
                    CumulativeQuantity = ToDecimal(execution.CumQty),
                    AveragePrice = ToDecimal(execution.AvgPrice),
                    Symbol = ResolveSymbol(contract),
                    Instrument = ResolveInstrument(contract),
                    Commission = 0m,
                    CommissionCurrency = string.Empty,
                    RealizedPnL = 0m,
                    Yield = 0m,
                    YieldRedemptionDate = 0,
                    ModelCode = NonEmpty(execution.ModelCode) ?? string.Empty,
                    OrderReference = NonEmpty(execution.OrderRef) ?? string.Empty,
                    EconomicValueRule = execution.EvRule,
                    EconomicValueMultiplier = execution.EvMultiplier,
                    LastLiquidity = execution.LastLiquidity?.ToString() ?? string.Empty,
                });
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

            // Handle execution lots request completion.
            if (_executionLots.Remove(reqId, out ExecutionLotsState? lotsState))
            {
                lotsState.Completion.TrySetResult(lotsState.ExecutionFills.AsReadOnly());
            }
        }
    }

    /// <inheritdoc/>
    public override void commissionReport(CommissionReport commissionReport)
    {
        lock (_lock)
        {
            string execId = commissionReport.ExecId ?? string.Empty;

            // If an execution lots request is pending, apply the commission immediately.
            ExecutionFill? target = _executionLots.Values
                .SelectMany(s => s.ExecutionFills)
                .FirstOrDefault(f => string.Equals(f.ExecId, execId, StringComparison.Ordinal));

            if (target != null)
            {
                target.Commission = ToDecimal(commissionReport.Commission);
                target.CommissionCurrency = NonEmpty(commissionReport.Currency) ?? string.Empty;
                target.RealizedPnL = ToDecimal(commissionReport.RealizedPNL);
                target.Yield = ToDecimal(commissionReport.Yield);
                target.YieldRedemptionDate = commissionReport.YieldRedemptionDate;
            }

            // Otherwise buffer it in case the execDetails callback already ran.
            if (_executionLots.Count == 0)
            {
                _pendingCommissions[execId] = commissionReport;
            }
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
    /// <returns>A task completed by <c>accountDownloadEnd</c>.</returns>
    internal Task<IReadOnlyList<PortfolioHolding>> RequestHoldingsAsync()
    {
        lock (_lock)
        {
            if (_holdings is { } previous)
            {
                previous.Completion.TrySetException(new InvalidOperationException("A holdings request is already pending."));
            }

            var state = new HoldingsState();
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
    /// <returns>A task completed by <c>openOrderEnd</c>.</returns>
    internal Task<IReadOnlyList<OpenOrder>> RequestOpenOrdersAsync()
    {
        lock (_lock)
        {
            _openOrdersCompletion?.TrySetException(new InvalidOperationException("An open orders request is already pending."));
            _openOrders.Clear();

            var completion = new TaskCompletionSource<IReadOnlyList<OpenOrder>>(TaskCreationOptions.RunContinuationsAsynchronously);
            _openOrdersCompletion = completion;
            return completion.Task;
        }
    }

    /// <summary>
    /// Removes the pending open orders request and cancels its task.
    /// </summary>
    internal void AbandonOpenOrdersRequest()
    {
        lock (_lock)
        {
            if (_openOrdersCompletion is { } completion)
            {
                _openOrdersCompletion = null;
                _openOrders.Clear();
                completion.TrySetCanceled();
            }
        }
    }

    /// <summary>
    /// Registers a pending executions (trades) request.
    /// </summary>
    /// <param name="reqId">The request identifier sent to IB.</param>
    /// <returns>A task completed by <c>execDetailsEnd</c> or faulted by an error callback.</returns>
    internal Task<IReadOnlyList<Trade>> RequestTradesAsync(int reqId)
    {
        lock (_lock)
        {
            if (_trades.Remove(reqId, out TradesState? existing))
            {
                existing.Completion.TrySetException(new InvalidOperationException($"Trades request {reqId} is already pending."));
            }

            var state = new TradesState();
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
    /// Registers a pending execution lots request.
    /// </summary>
    /// <param name="reqId">The request identifier sent to IB.</param>
    /// <returns>A task completed by <c>execDetailsEnd</c> or faulted by an error callback.</returns>
    internal Task<IReadOnlyList<ExecutionFill>> RequestExecutionLotsAsync(int reqId)
    {
        lock (_lock)
        {
            if (_executionLots.Remove(reqId, out ExecutionLotsState? existing))
            {
                existing.Completion.TrySetException(new InvalidOperationException($"Execution lots request {reqId} is already pending."));
            }

            var state = new ExecutionLotsState();
            _executionLots[reqId] = state;
            return state.Completion.Task;
        }
    }

    /// <summary>
    /// Removes a pending execution lots request and cancels its task.
    /// </summary>
    /// <param name="reqId">The request identifier to abandon.</param>
    internal void AbandonExecutionLotsRequest(int reqId)
    {
        lock (_lock)
        {
            if (_executionLots.Remove(reqId, out ExecutionLotsState? state))
            {
                state.Completion.TrySetCanceled();
            }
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
    /// Starts a new API readiness cycle. Call before connecting, because TWS only sends
    /// <c>nextValidId</c> once per connection.
    /// </summary>
    internal void ResetApiReady() => Volatile.Write(ref _apiReady, CreateApiReadySource());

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
    /// <param name="order">The IB order, which may be null.</param>
    /// <returns>The remaining quantity, never negative.</returns>
    private static decimal ComputeRemainingQuantity(Order? order)
    {
        decimal total = ToDecimal(order?.TotalQuantity ?? 0);
        decimal filled = ToDecimal(order?.FilledQuantity ?? 0);
        return total > filled ? total - filled : 0m;
    }

    /// <summary>
    /// Determines whether an IB error code is an informational notice rather than a failure.
    /// </summary>
    /// <param name="errorCode">The IB error code.</param>
    /// <returns><c>true</c> when the code only needs to be logged.</returns>
    private static bool IsInformational(int errorCode) =>
        (errorCode >= 2100 && errorCode < 2200) || errorCode is 10167 or 10168 or 10197;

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
    /// Converts an IB double to a decimal without overflowing on non-finite values.
    /// </summary>
    /// <param name="value">The IB value.</param>
    /// <returns>The decimal value, or zero when the input is not representable.</returns>
    private static decimal ToDecimal(double value)
    {
        if (!IsConvertible(value))
        {
            return 0m;
        }

        // Writing the shortest round-trippable form first removes binary floating point noise
        // (casting 123.45d directly yields 123.45000000000000284217m).
        return decimal.TryParse(
            value.ToString(CultureInfo.InvariantCulture),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out decimal parsed)
            ? parsed
            : 0m;
    }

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
    /// Parses an IB execution timestamp, which is TWS‑local time without an offset.
    /// </summary>
    /// <param name="raw">The raw execution time string.</param>
    /// <returns>The parsed timestamp, or <see cref="DateTimeOffset.MinValue"/> when unparseable.</returns>
    private static DateTimeOffset ParseExecutionTime(string? raw)
    {
        if (!string.IsNullOrWhiteSpace(raw)
            && DateTimeOffset.TryParseExact(raw, ExecutionTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTimeOffset parsed))
        {
            return parsed;
        }

        // Do not invent a timestamp; MinValue signals "unknown" to the caller.
        Console.Error.WriteLine($"[IB] could not parse execution time '{raw}'.");
        return DateTimeOffset.MinValue;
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
    /// <param name="exception">The exception to surface to callers.</param>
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

        _openOrdersCompletion?.TrySetException(exception);
        _openOrdersCompletion = null;
        _openOrders.Clear();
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
        public TradesState()
        {
            Completion = new TaskCompletionSource<IReadOnlyList<Trade>>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public TaskCompletionSource<IReadOnlyList<Trade>> Completion { get; }

        public List<Trade> Trades { get; } = new();
    }

    /// <summary>
    /// Mutable state for a single execution lots request.
    /// </summary>
    private sealed class ExecutionLotsState
    {
        public ExecutionLotsState()
        {
            Completion = new TaskCompletionSource<IReadOnlyList<ExecutionFill>>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public TaskCompletionSource<IReadOnlyList<ExecutionFill>> Completion { get; }

        public List<ExecutionFill> ExecutionFills { get; } = new();
    }

    /// <summary>
    /// Mutable state for the holdings download driven by account updates.
    /// </summary>
    private sealed class HoldingsState
    {
        public HoldingsState()
        {
            Completion = new TaskCompletionSource<IReadOnlyList<PortfolioHolding>>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public TaskCompletionSource<IReadOnlyList<PortfolioHolding>> Completion { get; }

        public List<PortfolioHolding> Holdings { get; } = new();
    }
}
