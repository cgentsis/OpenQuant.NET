using System;
using System.Collections.Generic;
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
                NetLiquidation = AccountSummaryParser.ParseDecimal(data, AccountSummaryTags.NetLiquidation),

                // Settled cash is the cash actually available for trading; unlike total cash value it
                // does not include unsettled proceeds.
                CashBalance = AccountSummaryParser.ParseDecimal(data, AccountSummaryTags.SettledCash),
                BuyingPower = AccountSummaryParser.ParseDecimal(data, AccountSummaryTags.BuyingPower),
                TotalCashValue = AccountSummaryParser.ParseDecimal(data, AccountSummaryTags.TotalCashValue),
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
        await _holdingsGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        // Captured once so the unsubscribe uses exactly the same account string as the subscribe.
        string account = ResolveAccount(connectionInfo);

        try
        {
            Task<IReadOnlyList<PortfolioHolding>> task = _wrapper.RequestHoldingsAsync();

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

        try
        {
            Task<IReadOnlyList<OpenOrder>> task = _wrapper.RequestOpenOrdersAsync();
            Send(() => _socket.reqAllOpenOrders());
            return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _wrapper.AbandonOpenOrdersRequest();
            _openOrdersGate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Trade>> GetTradesAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await EnsureConnectedAsync(connectionInfo, cancellationToken).ConfigureAwait(false);

        int reqId = NextRequestId();
        Task<IReadOnlyList<Trade>> task = _wrapper.RequestTradesAsync(reqId);

        try
        {
            // A default ExecutionFilter asks for every execution of every client and order.
            Send(() => _socket.reqExecutions(reqId, new ExecutionFilter()));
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
                InitialMargin = AccountSummaryParser.ParseDecimal(data, AccountSummaryTags.InitMarginReq),
                MaintenanceMargin = AccountSummaryParser.ParseDecimal(data, AccountSummaryTags.MaintMarginReq),
                AvailableFunds = AccountSummaryParser.ParseDecimal(data, AccountSummaryTags.AvailableFunds),
            };
        }
        finally
        {
            _wrapper.AbandonAccountSummaryRequest(reqId);
            TrySend(() => _socket.cancelAccountSummary(reqId));
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ExecutionFill>> GetExecutionLotsAsync(
        IbConnectionInfo connectionInfo,
        IBApi.ExecutionFilter? executionFilter = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await EnsureConnectedAsync(connectionInfo, cancellationToken).ConfigureAwait(false);

        int reqId = NextRequestId();
        Task<IReadOnlyList<ExecutionFill>> task = _wrapper.RequestExecutionLotsAsync(reqId);

        try
        {
            // A null filter defaults to a blank ExecutionFilter that asks for every execution.
            Send(() => _socket.reqExecutions(reqId, executionFilter ?? new IBApi.ExecutionFilter()));
            return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _wrapper.AbandonExecutionLotsRequest(reqId);
        }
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

        await _connectionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();

            if (_socket.IsConnected())
            {
                return;
            }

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
        finally
        {
            _connectionGate.Release();
        }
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
            // Leave no half-initialised session behind: a connected socket that silently discards
            // requests would make later calls take the fast path and hang instead of reconnecting.
            TrySend(() => _socket.eDisconnect());

            throw new InvalidOperationException(
                $"Interactive Brokers at {connectionInfo.Host}:{connectionInfo.Port} (clientId {connectionInfo.ClientId}) " +
                $"accepted the connection but did not finish initialising the API session within " +
                $"{_connectTimeout.TotalSeconds:0}s (no nextValidId callback).");
        }
        catch
        {
            // Cancellation or a connection failure can leave the socket connected but not ready;
            // disconnect so the next call reconnects instead of taking the fast path and hanging.
            TrySend(() => _socket.eDisconnect());
            throw;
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
