using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Infrastructure;
using OpenQuant.Models;

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Full implementation of <see cref="IInteractiveBrokersClient"/> that uses the official
/// OpenTws.IbApi library. It translates the callback‑based IB API into task‑based
/// async methods. The client maintains a single socket connection per instance.
/// </summary>
public class InteractiveBrokersClient : IInteractiveBrokersClient, IDisposable
{
    private static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ConnectPollInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan OpenOrdersDrainTimeout = TimeSpan.FromSeconds(5);

    private readonly EClientSocket _socket;
    private readonly EWrapperImpl _wrapper;
    private readonly EReaderMonitorSignal _signal;
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private readonly SemaphoreSlim _holdingsGate = new(1, 1);
    private readonly SemaphoreSlim _openOrdersGate = new(1, 1);
    private readonly Lock _writeLock = new();
    private readonly TimeSpan _connectTimeout;

    private volatile EReader? _reader;
    private Thread? _readerThread;
    private int _nextReqId;
    private volatile bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="InteractiveBrokersClient"/> class.
    /// </summary>
    public InteractiveBrokersClient()
        : this(DefaultConnectTimeout)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="InteractiveBrokersClient"/> class with an explicit
    /// connection timeout. Intended for tests.
    /// </summary>
    /// <param name="connectTimeout">How long to wait for the socket handshake to complete.</param>
    internal InteractiveBrokersClient(TimeSpan connectTimeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(connectTimeout, TimeSpan.Zero);

        _wrapper = new EWrapperImpl();
        _signal = new EReaderMonitorSignal();
        _socket = new EClientSocket(_wrapper, _signal);
        _connectTimeout = connectTimeout;
        _readerThread = new Thread(RunReader) { IsBackground = true, Name = "IB-Reader" };
        _readerThread.Start();
    }

    /// <summary>
    /// Gets or sets the function used to obtain the current UTC time.
    /// Defaults to <see cref="DateTime.UtcNow"/>. Intended for tests.
    /// </summary>
    internal Func<DateTime> Now { get; set; } = static () => DateTime.UtcNow;

    /// <summary>
    /// Gets or sets the maximum number of concurrent snapshot requests.
    /// Defaults to <c>8</c>. Intended for tests.
    /// </summary>
    internal int MaxConcurrentSnapshots { get; set; } = 8;

    /// <summary>
    /// Gets or sets the retry options used for transient failures in
    /// <see cref="GetOptionPricesAsync"/>. Intended for tests.
    /// </summary>
    internal RetryOptions RetryOptions { get; set; } = new();

    /// <inheritdoc/>
    public async Task<AccountSummary> GetAccountSummaryAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await EnsureConnectedAsync(connectionInfo, cancellationToken).ConfigureAwait(false);

        int reqId = NextRequestId();
        Task<SummaryResult> task = _wrapper.RequestAccountSummaryAsync(reqId);
        string tags = $"{AccountSummaryTags.NetLiquidation},{AccountSummaryTags.TotalCashValue},{AccountSummaryTags.SettledCash},{AccountSummaryTags.BuyingPower}";

