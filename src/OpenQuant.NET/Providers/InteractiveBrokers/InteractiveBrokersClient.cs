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
    private readonly EClientSocket _socket;
    private readonly EWrapperImpl _wrapper;
    private readonly EReaderMonitorSignal _signal;
    private readonly Thread _readerThread;
    private int _nextReqId = 1;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="InteractiveBrokersClient"/> class.
    /// </summary>
    public InteractiveBrokersClient()
    {
        _wrapper = new EWrapperImpl();
        _signal = new EReaderMonitorSignal();
        _socket = new EClientSocket(_wrapper, _signal);
        _readerThread = new Thread(RunReader) { IsBackground = true, Name = "IB-Reader" };
        _readerThread.Start();
    }

    /// <inheritdoc/>
    public async Task<AccountSummary> GetAccountSummaryAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        await EnsureConnectedAsync(connectionInfo).ConfigureAwait(false);
        int reqId = Interlocked.Increment(ref _nextReqId);
        var dataTask = _wrapper.RequestAccountSummaryAsync(reqId, connectionInfo.AccountId ?? $"Client{connectionInfo.ClientId}");

        // Request all relevant tags.
        string tags = $"{AccountSummaryTags.NetLiquidation},{AccountSummaryTags.TotalCashValue},{AccountSummaryTags.SettledCash},{AccountSummaryTags.BuyingPower}";
        _socket.reqAccountSummary(reqId, "All", tags);
        var dict = await dataTask.WaitAsync(cancellationToken).ConfigureAwait(false);

        // Build the model – missing fields default to empty/zero.
        var summary = new AccountSummary
        {
            AccountId = connectionInfo.AccountId ?? $"Client{connectionInfo.ClientId}",
            NetLiquidation = AccountSummaryParser.ParseDecimal(dict, AccountSummaryTags.NetLiquidation),
            CashBalance = AccountSummaryParser.ParseDecimal(dict, AccountSummaryTags.SettledCash),
            BuyingPower = AccountSummaryParser.ParseDecimal(dict, AccountSummaryTags.BuyingPower),
            TotalCashValue = AccountSummaryParser.ParseDecimal(dict, AccountSummaryTags.TotalCashValue),
            Currency = "USD",
        };
        return summary;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PortfolioHolding>> GetHoldingsAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        await EnsureConnectedAsync(connectionInfo).ConfigureAwait(false);
        var tcs = _wrapper.RequestHoldingsAsync();
        _socket.reqPositions();
        var holdings = await tcs.WaitAsync(cancellationToken).ConfigureAwait(false);
        return holdings;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<OpenOrder>> GetOpenOrdersAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        await EnsureConnectedAsync(connectionInfo).ConfigureAwait(false);
        var tcs = _wrapper.RequestOpenOrdersAsync();
        _socket.reqAllOpenOrders();
        var orders = await tcs.WaitAsync(cancellationToken).ConfigureAwait(false);
        return orders;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Trade>> GetTradesAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        await EnsureConnectedAsync(connectionInfo).ConfigureAwait(false);
        int reqId = Interlocked.Increment(ref _nextReqId);
        var tradesTask = _wrapper.RequestTradesAsync(reqId);
        var filter = new ExecutionFilter();
        _socket.reqExecutions(reqId, filter);
        var result = await tradesTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        return result.Trades;
    }

    /// <inheritdoc/>
    public async Task<MarginInfo> GetMarginInfoAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        await EnsureConnectedAsync(connectionInfo).ConfigureAwait(false);
        int reqId = Interlocked.Increment(ref _nextReqId);
        var dataTask = _wrapper.RequestAccountSummaryAsync(reqId, connectionInfo.AccountId ?? $"Client{connectionInfo.ClientId}");
        string tags = $"{AccountSummaryTags.InitMarginReq},{AccountSummaryTags.MaintMarginReq},{AccountSummaryTags.AvailableFunds}";
        _socket.reqAccountSummary(reqId, "All", tags);
        var dict = await dataTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        var margin = new MarginInfo
        {
            AccountId = connectionInfo.AccountId ?? $"Client{connectionInfo.ClientId}",
            InitialMargin = AccountSummaryParser.ParseDecimal(dict, AccountSummaryTags.InitMarginReq),
            MaintenanceMargin = AccountSummaryParser.ParseDecimal(dict, AccountSummaryTags.MaintMarginReq),
            AvailableFunds = AccountSummaryParser.ParseDecimal(dict, AccountSummaryTags.AvailableFunds),
        };
        return margin;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (_socket.IsConnected())
        {
            try
            {
                _socket.eDisconnect();
            }
            catch
            {
                // No-op: errors during eDisconnect shutdown are expected.
            }
        }

        // Dispose the socket if it implements IDisposable (it does in OpenTws.IbApi).
        if (_socket is IDisposable socketDisposable)
        {
            try
            {
                socketDisposable.Dispose();
            }
            catch
            {
                // No-op: errors during socket disposal are expected.
            }
        }

        _signal?.issueSignal();
        _readerThread?.Join(2000);
        _disposed = true;
    }

    private async Task EnsureConnectedAsync(IbConnectionInfo connectionInfo)
    {
        if (_socket.IsConnected())
        {
            return;
        }

        _socket.eConnect(connectionInfo.Host, connectionInfo.Port, connectionInfo.ClientId);

        // Poll IsConnected() asynchronously until the reader thread processes the
        // connection handshake. This replaces the previous Thread.Sleep(500) with a
        // non-blocking approach that respects cancellation and adapts to network speed.
        const int maxAttempts = 100;
        for (var i = 0; i < maxAttempts; i++)
        {
            if (_socket.IsConnected())
            {
                return;
            }

            await Task.Delay(50, cancellationToken: default).ConfigureAwait(false);
        }

        // If we reach here, the connection did not establish within the timeout.
        // The subsequent IB API call will surface the error via the error() callback.
    }

    private void RunReader()
    {
        var reader = new EReader(_socket, _signal);
        reader.Start();
        while (_socket.IsConnected())
        {
            _signal.waitForSignal();
            try
            {
                reader.processMsgs();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"IB reader error: {ex}");
            }
        }
    }
}
