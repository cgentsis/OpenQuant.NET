using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Models;

#pragma warning disable SA1214 // Readonly fields should appear before non-readonly fields — natural grouping of related fields takes precedence
#pragma warning disable SA1313 // Parameters in records should use PascalCase for public properties

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Internal EWrapper implementation that translates IB callbacks into Task‑based results.
/// Each request creates a TaskCompletionSource which is completed when the corresponding
/// "end" callback arrives (e.g., <c>accountSummaryEnd</c>, <c>positionEnd</c>, etc.).
/// The wrapper supports concurrent overlapping requests via per‑request TCS keyed by <c>reqId</c>.
/// </summary>
internal sealed class EWrapperImpl : DefaultEWrapper
{
    private readonly Lock _lock = new();

    // Account summary request handling — keyed by reqId for concurrent support.
    private readonly Dictionary<int, TaskCompletionSource<SummaryResult>> _accountSummaryTcs = new();
    private readonly Dictionary<int, Dictionary<string, (string value, string currency)>> _accountSummaryData = new();

    // Positions (holdings) request handling.
    private readonly List<PortfolioHolding> _positions = new();
    private TaskCompletionSource<IReadOnlyList<PortfolioHolding>>? _positionsTcs;

    // Open orders request handling.
    private readonly List<OpenOrder> _openOrders = new();
    private TaskCompletionSource<IReadOnlyList<OpenOrder>>? _openOrdersTcs;

    // Executions (trades) request handling — keyed by reqId for concurrent support.
    private readonly Dictionary<int, TaskCompletionSource<TradesResult>> _tradesTcs = new();
    private readonly Dictionary<int, List<Trade>> _tradesData = new();

    /// <summary>
    /// Holds account summary data along with the account identifier.
    /// </summary>
    internal record SummaryResult(
        Dictionary<string, (string value, string currency)> Data,
        string AccountId);

    /// <summary>
    /// Holds trades along with the account identifier.
    /// </summary>
    internal record TradesResult(
        IReadOnlyList<Trade> Trades,
        string AccountId);

    // Request creation helpers — called by the client before sending an IB request.
    public Task<Dictionary<string, (string value, string currency)>> RequestAccountSummaryAsync(int reqId, string account)
    {
        lock (_lock)
        {
            if (_accountSummaryTcs.TryGetValue(reqId, out var existing))
            {
                // A prior request for this reqId is still pending — fail it to avoid orphaning.
                existing.TrySetException(new InvalidOperationException($"Account summary request {reqId} already pending"));
                _accountSummaryTcs.Remove(reqId);
                _accountSummaryData.Remove(reqId);
            }

            _accountSummaryData[reqId] = new Dictionary<string, (string value, string currency)>();
            var tcs = new TaskCompletionSource<SummaryResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _accountSummaryTcs[reqId] = tcs;

            // Wrap the data task in one that includes the account ID.
            return tcs.Task.ContinueWith(
                t => new SummaryResult(
                    t.Result.Data,
                    t.Result.AccountId),
                TaskContinuationOptions.ExecuteSynchronously)
                .ContinueWith(
                t =>
                {
                    // Extract just the data dictionary for the caller.
                    return t.Result.Data;
                },
                TaskContinuationOptions.ExecuteSynchronously);
        }
    }

    /// <summary>
    /// Stores the account identifier for the current account summary request.
    /// Called by the client to set the account ID that was used for the request.
    /// </summary>
    public void SetAccountSummaryAccountId(int reqId, string account)
    {
        lock (_lock)
        {
            if (_accountSummaryData.TryGetValue(reqId, out var data))
            {
                // Store account in a special tag so we can retrieve it later.
                data["__AccountId__"] = (account, string.Empty);
            }
        }
    }

    public Task<IReadOnlyList<PortfolioHolding>> RequestHoldingsAsync()
    {
        lock (_lock)
        {
            _positions.Clear();
            _positionsTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return _positionsTcs.Task;
        }
    }

    public Task<IReadOnlyList<OpenOrder>> RequestOpenOrdersAsync()
    {
        lock (_lock)
        {
            _openOrders.Clear();
            _openOrdersTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return _openOrdersTcs.Task;
        }
    }

    public Task<TradesResult> RequestTradesAsync(int reqId)
    {
        lock (_lock)
        {
            if (_tradesTcs.TryGetValue(reqId, out var existing))
            {
                existing.TrySetException(new InvalidOperationException($"Trades request {reqId} already pending"));
                _tradesTcs.Remove(reqId);
                _tradesData.Remove(reqId);
            }

            _tradesData[reqId] = new List<Trade>();
            var tcs = new TaskCompletionSource<TradesResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _tradesTcs[reqId] = tcs;
            return tcs.Task;
        }
    }

    // Callback overrides — they fill the temporary collections above.
    public override void accountSummary(int reqId, string account, string tag, string value, string currency)
    {
        lock (_lock)
        {
            if (_accountSummaryData.TryGetValue(reqId, out var data))
            {
                data[tag] = (value, currency);
            }
        }
    }