        try
        {
            Send(() => _socket.reqAccountSummary(reqId, "All", tags));
            SummaryResult result = await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            Dictionary<string, (string value, string currency)> data = result.Data;

            return new AccountSummary
            {
                AccountId = ResolveAccountId(result.AccountId, connectionInfo),
                NetLiquidation = AccountSummaryParser.RequireDecimal(data, AccountSummaryTags.NetLiquidation),

                // Prefer SettledCash (true cash available for trading) and fall back to
                // TotalCashValue when settled cash is not reported by TWS.
                CashBalance = AccountSummaryParser.RequireCashBalance(data),
                BuyingPower = AccountSummaryParser.RequireDecimal(data, AccountSummaryTags.BuyingPower),
                TotalCashValue = AccountSummaryParser.RequireDecimal(data, AccountSummaryTags.TotalCashValue),
                Currency = ResolveCurrency(data),
            };
        }
        finally
        {
            // reqAccountSummary is a live subscription: cancel it after the one-shot snapshot so
            // subscriptions do not accumulate and late updates are not ignored.
            _wrapper.AbandonAccountSummaryRequest(reqId);
            TrySend(() => _socket.cancelAccountSummary(reqId));
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PortfolioHolding>> GetHoldingsAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await EnsureConnectedAsync(connectionInfo, cancellationToken).ConfigureAwait(false);

        // Captured once so the subscribe, unsubscribe, and defensive filter use the same account.
        string account = ResolveAccount(connectionInfo);
        await _holdingsGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Task<IReadOnlyList<PortfolioHolding>> task = _wrapper.RequestHoldingsAsync(
                string.IsNullOrWhiteSpace(account) ? null : account);

            // The account update download also supplies market price and P&L, which the position
            // callback does not, and it is unsubscribed again below.
            Send(() => _socket.reqAccountUpdates(true, account));
            return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _wrapper.AbandonHoldingsRequest();
            TrySend(() => _socket.reqAccountUpdates(false, account));
            _holdingsGate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<OpenOrder>> GetOpenOrdersAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await EnsureConnectedAsync(connectionInfo, cancellationToken).ConfigureAwait(false);
        await _openOrdersGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        Task<IReadOnlyList<OpenOrder>>? task = null;
        try
        {
            // reqAllOpenOrders has no account parameter. Filter defensively when the caller
            // requested one; without a request, all accounts are returned deterministically.
            task = _wrapper.RequestOpenOrdersAsync(RequestedAccount(connectionInfo));
            Send(() => _socket.reqAllOpenOrders());
            return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (task is not null && !task.IsCompletedSuccessfully)
            {
                Task drainTask = _wrapper.AbandonOpenOrdersRequest();
                try
                {
                    await drainTask.WaitAsync(OpenOrdersDrainTimeout, CancellationToken.None).ConfigureAwait(false);
                }
                catch (TimeoutException ex)
                {
                    _wrapper.FailOpenOrdersDrain(new TimeoutException(
                        $"Timed out draining stale Interactive Brokers open-order callbacks after {OpenOrdersDrainTimeout.TotalSeconds:0}s.",
                        ex));
                }
            }

            _openOrdersGate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Trade>> GetTradesAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await EnsureConnectedAsync(connectionInfo, cancellationToken).ConfigureAwait(false);

        int reqId = NextRequestId();
        string? requestedAccount = RequestedAccount(connectionInfo);
        Task<IReadOnlyList<Trade>> task = _wrapper.RequestTradesAsync(reqId, requestedAccount);

        try
        {
            Send(() => _socket.reqExecutions(reqId, BuildExecutionFilter(null, requestedAccount)));
            return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _wrapper.AbandonTradesRequest(reqId);
        }
    }

    /// <inheritdoc/>
    public async Task<MarginInfo> GetMarginInfoAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await EnsureConnectedAsync(connectionInfo, cancellationToken).ConfigureAwait(false);

        int reqId = NextRequestId();
        Task<SummaryResult> task = _wrapper.RequestAccountSummaryAsync(reqId);
        string tags = $"{AccountSummaryTags.InitMarginReq},{AccountSummaryTags.MaintMarginReq},{AccountSummaryTags.AvailableFunds}";

        try
        {
            Send(() => _socket.reqAccountSummary(reqId, "All", tags));
            SummaryResult result = await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            Dictionary<string, (string value, string currency)> data = result.Data;

            return new MarginInfo
            {
                AccountId = ResolveAccountId(result.AccountId, connectionInfo),
                InitialMargin = AccountSummaryParser.RequireDecimal(data, AccountSummaryTags.InitMarginReq),
                MaintenanceMargin = AccountSummaryParser.RequireDecimal(data, AccountSummaryTags.MaintMarginReq),
                AvailableFunds = AccountSummaryParser.RequireDecimal(data, AccountSummaryTags.AvailableFunds),
            };
        }
        finally
        {
            _wrapper.AbandonAccountSummaryRequest(reqId);
            TrySend(() => _socket.cancelAccountSummary(reqId));
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ExecutionFill>> GetExecutionsAsync(
        IbConnectionInfo connectionInfo,
        IBApi.ExecutionFilter? executionFilter = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await EnsureConnectedAsync(connectionInfo, cancellationToken).ConfigureAwait(false);

        int reqId = NextRequestId();
        string? requestedAccount = RequestedAccount(connectionInfo);
        Task<IReadOnlyList<ExecutionFill>> task = _wrapper.RequestExecutionsAsync(reqId, requestedAccount);

        try
        {
            Send(() => _socket.reqExecutions(reqId, BuildExecutionFilter(executionFilter, requestedAccount)));
            return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _wrapper.AbandonExecutionsRequest(reqId);
        }
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<ExecutionFill>> GetExecutionLotsAsync(
        IbConnectionInfo connectionInfo,
        IBApi.ExecutionFilter? executionFilter = null,
        CancellationToken cancellationToken = default)
    {
        // Alias for GetExecutionsAsync — preserves compatibility with callers that expect
        // the traditional IB terminology of "execution lots."
        return GetExecutionsAsync(connectionInfo, executionFilter, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(
        IbConnectionInfo connectionInfo,
        string symbol,
        OptionScope? scope,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        if (string.IsNullOrWhiteSpace(symbol))
        {
            throw new ArgumentException("Symbol must not be null or empty.", nameof(symbol));
        }

        return await Retry.RunAsync<IReadOnlyList<OptionQuote>>(
            async ct =>
            {
                await EnsureConnectedAsync(connectionInfo, ct).ConfigureAwait(false);

                // Step 1: reqSecDefOptParams — get the option chain metadata.
                IReadOnlyList<OptionParameter> parameters;
                try
                {
                    parameters = await RequestOptionParametersAsync(symbol, ct).ConfigureAwait(false);
                }
                catch (IbApiErrorException ex) when (ex.ErrorCode == 200)
                {
                    // TWS error 200 = "No security definition has been found for the request":
                    // the symbol has no option contracts — return an empty list without retrying.
                    return Array.Empty<OptionQuote>();
                }

                if (parameters.Count == 0)
                {
                    return Array.Empty<OptionQuote>();
                }

                // Step 2: Build a partial option contract per parameter and request details.
                // Each parameter represents one exchange/trading-class combination.
                var allDetails = new List<ContractDetails>();

                // S3267 false positive: requests must be issued sequentially (one awaited request
                // per parameter with per-parameter error handling), not batched via LINQ Select.
#pragma warning disable S3267
                foreach (var param in parameters)
                {
                    var partialContract = new Contract
                    {
                        SecType = "OPT",
                        Symbol = symbol,
                        Exchange = param.exchange,
                    };

                    IReadOnlyList<ContractDetails> details;
                    try
                    {
                        details = await RequestOptionContractDetailsAsync(partialContract, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        // Non-cancellation failure — log and skip this parameter's details.
                        // Error 200 (no contracts for this exchange/class) is expected when enumerating exchanges.
                        if (ex is not IbApiErrorException { ErrorCode: 200 })
                        {
                            await Console.Error.WriteLineAsync($"[IB] contract details failed for {param.exchange}: {ex.Message}", cancellationToken).ConfigureAwait(false);
                        }

                        continue;
                    }

                    allDetails.AddRange(details);
                }
#pragma warning restore S3267

                if (allDetails.Count == 0)
                {
                    return Array.Empty<OptionQuote>();
                }

                // Step 3: Scope filter — DTE window, strike range, right.
                var now = Now();
                var filtered = new List<ContractDetails>();

                foreach (var details in allDetails)
                {
                    var contract = details.Contract;
                    if (contract is null)
                    {
                        continue;
                    }

                    // ConId == 0 means the contract is not yet assigned — skip defensively.
                    if (contract.ConId == 0)
                    {
                        continue;
                    }

                    // Parse the expiry date once (used by DTE filter below).
                    // If unparseable or blank → always skip (no sentinel quotes).
                    if (!DateTime.TryParseExact(
                        contract.LastTradeDateOrContractMonth,
                        new[] { "yyyyMMdd", "yyyyMMdd HH:mm:ss" },
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                        out DateTime expiry))
                    {
                        continue;
                    }

                    // DTE filter.
                    int? minDays = scope?.MinExpiryDays;
                    int? maxDays = scope?.MaxExpiryDays;
                    if (minDays.HasValue || maxDays.HasValue)
                    {
                        int dte = ExpiryDays.DaysToExpiry(expiry, now);
                        if (minDays.HasValue && dte < minDays.Value)
                        {
                            continue;
                        }

                        if (maxDays.HasValue && dte > maxDays.Value)
                        {
                            continue;
                        }
                    }

                    // Strike range filter.
                    if (scope?.MinStrike is { } minStrike && contract.Strike < minStrike)
                    {
                        continue;
                    }

                    if (scope?.MaxStrike is { } maxStrike && contract.Strike > maxStrike)
                    {
                        continue;
                    }

                    // Always validate the right — skip contracts whose Right is neither "C" nor "P".
                    var rightUpper = contract.Right?.ToUpperInvariant();
                    if (rightUpper is not("C" or "P"))
                    {
                        continue;
                    }

                    // Right filter (scope-based).
                    if (scope?.Right is OptionRights rights)
                    {
                        bool isCall = rightUpper == "C";
                        bool isPut = rightUpper == "P";

                        bool matchesRight;
                        if ((rights & OptionRights.Calls) != 0 && (rights & OptionRights.Puts) != 0)
                        {
                            // Both calls and puts selected (All or explicit combination).
                            matchesRight = isCall || isPut;
                        }
                        else if ((rights & OptionRights.Calls) != 0)
                        {
                            matchesRight = isCall;
                        }
                        else if ((rights & OptionRights.Puts) != 0)
                        {
                            matchesRight = isPut;
                        }
                        else
                        {
                            // OptionRights.None or unknown - skip.
                            matchesRight = false;
                        }

                        if (!matchesRight)
                        {
                            continue;
                        }
                    }

                    filtered.Add(details);
                }

                if (filtered.Count == 0)
                {
                    return Array.Empty<OptionQuote>();
                }

                // Step 4: Concurrent per-contract snapshot mktData (bounded parallelism).
                var semaphore = new SemaphoreSlim(
                    Math.Max(1, MaxConcurrentSnapshots),
                    Math.Max(1, MaxConcurrentSnapshots));

                var quoteTasks = new List<Task<OptionQuote?>>();

                foreach (var details in filtered)
                {
                    var contract = details.Contract!;

                    // Acquire a slot before issuing the request so that at most
                    // MaxConcurrentSnapshots snapshot requests are in flight at any time.
                    await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

                    int snapshotReqId = NextRequestId();

                    // The wrapped task releases the semaphore slot when the snapshot completes.
                    quoteTasks.Add(RequestOptionSnapshotWithSemaphoreAsync(
                        snapshotReqId, contract, semaphore, cancellationToken));
                }

                var results = new List<OptionQuote>();

                foreach (var task in quoteTasks)
                {
                    var quote = await task.ConfigureAwait(false);
                    if (quote is not null && (quote.Bid is not null || quote.Ask is not null || quote.Last is not null))
                    {
                        results.Add(quote);
                    }
                }

                // Step 5: Sort results by expiry, strike, right (matching IOptionsProvider contract).
                results.Sort(OptionQuoteComparer.Default);

                return results.AsReadOnly();
            },
            IsTransientError,
            RetryOptions,
            retryAfterProvider: null,
            cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(
        IbConnectionInfo connectionInfo,
        Contract contract,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await EnsureConnectedAsync(connectionInfo, cancellationToken).ConfigureAwait(false);

        if (to <= from)
        {
            throw new ArgumentOutOfRangeException(nameof(to), "The 'to' parameter must be later than the 'from' parameter.");
        }

        int reqId = NextRequestId();
        Task<IReadOnlyList<Candle>> task = _wrapper.RequestHistoricalDataAsync(reqId);

        // Build request parameters.
        // IB API expects endDateTime in format "yyyymmdd hh:mm:ss tz" where tz is the
        // timezone name (e.g. "UTC", "US/Eastern"). We intentionally use the local time
        // without a timezone suffix to avoid TWS error 321 ("Bad Timezone") which occurs
        // when the timezone field is ambiguous or unsupported.
        string endDateTime = to.ToString("yyyyMMdd HH:mm:ss", CultureInfo.InvariantCulture);
        int days = (int)Math.Ceiling((to - from).TotalHours / 24.0);
        if (days < 1)
        {
            days = 1;
        }

        string durationStr = $"{days} D";

        Send(() => _socket.reqHistoricalData(reqId, contract, endDateTime, durationStr, "1 day", "TRADES", 1, 1, false, null));
        return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Returns the explicitly requested account, or <c>null</c> when the caller asked for all accounts.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <returns>The requested account, or <c>null</c>.</returns>
    internal static string? RequestedAccount(IbConnectionInfo connectionInfo) =>
        string.IsNullOrWhiteSpace(connectionInfo.AccountId) ? null : connectionInfo.AccountId;

    /// <summary>
    /// Builds the IB execution filter, applying the explicitly requested account when present.
    /// </summary>
    /// <param name="executionFilter">Caller-supplied filter, or <c>null</c> for all executions.</param>
    /// <param name="requestedAccount">Explicitly requested account, or <c>null</c>.</param>
    /// <returns>The filter to send to TWS.</returns>
    internal static ExecutionFilter BuildExecutionFilter(ExecutionFilter? executionFilter, string? requestedAccount)
    {
        ExecutionFilter source = executionFilter ?? new ExecutionFilter();
        return new ExecutionFilter
        {
            ClientId = source.ClientId,
            AcctCode = requestedAccount ?? source.AcctCode,
            Time = source.Time,
            Symbol = source.Symbol,
            SecType = source.SecType,
            Exchange = source.Exchange,
            Side = source.Side,
        };
    }

    /// <summary>
    /// Ensures a connection is established and the reader can dispatch callbacks.
    /// </summary>
    /// <remarks>
    /// Internal virtual test seam: unit tests override this method to skip the socket
    /// handshake when the request primitives are faked.
    /// </remarks>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <param name="cancellationToken">Caller cancellation token.</param>
    /// <returns>A task that completes once the socket handshake succeeded.</returns>
    internal virtual async Task EnsureConnectedAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();

        if (_socket.IsConnected())
        {
            return;
        }

        var acquired = false;
        try
        {
            await _connectionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;

            ThrowIfDisposed();

            if (_socket.IsConnected())
            {
                return;
            }

            try
            {
                // Requests left over from a previous connection can never complete; fail them instead of
                // leaving callers waiting on a stale TaskCompletionSource.
                _wrapper.FailAllPending(new InvalidOperationException("IB connection was lost; previous request results are unavailable."));

                // Retire the previous reader before reconnecting so the dispatch loop cannot process
                // messages with a reader bound to the dead connection.
                string? previousError = _wrapper.LastError;
                _reader = null;
                _signal.issueSignal();
                _wrapper.ResetApiReady();

                _socket.eConnect(connectionInfo.Host, connectionInfo.Port, connectionInfo.ClientId);

                DateTimeOffset deadline = DateTimeOffset.UtcNow + _connectTimeout;
                while (!_socket.IsConnected() && DateTimeOffset.UtcNow < deadline)
                {
                    if (!string.Equals(_wrapper.LastError, previousError, StringComparison.Ordinal))
                    {
                        // eConnect reported a failure through the error callback; no point in waiting.
                        break;
                    }

                    await Task.Delay(ConnectPollInterval, cancellationToken).ConfigureAwait(false);
                }

                if (!_socket.IsConnected())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string detail = string.IsNullOrEmpty(_wrapper.LastError) ? string.Empty : $" Last error: {_wrapper.LastError}";
                    throw new InvalidOperationException(
                        $"Failed to connect to Interactive Brokers at {connectionInfo.Host}:{connectionInfo.Port} " +
                        $"(clientId {connectionInfo.ClientId}) within {_connectTimeout.TotalSeconds:0}s.{detail}");
                }

                // EReader.Start only spins up the byte-reading thread; callbacks are dispatched by
                // processMsgs, which the long-lived reader loop invokes. The reader is recreated per
                // connection because its internal thread ends with the previous socket.
                var reader = new EReader(_socket, _signal);
                reader.Start();
                _reader = reader;
                _signal.issueSignal();

                // A TCP connection is not yet a usable API session. TWS discards requests that arrive
                // before it sends nextValidId, without reporting an error, so the request that follows
                // this method would otherwise hang until the caller's timeout.
                await WaitForApiSessionAsync(connectionInfo, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                CleanupFailedConnection();
                throw;
            }
        }
        finally
        {
            if (acquired)
            {
                _connectionGate.Release();
            }
        }
    }

    /// <summary>
    /// Requests the option chain parameters for a symbol (reqSecDefOptParams).
    /// </summary>
    /// <remarks>
    /// Internal virtual test seam: unit tests override this method to supply in-memory
    /// parameters without a live TWS connection.
    /// </remarks>
    /// <param name="symbol">The underlying ticker symbol.</param>
    /// <param name="cancellationToken">Caller cancellation token.</param>
    /// <returns>The option chain parameters reported by IB.</returns>
    internal virtual async Task<IReadOnlyList<OptionParameter>> RequestOptionParametersAsync(
        string symbol,
        CancellationToken cancellationToken)
    {
        int reqId = NextRequestId();
        Task<IReadOnlyList<OptionParameter>> task = _wrapper.RequestOptionParametersAsync(reqId);

        try
        {
            Send(() => _socket.reqSecDefOptParams(reqId, symbol, string.Empty, "STK", 0));
            return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _wrapper.AbandonOptionParametersRequest(reqId);
        }
    }

    /// <summary>
    /// Requests the contract details for a partial option contract (reqContractDetails).
    /// </summary>
    /// <remarks>
    /// Internal virtual test seam: unit tests override this method to supply in-memory
    /// contract details without a live TWS connection.
    /// </remarks>
    /// <param name="contract">The partial option contract to resolve.</param>
    /// <param name="cancellationToken">Caller cancellation token.</param>
    /// <returns>The matching contract details reported by IB.</returns>
    internal virtual async Task<IReadOnlyList<ContractDetails>> RequestOptionContractDetailsAsync(
        Contract contract,
        CancellationToken cancellationToken)
    {
        int reqId = NextRequestId();
        Task<IReadOnlyList<ContractDetails>> task = _wrapper.RequestContractDetailsAsync(reqId);

        try
        {
            Send(() => _socket.reqContractDetails(reqId, contract));
            return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _wrapper.AbandonContractDetailsRequest(reqId);
        }
    }

    /// <summary>
    /// Requests a market-data snapshot for a single option contract and returns the raw ticks.
    /// </summary>
    /// <remarks>
    /// Internal virtual test seam: unit tests override this method to supply in-memory
    /// snapshots without a live TWS connection.
    /// </remarks>
    /// <param name="reqId">The request identifier sent to IB.</param>
    /// <param name="contract">The option contract to snapshot.</param>
    /// <param name="cancellationToken">Caller cancellation token.</param>
    /// <returns>The latest bid/ask/last ticks for the contract.</returns>
    internal virtual async Task<OptionSnapshot> RequestOptionSnapshotAsync(
        int reqId,
        Contract contract,
        CancellationToken cancellationToken)
    {
        Task<OptionSnapshot> snapshotTask = _wrapper.RequestSnapshotMktDataAsync(reqId);

        try
        {
            Send(() => _socket.reqMktData(
                reqId, contract, string.Empty, true, false, null));

            return await snapshotTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _wrapper.AbandonSnapshotMktDataRequest(reqId);
        }
    }

    /// <summary>
    /// Releases the resources used by the client, optionally including managed resources.
    /// </summary>
    /// <param name="disposing"><c>true</c> when called from <see cref="Dispose()"/>; <c>false</c> when called from a finalizer.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _wrapper.FailAllPending(new ObjectDisposedException(nameof(InteractiveBrokersClient)));
        _wrapper.ClearBufferedCommissions();

        try
        {
            if (_socket.IsConnected())
            {
                _socket.eDisconnect();
            }
        }
        catch (Exception ex)
        {
            // Errors during a forced disconnect are expected; log them instead of hiding them.
            Console.Error.WriteLine($"[IB] error during disconnect: {ex.Message}");
        }

        if (_socket is IDisposable socketDisposable)
        {
            try
            {
                socketDisposable.Dispose();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[IB] error during socket disposal: {ex.Message}");
            }
        }

        // Wake the reader thread so it can observe the disposal flag and exit.
        _signal.issueSignal();
        _readerThread?.Join(TimeSpan.FromSeconds(2));
        _readerThread = null;
        _reader = null;

        _connectionGate.Dispose();
        _holdingsGate.Dispose();
        _openOrdersGate.Dispose();
    }

    /// <summary>
    /// Maps an IB <see cref="Contract"/> and snapshot to an <see cref="OptionQuote"/>.
    /// </summary>
    private static OptionQuote MapToQuote(Contract contract, OptionSnapshot snapshot)
    {
        OptionRight right = string.Equals(contract.Right, "P", StringComparison.OrdinalIgnoreCase)
            ? OptionRight.Put
            : OptionRight.Call;

        DateTime expiry;
        if (!string.IsNullOrWhiteSpace(contract.LastTradeDateOrContractMonth)
            && DateTime.TryParseExact(
                contract.LastTradeDateOrContractMonth,
                new[] { "yyyyMMdd", "yyyyMMdd HH:mm:ss" },
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out expiry))
        {
            // Already UTC.
        }
        else
        {
            expiry = DateTime.MinValue;
        }

        string symbol;
        if (!string.IsNullOrWhiteSpace(contract.Symbol))
        {
            symbol = contract.Symbol;
        }
        else if (!string.IsNullOrWhiteSpace(contract.LocalSymbol))
        {
            symbol = contract.LocalSymbol;
        }
        else
        {
            symbol = string.Empty;
        }

        return new OptionQuote(
            symbol: symbol,
            contractId: contract.ConId.ToString(CultureInfo.InvariantCulture),
            strike: contract.Strike,
            expiry: expiry,
            right: right,
            bid: snapshot.bid,
            ask: snapshot.ask,
            last: snapshot.last);
    }

    /// <summary>
    /// Resolves the currency of an account summary from the per-tag currencies reported by IB.
    /// </summary>
    /// <param name="data">The account summary tags.</param>
    /// <returns>The currency, defaulting to USD when IB reports none.</returns>
    private static string ResolveCurrency(Dictionary<string, (string value, string currency)> data)
    {
        if (data.TryGetValue(AccountSummaryTags.NetLiquidation, out (string value, string currency) netLiquidation)
            && !string.IsNullOrWhiteSpace(netLiquidation.currency))
        {
            return netLiquidation.currency;
        }

        string? currency = data.Values
            .Select(entry => entry.currency)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

        return currency ?? "USD";
    }

    /// <summary>
    /// Predicate that identifies transient IB errors suitable for retry.
    /// </summary>
    private static bool IsTransientError(Exception ex)
    {
        // Connection-level failures and timeout exceptions are transient.
        // TWS error 200 (no security definition found) is permanent and must not be retried.
        return ex is not IbApiErrorException { ErrorCode: 200 }
            && (ex is OperationCanceledException
                or TimeoutException
                or InvalidOperationException
                or AggregateException);
    }

    /// <summary>
    /// Requests a snapshot for a single option contract and maps it to an <see cref="OptionQuote"/>.
    /// Returns <c>null</c> when the snapshot fails (logged to console).
    /// </summary>
    private async Task<OptionQuote?> RequestOptionSnapshotWithToleranceAsync(
        int reqId,
        Contract contract,
        CancellationToken cancellationToken)
    {
        try
        {
            OptionSnapshot snapshot = await RequestOptionSnapshotAsync(reqId, contract, cancellationToken).ConfigureAwait(false);
            return MapToQuote(contract, snapshot);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync($"[IB] snapshot failed for contract {contract.ConId}: {ex.Message}", cancellationToken).ConfigureAwait(false);
            return null;
        }
    }

    /// <summary>
    /// Requests a snapshot with bounded parallelism via a semaphore.
    /// Releases the semaphore slot when the request completes (success or failure).
    /// </summary>
    private async Task<OptionQuote?> RequestOptionSnapshotWithSemaphoreAsync(
        int reqId,
        Contract contract,
        SemaphoreSlim semaphore,
        CancellationToken cancellationToken)
    {
        try
        {
            return await RequestOptionSnapshotWithToleranceAsync(reqId, contract, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            semaphore.Release();
        }
    }

    /// <summary>
    /// Returns the next request identifier. Identifiers start at 1.
    /// </summary>
    /// <returns>A unique request identifier.</returns>
    private int NextRequestId() => Interlocked.Increment(ref _nextReqId);

    /// <summary>
    /// Resolves the account to use, preferring the configured account over the one reported by IB.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <returns>The account identifier, or an empty string when none is known.</returns>
    private string ResolveAccount(IbConnectionInfo connectionInfo)
    {
        if (!string.IsNullOrWhiteSpace(connectionInfo.AccountId))
        {
            return connectionInfo.AccountId;
        }

        return _wrapper.PrimaryAccount;
    }

    /// <summary>
    /// Resolves the account identifier reported in the returned model.
    /// </summary>
    /// <param name="callbackAccountId">The account reported by the IB callback, if any.</param>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <returns>The best available account identifier.</returns>
    private string ResolveAccountId(string callbackAccountId, IbConnectionInfo connectionInfo)
    {
        if (!string.IsNullOrWhiteSpace(callbackAccountId))
        {
            return callbackAccountId;
        }

        string account = ResolveAccount(connectionInfo);
        if (!string.IsNullOrWhiteSpace(account))
        {
            return account;
        }

        return $"Client{connectionInfo.ClientId}";
    }

    /// <summary>
    /// Leaves no half-initialised session behind after a failed connect or readiness wait.
    /// </summary>
    private void CleanupFailedConnection()
    {
        _wrapper.FailAllPending(new InvalidOperationException("IB connection attempt failed; previous request results are unavailable."));

        if (_socket.IsConnected())
        {
            TrySend(() => _socket.eDisconnect());
        }

        _reader = null;
        _signal.issueSignal();
        _wrapper.ResetApiReady();
    }

    /// <summary>
    /// Waits until TWS/IB Gateway reports that the API session is ready to accept requests.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration, used for the error message.</param>
    /// <param name="cancellationToken">Caller cancellation token.</param>
    /// <returns>A task that completes once the session is ready.</returns>
    private async Task WaitForApiSessionAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken)
    {
        try
        {
            await _wrapper.ApiReadyTask.WaitAsync(_connectTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The caller's catch in EnsureConnectedAsync disconnects and resets all state, so a
            // half-initialised session cannot survive into a later request.
            throw new InvalidOperationException(
                $"Interactive Brokers at {connectionInfo.Host}:{connectionInfo.Port} (clientId {connectionInfo.ClientId}) " +
                $"accepted the connection but did not finish initialising the API session within " +
                $"{_connectTimeout.TotalSeconds:0}s (no nextValidId callback).");
        }
    }

    /// <summary>
    /// Long-lived reader loop. It survives reconnects and exits only when the client is disposed.
    /// </summary>
    private void RunReader()
    {
        while (!_disposed)
        {
            _signal.waitForSignal();

            if (_disposed)
            {
                return;
            }

            EReader? reader = _reader;
            if (reader is null)
            {
                continue;
            }

            try
            {
                reader.processMsgs();
            }
            catch (Exception ex)
            {
                // Never let one malformed message kill the dispatch loop.
                Console.Error.WriteLine($"[IB] reader error: {ex}");
            }
        }
    }

    /// <summary>
    /// Sends a request on the socket under a write lock, because the IB socket is not thread-safe.
    /// </summary>
    /// <param name="send">The socket call to perform.</param>
    private void Send(Action send)
    {
        lock (_writeLock)
        {
            if (!_socket.IsConnected())
            {
                // Failing fast here beats leaving the caller waiting on a task that can never complete.
                throw new InvalidOperationException("Cannot send an Interactive Brokers request because the socket is not connected.");
            }

            send();
        }
    }

    /// <summary>
    /// Sends a best-effort cleanup request, logging failures instead of masking the original result.
    /// </summary>
    /// <param name="send">The socket call to perform.</param>
    private void TrySend(Action send)
    {
        try
        {
            Send(send);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[IB] failed to send a cleanup request: {ex.Message}");
        }
    }

    /// <summary>
    /// Throws when the client has already been disposed.
    /// </summary>
    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(InteractiveBrokersClient));
        }
    }
}
