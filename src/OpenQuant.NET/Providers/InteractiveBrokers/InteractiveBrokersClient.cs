using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Models;

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Full implementation of <see cref="IInteractiveBrokersClient"/> that uses the official
/// OpenTws.IbApi library. It translates the callback‑based IB API into task‑based
/// async methods. The client maintains a single socket connection per instance.
/// </summary>
public sealed class InteractiveBrokersClient : IInteractiveBrokersClient, IDisposable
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
    /// Ensures a connection is established and the reader can dispatch callbacks.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <param name="cancellationToken">Caller cancellation token.</param>
    /// <returns>A task that completes once the socket handshake succeeded.</returns>
    private async Task EnsureConnectedAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken)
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