    public override void accountSummaryEnd(int reqId)
    {
        lock (_lock)
        {
            if (_accountSummaryTcs.TryGetValue(reqId, out var tcs) && _accountSummaryData.TryGetValue(reqId, out var data))
            {
                var accountId = data.TryGetValue("__AccountId__", out var acctPair) ? acctPair.value : string.Empty;
                tcs.TrySetResult(new SummaryResult(new Dictionary<string, (string value, string currency)>(data), accountId));
                _accountSummaryTcs.Remove(reqId);
                _accountSummaryData.Remove(reqId);
            }
        }
    }

    public override void position(string account, Contract contract, double pos, double avgCost)
    {
        lock (_lock)
        {
            var holding = new PortfolioHolding
            {
                Symbol = contract.Symbol ?? string.Empty,
                Quantity = (decimal)pos,
                AveragePrice = (decimal)avgCost,
                MarketPrice = 0m, // Market price not supplied via this callback.
                UnrealizedPnL = 0m,
                RealizedPnL = 0m,
                Currency = contract.Currency ?? "USD",
            };
            _positions.Add(holding);
        }
    }

    public override void positionEnd()
    {
        lock (_lock)
        {
            if (_positionsTcs == null)
            {
                Console.WriteLine("[IB] positionEnd received with no pending request.");
                return;
            }

            _positionsTcs.TrySetResult(_positions.AsReadOnly());
            _positionsTcs = null;
        }
    }

    public override void openOrder(int orderId, Contract contract, Order order, OrderState orderState)
    {
        lock (_lock)
        {
            var openOrder = new OpenOrder
            {
                OrderId = orderId,
                Symbol = contract?.Symbol ?? string.Empty,
                Quantity = (decimal)(order?.TotalQuantity ?? 0),
                LimitPrice = (order?.LmtPrice != null && !double.IsNaN(order.LmtPrice)) ? (decimal?)order.LmtPrice : null,
                Status = orderState?.Status ?? "Unknown",
                SubmittedAt = DateTimeOffset.UtcNow, // IB does not provide timestamp in this callback.
            };
            _openOrders.Add(openOrder);
        }
    }

    public override void openOrderEnd()
    {
        lock (_lock)
        {
            if (_openOrdersTcs == null)
            {
                Console.WriteLine("[IB] openOrderEnd received with no pending request.");
                return;
            }

            _openOrdersTcs.TrySetResult(_openOrders.AsReadOnly());
            _openOrdersTcs = null;
        }
    }

    public override void execDetails(int reqId, Contract contract, Execution execution)
    {
        lock (_lock)
        {
            if (!_tradesData.TryGetValue(reqId, out var trades))
            {
                Console.WriteLine($"[IB] execDetails for unknown reqId {reqId}.");
                return;
            }

            // Execution.Time is a string like "20200605 14:23:55" (yyyyMMdd HH:mm:ss).
            DateTimeOffset execTime;
            if (!DateTimeOffset.TryParseExact(execution.Time, "yyyyMMdd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out execTime))
            {
                execTime = DateTimeOffset.UtcNow;
            }

            var trade = new Trade
            {
                TradeId = 0, // IB does not provide a pure integer trade ID.
                ExecId = execution.ExecId ?? string.Empty,
                Symbol = contract?.Symbol ?? string.Empty,
                Quantity = (decimal)execution.Shares,
                Price = (decimal)execution.Price,
                ExecutionTime = execTime,
                Side = execution.Side ?? "Unknown",
            };
            trades.Add(trade);
        }
    }

    public override void execDetailsEnd(int reqId)
    {
        lock (_lock)
        {
            if (_tradesTcs.TryGetValue(reqId, out var tcs) && _tradesData.TryGetValue(reqId, out var trades))
            {
                tcs.TrySetResult(new TradesResult(trades.AsReadOnly(), string.Empty));
                _tradesTcs.Remove(reqId);
                _tradesData.Remove(reqId);
            }
        }
    }

    // Simple error handling — surface errors as task failures when possible.
    public override void error(int id, int errorCode, string errorMsg)
    {
        // If a request is pending, fail its task. The ID may be -1 for generic errors.
        var ex = new InvalidOperationException($"IB error {errorCode}: {errorMsg}");
        lock (_lock)
        {
            if (id > 0)
            {
                // Specific request error — fail only that request.
                if (_accountSummaryTcs.TryGetValue(id, out var acctTcs))
                {
                    acctTcs.TrySetException(ex);
                    _accountSummaryTcs.Remove(id);
                    _accountSummaryData.Remove(id);
                }

                if (_tradesTcs.TryGetValue(id, out var tradeTcs))
                {
                    tradeTcs.TrySetException(ex);
                    _tradesTcs.Remove(id);
                    _tradesData.Remove(id);
                }
                else
                {
                    Console.WriteLine($"[IB] error for unknown reqId {id} (errorCode {errorCode}).");
                }
            }
            else
            {
                // Generic error (id == -1) — fail all pending requests.
                foreach (var tcs in _accountSummaryTcs.Values)
                {
                    tcs.TrySetException(ex);
                }

                _accountSummaryTcs.Clear();

                foreach (var tcs in _tradesTcs.Values)
                {
                    tcs.TrySetException(ex);
                }

                _tradesTcs.Clear();

                _positionsTcs?.TrySetException(ex);
                _positionsTcs = null;

                _openOrdersTcs?.TrySetException(ex);
                _openOrdersTcs = null;
            }
        }
    }
}
