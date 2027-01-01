using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IBApi;
using OpenQuant.Infrastructure;
using OpenQuant.Models;
using OpenQuant.Symbols;

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Full implementation of <see cref="IInteractiveBrokersClient"/> that uses the official
/// OpenTws.IbApi library. It translates the callback‑based IB API into task‑based
/// async methods. The client maintains a single socket connection per instance.
/// </summary>
public class InteractiveBrokersClient : IInteractiveBrokersClient, IIbContractResolver, IDisposable
{
    private static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ConnectPollInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan OpenOrdersDrainTimeout = TimeSpan.FromSeconds(5);

    private readonly EClientSocket _socket;
    private readonly EWrapperImpl _wrapper;
    private readonly EReaderMonitorSignal _runSignal;
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private readonly SemaphoreSlim _holdingsGate = new(1, 1);
    private readonly SemaphoreSlim _openOrdersGate = new(1, 1);
    private readonly SemaphoreSlim _contractDetailsPacingGate = new(1, 1);
    private readonly Lock _writeLock = new();
    private readonly TimeSpan _connectTimeout;

    private volatile EReader? _reader;
    private Thread? _readerThread;
    private int _nextReqId;
    private long _lastContractDetailsStartTicks;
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
        _runSignal = new EReaderMonitorSignal();

        // Socket handshake gets its own signal (used only by sync eConnect's internal loop);
        // RunReader and our EReader use _runSignal so they never steal handshake signals.
        _socket = new EClientSocket(_wrapper, new EReaderMonitorSignal());
        _connectTimeout = connectTimeout;
        _readerThread = new Thread(RunReader) { IsBackground = true, Name = "IB-Reader" };
        _readerThread.Start();
    }

    /// <summary>
    /// Gets or sets the optional TWS market-data type (e.g. <c>1</c> live, <c>3</c> delayed, <c>4</c> delayed-frozen)
    /// applied via <c>reqMarketDataType</c> before option snapshot requests. <c>null</c> (default) leaves TWS's
    /// default market-data type unchanged. Set to <c>4</c> when real-time options data is not subscribed.
    /// </summary>
    public int? OptionSnapshotMarketDataType { get; set; }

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
    /// Gets the callback wrapper for driving IB callbacks in unit tests.
    /// </summary>
    internal EWrapperImpl Wrapper => _wrapper;

    /// <summary>
    /// Gets or sets the snapshot market-data timeout in milliseconds forwarded to the wrapper.
    /// Defaults to the wrapper's default (5000 ms). Intended for tests.
    /// </summary>
    internal int SnapshotTimeoutMs
    {
        get => _wrapper.SnapshotMarketDataTimeoutDurationMs;
        set => _wrapper.SnapshotMarketDataTimeoutDurationMs = value;
    }

    /// <summary>
    /// Gets or sets the minimum interval between consecutive <c>reqContractDetails</c> request start times.
    /// Defaults to 1100 ms — TWS silently drops bursting contract-detail requests under a soft pacing penalty.
    /// Tests override <c>RequestOptionContractDetailsAsync</c> so unit tests are unaffected by this delay.
    /// </summary>
    internal TimeSpan ContractDetailsMinInterval { get; set; } = TimeSpan.FromMilliseconds(1100);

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

        if (scope?.Right is { } requestedRights && (requestedRights & (OptionRights.Calls | OptionRights.Puts)) == 0)
        {
            return Array.Empty<OptionQuote>();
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

                // Step 2: Enumerate option contracts per (parameter, expiry). TWS silently ignores
                // option reqContractDetails requests that omit an expiry, so expiries come from
                // OptionParameter.expirations (pre-filtered by the DTE window before any request).
                // Prefer SMART when present to avoid enumerating identical US contracts on 20+ exchanges.
                var now = Now();
                var smartParams = parameters
                    .Where(p => string.Equals(p.exchange, "SMART", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var enumerationParams = smartParams.Count > 0 ? smartParams : parameters;

                int? minDays = scope?.MinExpiryDays;
                int? maxDays = scope?.MaxExpiryDays;
                var allDetails = new List<ContractDetails>();
                var seenConIds = new HashSet<int>();

#pragma warning disable S3267 // Sequential per-expiry requests with per-expiry error handling and cancellation.
                foreach (var param in enumerationParams)
                {
                    List<string?> candidateExpiries;
                    if (param.expirations is { Count: > 0 })
                    {
                        candidateExpiries = param.expirations
                            .Where(e => !string.IsNullOrWhiteSpace(e))
                            .Select(e => e.Trim())
                            .Where(e => DateTime.TryParseExact(
                                e,
                                "yyyyMMdd",
                                CultureInfo.InvariantCulture,
                                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                                out DateTime parsedExpiry)
                                && ExpiryMatchesScope(parsedExpiry, now, minDays, maxDays))
                            .Distinct(StringComparer.Ordinal)
                            .Select(e => (string?)e)
                            .OrderBy(e => e, StringComparer.Ordinal)
                            .ToList();
                    }
                    else
                    {
                        // Fallback for callers/tests supplying parameters without an expiry list.
                        candidateExpiries = new List<string?> { null };
                    }

                    foreach (string? expiry in candidateExpiries)
                    {
                        var partialContract = new Contract
                        {
                            SecType = "OPT",
                            Symbol = symbol,
                            Exchange = param.exchange,
                            Multiplier = string.IsNullOrWhiteSpace(param.multiplier) ? null : param.multiplier,
                            TradingClass = string.IsNullOrWhiteSpace(param.tradingClass) ? null : param.tradingClass,
                            LastTradeDateOrContractMonth = expiry,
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
                            // Error 200 (no contracts for this expiry/exchange) is expected during enumeration.
                            if (ex is not IbApiErrorException { ErrorCode: 200 })
                            {
                                await Console.Error.WriteLineAsync($"[IB] contract details failed for {param.exchange} expiry {expiry}: {ex.Message}", ct).ConfigureAwait(false);
                            }

                            continue;
                        }

                        foreach (var detail in details)
                        {
                            if (detail.Contract is { ConId: > 0 })
                            {
                                if (seenConIds.Add(detail.Contract.ConId))
                                {
                                    allDetails.Add(detail);
                                }
                            }
                            else
                            {
                                allDetails.Add(detail);
                            }
                        }
                    }
                }
#pragma warning restore S3267

                if (allDetails.Count == 0)
                {
                    return Array.Empty<OptionQuote>();
                }

                // Step 3: Scope filter — DTE window (for null-expiry fallback contracts), strike range, right.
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

                    // DTE filter (applies to contracts from the null-expiry fallback path;
                    // contracts pre-filtered by expiry are already in scope).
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
    public async Task<Contract> ResolveContractAsync(
        IbConnectionInfo connectionInfo,
        Contract candidate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidate.Symbol);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidate.SecType);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidate.Currency);

        ThrowIfDisposed();
        await EnsureConnectedAsync(connectionInfo, cancellationToken).ConfigureAwait(false);

        int reqId = NextRequestId();
        Task<IReadOnlyList<ContractDetails>> task = _wrapper.RequestContractDetailsAsync(reqId);

        try
        {
            SendContractDetailsRequest(reqId, candidate);
            IReadOnlyList<ContractDetails> details = await task.WaitAsync(
                TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);

            if (details.Count == 0)
            {
                return await ResolveViaMatchingSymbolsAsync(candidate, cancellationToken).ConfigureAwait(false);
            }

            Contract? uniqueMatch = FindUniqueMatch(details, candidate.Symbol, candidate.SecType, candidate.Currency, candidate);
            if (uniqueMatch is not null)
            {
                return BuildResolvedContract(uniqueMatch, candidate);
            }

            // No unique match found via contract details; fall back to matching symbols.
            return await ResolveViaMatchingSymbolsAsync(candidate, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            _wrapper.AbandonContractDetailsRequest(reqId);
            throw;
        }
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
    /// Finds a unique contract among details matching the expected symbol, security type, and currency.
    /// Returns the first contract in the highest-preference tier that contains exactly one distinct ConId.
    /// Tiers (in order): requested exchange preference, <c>SMART</c> exchange, all matching-symbol candidates.
    /// Throws <see cref="SymbolTranslationException"/> when the selected tier has multiple distinct ConIds.
    /// Ignores ConId less than or equal to zero and deduplicates identical ConIds.
    /// Symbol comparison is case-insensitive and normalizes dots and spaces for class-share equivalence.
    /// When <paramref name="requestedContract"/> is supplied, derivative terms (strike, right, expiry)
    /// and exchange preference are also applied. Returns <c>null</c> when no exact match exists.
    /// </summary>
    /// <param name="details">The contract details returned by IB.</param>
    /// <param name="expectedSymbol">The expected ticker symbol.</param>
    /// <param name="expectedSecType">The expected security type (e.g. "STK", "OPT").</param>
    /// <param name="expectedCurrency">The expected currency (e.g. "USD").</param>
    /// <param name="requestedContract">Optional contract providing exchange preference and derivative terms.</param>
    /// <returns>A matching <see cref="Contract"/>, or <c>null</c> when no exact match is found.</returns>
    /// <exception cref="SymbolTranslationException">Thrown when multiple distinct ConIds match the same symbol within the same preference tier.</exception>
    internal static Contract? FindUniqueMatch(
        IReadOnlyList<ContractDetails> details,
        string expectedSymbol,
        string expectedSecType,
        string expectedCurrency,
        Contract? requestedContract = null)
    {
        var filtered = new List<Contract>();
        var seenConIds = new HashSet<int>();
        var expectedSecTypeUpper = (expectedSecType ?? string.Empty).ToUpperInvariant();
        var expectedCurrencyUpper = (expectedCurrency ?? string.Empty).ToUpperInvariant();
        var requestedExchange = requestedContract?.Exchange;

        // Track whether the requested expiry is 8-char (day-level) so we can prefer exact day matches.
        bool reqExpiryIsDayLevel = requestedContract is not null
            && !string.IsNullOrWhiteSpace(requestedContract.LastTradeDateOrContractMonth)
            && requestedContract.LastTradeDateOrContractMonth.Length == 8
            && (requestedContract.SecType?.ToUpperInvariant() == "OPT" || requestedContract.SecType?.ToUpperInvariant() == "FUT");

        foreach (Contract? c in details.Where(d => d.Contract is not null && d.Contract.ConId > 0).Select(d => d.Contract))
        {
            if (c is null)
            {
                continue;
            }

            // Deduplicate by ConId (first seen wins).
            if (!seenConIds.Add(c.ConId))
            {
                continue;
            }

            // SecType must match (case-insensitive).
            string actualSecType = (c.SecType ?? string.Empty).ToUpperInvariant();
            if (!string.Equals(expectedSecTypeUpper, actualSecType, StringComparison.Ordinal))
            {
                continue;
            }

            // Currency must match (case-insensitive).
            string actualCurrency = (c.Currency ?? string.Empty).ToUpperInvariant();
            if (!string.Equals(expectedCurrencyUpper, actualCurrency, StringComparison.Ordinal))
            {
                continue;
            }

            // Symbol must match (case-insensitive, dot/space normalized for class shares).
            if (!SymbolsMatch(c.Symbol, expectedSymbol))
            {
                continue;
            }

            // Derivative term filtering: when the requested contract specifies strike, right, or expiry,
            // only include contracts that match those terms.
            if (requestedContract is not null && (actualSecType == "OPT" || actualSecType == "FUT"))
            {
                if (requestedContract.Strike > 0 && Math.Abs(c.Strike - requestedContract.Strike) > 1e-9)
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(requestedContract.Right)
                    && !string.Equals(requestedContract.Right, c.Right, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(requestedContract.LastTradeDateOrContractMonth))
                {
                    string reqExpiry = requestedContract.LastTradeDateOrContractMonth;
                    string contractExpiry = c.LastTradeDateOrContractMonth ?? string.Empty;

                    if (reqExpiry.Length == 8 && contractExpiry.Length >= 8)
                    {
                        // Exact 8-char day-level match.
                        if (!reqExpiry.Equals(contractExpiry[..8], StringComparison.Ordinal))
                        {
                            continue;
                        }
                    }
                    else if (reqExpiry.Length == 8 && contractExpiry.Length == 6)
                    {
                        // Requested day-level but contract is month-only — still allow as fallback.
                        if (!reqExpiry[..6].Equals(contractExpiry, StringComparison.Ordinal))
                        {
                            continue;
                        }
                    }
                    else if (reqExpiry.Length == 6 && contractExpiry.Length >= 6)
                    {
                        if (!reqExpiry.Equals(contractExpiry[..6], StringComparison.Ordinal))
                        {
                            continue;
                        }
                    }
                    else if (!string.Equals(reqExpiry, contractExpiry, StringComparison.Ordinal))
                    {
                        continue;
                    }
                }
            }

            filtered.Add(c);
        }

        if (filtered.Count == 0)
        {
            return null;
        }

        // When requested expiry is day-level (8-char), prefer exact day matches over month-only.
        if (reqExpiryIsDayLevel)
        {
            var exactDayMatches = filtered.Where(c =>
                !string.IsNullOrWhiteSpace(c.LastTradeDateOrContractMonth)
                && c.LastTradeDateOrContractMonth.Length >= 8
                && string.Equals(requestedContract!.LastTradeDateOrContractMonth, c.LastTradeDateOrContractMonth[..8], StringComparison.Ordinal)).ToList();
            if (exactDayMatches.Count > 0)
            {
                filtered = exactDayMatches;
            }
        }

        // Preference tiering: requested exchange > SMART > all.
        var requestedTier = new List<Contract>();
        var smartTier = new List<Contract>();
        var allTier = new List<Contract>();

        foreach (Contract c in filtered)
        {
            if (!string.IsNullOrWhiteSpace(requestedExchange)
                && !string.Equals(requestedExchange, "SMART", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(c.Exchange, requestedExchange, StringComparison.OrdinalIgnoreCase)
                    || (string.Equals(c.Exchange, "SMART", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(c.PrimaryExch, requestedExchange, StringComparison.OrdinalIgnoreCase))))
            {
                requestedTier.Add(c);
                continue;
            }

            if (string.Equals(c.Exchange, "SMART", StringComparison.OrdinalIgnoreCase))
            {
                smartTier.Add(c);
                continue;
            }

            allTier.Add(c);
        }

        // Determine selected tier in order of preference.
        List<Contract> selectedTier;
        string tierKind;

        if (!string.IsNullOrWhiteSpace(requestedExchange)
            && !string.Equals(requestedExchange, "SMART", StringComparison.OrdinalIgnoreCase)
            && requestedTier.Count > 0)
        {
            selectedTier = DedupeByConId(requestedTier);
            tierKind = $"exchange '{requestedExchange}'";
        }
        else if (smartTier.Count > 0)
        {
            selectedTier = DedupeByConId(smartTier);
            tierKind = "SMART";
        }
        else
        {
            selectedTier = DedupeByConId(allTier);
            tierKind = "all matching";
        }

        if (selectedTier.Count == 0)
        {
            return null;
        }

        if (selectedTier.Count == 1)
        {
            return selectedTier[0];
        }

        var distinctConIds = selectedTier.Select(c => c.ConId).Distinct().ToList();
        throw new SymbolTranslationException(
            $"Ambiguous contract resolution for symbol '{expectedSymbol}': " +
            $"multiple contracts in {tierKind} tier (ConIds {string.Join(", ", distinctConIds)}).",
            expectedSymbol);
    }

    /// <summary>
    /// Wraps the socket's <c>eConnect</c> call. Intended as a test seam so that
    /// subclasses can avoid opening a real network socket during unit tests.
    /// </summary>
    /// <param name="host">The TWS/IB Gateway host.</param>
    /// <param name="port">The TWS/IB Gateway port.</param>
    /// <param name="clientId">The client identifier.</param>
    internal virtual void ConnectSocket(string host, int port, int clientId) =>
        _socket.eConnect(host, port, clientId);

    /// <summary>
    /// Wraps the socket's <c>IsConnected</c> check. Intended as a test seam.
    /// </summary>
    /// <returns><c>true</c> when the socket reports connected.</returns>
    internal virtual bool IsSocketConnected() => _socket.IsConnected();

    /// <summary>
    /// Wraps the socket's <c>eDisconnect</c> call. Intended as a test seam so that
    /// cleanup methods do not hang on a fake socket.
    /// </summary>
    internal virtual void DisconnectSocket() => _socket.eDisconnect();

    /// <summary>
    /// Sends a <c>reqContractDetails</c> request on the socket. Intended as a test seam so that
    /// unit tests can intercept the request and drive callbacks without a live TWS connection.
    /// </summary>
    /// <param name="reqId">The request identifier.</param>
    /// <param name="contract">The contract to request details for.</param>
    internal virtual void SendContractDetailsRequest(int reqId, Contract contract) =>
        Send(() => _socket.reqContractDetails(reqId, contract));

    /// <summary>
    /// Sends a <c>reqMatchingSymbols</c> request on the socket. Intended as a test seam so that
    /// unit tests can intercept the request and drive callbacks without a live TWS connection.
    /// </summary>
    /// <param name="reqId">The request identifier.</param>
    /// <param name="pattern">The symbol pattern to search.</param>
    internal virtual void SendMatchingSymbolsRequest(int reqId, string pattern) =>
        Send(() => _socket.reqMatchingSymbols(reqId, pattern));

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

        if (IsSocketConnected())
        {
            return;
        }

        var acquired = false;
        try
        {
            await _connectionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;

            ThrowIfDisposed();

            if (IsSocketConnected())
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
                _runSignal.issueSignal();
                _wrapper.ResetApiReady();

                // Sync eConnect uses _signal exclusively (RunReader uses _runSignal), so its internal
                // handshake loop cannot lose signals; eConnect also sends startApi() on serverVersion.
                ConnectSocket(connectionInfo.Host, connectionInfo.Port, connectionInfo.ClientId);

                DateTimeOffset deadline = DateTimeOffset.UtcNow + _connectTimeout;
                while (!IsSocketConnected() && DateTimeOffset.UtcNow < deadline)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (!string.Equals(_wrapper.LastError, previousError, StringComparison.Ordinal))
                    {
                        // eConnect reported a failure through the error callback; no point in waiting.
                        break;
                    }

                    await Task.Delay(ConnectPollInterval, cancellationToken).ConfigureAwait(false);
                }

                if (!IsSocketConnected())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string detail = string.IsNullOrEmpty(_wrapper.LastError) ? string.Empty : $" Last error: {_wrapper.LastError}";
                    throw new InvalidOperationException(
                        $"Failed to connect to Interactive Brokers at {connectionInfo.Host}:{connectionInfo.Port} " +
                        $"(clientId {connectionInfo.ClientId}) within {_connectTimeout.TotalSeconds:0}s.{detail}");
                }

                // Connect our EReader to _runSignal so only RunReader ever consumes its signals.
                // EReader.Start loops while IsConnected(), which sync eConnect has already set true.
                var reader = new EReader(_socket, _runSignal);
                _reader = reader;
                reader.Start();
                _runSignal.issueSignal();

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
        // TWS reqSecDefOptParams requires the underlying's real ConId (0 fails with error 321).
        var stockContract = new Contract
        {
            SecType = "STK",
            Symbol = symbol,
            Exchange = "SMART",
        };

        IReadOnlyList<ContractDetails> stockDetails;
        try
        {
            stockDetails = await RequestOptionContractDetailsAsync(stockContract, cancellationToken).ConfigureAwait(false);
        }
        catch (IbApiErrorException ex) when (ex.ErrorCode == 200)
        {
            // TWS error 200 = underlying symbol not found — there are no options to return.
            return Array.Empty<OptionParameter>();
        }

        Contract? underlying = stockDetails
            .Where(d => d.Contract is not null && d.Contract.ConId > 0)
            .Select(d => d.Contract)
            .FirstOrDefault();

        if (underlying is null)
        {
            return Array.Empty<OptionParameter>();
        }

        if (ContractDetailsMinInterval > TimeSpan.Zero)
        {
            await Task.Delay(ContractDetailsMinInterval, cancellationToken).ConfigureAwait(false);
        }

        int reqId = NextRequestId();
        Task<IReadOnlyList<OptionParameter>> task = _wrapper.RequestOptionParametersAsync(reqId);

        try
        {
            string underlyingSymbol = string.IsNullOrWhiteSpace(underlying.Symbol) ? symbol : underlying.Symbol;
            string underlyingSecType = string.IsNullOrWhiteSpace(underlying.SecType) ? "STK" : underlying.SecType;
            Send(() => _socket.reqSecDefOptParams(reqId, underlyingSymbol, string.Empty, underlyingSecType, underlying.ConId));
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
        // Serialize reqContractDetails requests and enforce minimum spacing between starts;
        // TWS silently drops bursts of contract-details requests under a soft pacing penalty.
        await _contractDetailsPacingGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            TimeSpan interval = ContractDetailsMinInterval;
            if (interval > TimeSpan.Zero)
            {
                long lastStartTicks = Interlocked.Read(ref _lastContractDetailsStartTicks);
                if (lastStartTicks != 0)
                {
                    double elapsedMs = (DateTime.UtcNow.Ticks - lastStartTicks) / (double)TimeSpan.TicksPerMillisecond;
                    double remainingMs = interval.TotalMilliseconds - elapsedMs;
                    if (remainingMs > 0)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(remainingMs), cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            Interlocked.Exchange(ref _lastContractDetailsStartTicks, DateTime.UtcNow.Ticks);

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
        finally
        {
            _contractDetailsPacingGate.Release();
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
            if (OptionSnapshotMarketDataType is { } marketDataType)
            {
                Send(() => _socket.reqMarketDataType(marketDataType));
            }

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
        _runSignal.issueSignal();
        _readerThread?.Join(TimeSpan.FromSeconds(2));
        _readerThread = null;
        _reader = null;

        _connectionGate.Dispose();
        _holdingsGate.Dispose();
        _openOrdersGate.Dispose();
    }

    /// <summary>
    /// Deduplicates contracts by ConId, returning the first contract for each ConId.
    /// </summary>
    /// <param name="contracts">The contracts to deduplicate.</param>
    /// <returns>A new list with one contract per distinct ConId.</returns>
    private static List<Contract> DedupeByConId(IEnumerable<Contract> contracts) =>
        contracts.GroupBy(c => c.ConId).Select(g => g.First()).ToList();

    /// <summary>
    /// Builds the resolved contract from the matched IB contract while preserving instrument terms
    /// (strike, right, expiry/contract month, multiplier) and caller's IncludeExpired setting.
    /// Missing fields on a matching-symbol description fall back to the candidate's values.
    /// </summary>
    /// <param name="match">The contract matched by IB contract details or matching symbols.</param>
    /// <param name="candidate">The originally requested candidate contract.</param>
    /// <returns>An authoritative contract with <c>ConId</c> and complete derivative terms.</returns>
    private static Contract BuildResolvedContract(Contract match, Contract candidate) =>
        new()
        {
            ConId = match.ConId,
            Symbol = match.Symbol ?? candidate.Symbol,
            SecType = match.SecType ?? candidate.SecType,
            Currency = match.Currency ?? candidate.Currency,
            Exchange = match.Exchange,
            PrimaryExch = match.PrimaryExch,
            TradingClass = match.TradingClass ?? candidate.TradingClass,
            LocalSymbol = match.LocalSymbol,
            Strike = match.Strike > 0 ? match.Strike : candidate.Strike,
            Right = match.Right ?? candidate.Right,
            LastTradeDateOrContractMonth = match.LastTradeDateOrContractMonth ?? candidate.LastTradeDateOrContractMonth,
            Multiplier = match.Multiplier ?? candidate.Multiplier,
            IncludeExpired = candidate.IncludeExpired,
        };

    /// <summary>
    /// Determines whether two symbol strings match, normalizing dots and spaces for class-share equivalence.
    /// </summary>
    /// <param name="contractSymbol">The symbol from the IB contract.</param>
    /// <param name="expectedSymbol">The expected symbol.</param>
    /// <returns><c>true</c> when the symbols match after normalization.</returns>
    private static bool SymbolsMatch(string? contractSymbol, string expectedSymbol)
    {
        if (string.IsNullOrWhiteSpace(contractSymbol) || string.IsNullOrWhiteSpace(expectedSymbol))
        {
            return false;
        }

        string normalizedContract = contractSymbol.Replace('.', ' ');
        string normalizedExpected = expectedSymbol.Replace('.', ' ');
        return string.Equals(normalizedContract, normalizedExpected, StringComparison.OrdinalIgnoreCase);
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
    /// Checks whether a parsed expiry date falls inside the inclusive DTE bounds.
    /// </summary>
    private static bool ExpiryMatchesScope(DateTime expiry, DateTime now, int? minDays, int? maxDays)
    {
        int dte = ExpiryDays.DaysToExpiry(expiry, now);
        return (!minDays.HasValue || dte >= minDays.Value) && (!maxDays.HasValue || dte <= maxDays.Value);
    }

    /// <summary>
    /// Predicate that identifies transient IB errors suitable for retry.
    /// </summary>
    private static bool IsTransientError(Exception ex)
    {
        // Connection-level failures and timeout exceptions are transient.
        // TWS errors 200 (no security definition found) and 321 (invalid request) are permanent.
        return ex is not IbApiErrorException { ErrorCode: 200 or 321 }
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

        try
        {
            TrySend(() => DisconnectSocket());
        }
        finally
        {
            _reader = null;
            _runSignal.issueSignal();
            _wrapper.ResetApiReady();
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
            _runSignal.waitForSignal();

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

    /// <summary>
    /// Returns the next request identifier. Identifiers start at 1.
    /// </summary>
    /// <returns>A unique request identifier.</returns>
    private int NextRequestId() => Interlocked.Increment(ref _nextReqId);

    private async Task<Contract> ResolveViaMatchingSymbolsAsync(
        Contract candidate,
        CancellationToken cancellationToken)
    {
        int reqId = NextRequestId();
        Task<ContractDescription[]> task = _wrapper.RequestSymbolSamplesAsync(reqId);

        try
        {
            SendMatchingSymbolsRequest(reqId, candidate.Symbol);

            ContractDescription[] descriptions = await task.WaitAsync(
                TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);

            string expectedSecType = candidate.SecType?.ToUpperInvariant() ?? string.Empty;
            string expectedCurrency = candidate.Currency?.ToUpperInvariant() ?? string.Empty;
            Contract? uniqueMatch = null;
            var seenConIds = new HashSet<int>();

            foreach (Contract? contract in descriptions.Where(d => d.Contract is not null && d.Contract.ConId > 0).Select(d => d.Contract))
            {
                if (!seenConIds.Add(contract.ConId))
                {
                    continue;
                }

                string actualSecType = (contract.SecType ?? string.Empty).ToUpperInvariant();
                if (!string.Equals(expectedSecType, actualSecType, StringComparison.Ordinal))
                {
                    continue;
                }

                string actualCurrency = (contract.Currency ?? string.Empty).ToUpperInvariant();
                if (!string.Equals(expectedCurrency, actualCurrency, StringComparison.Ordinal))
                {
                    continue;
                }

                if (uniqueMatch is not null)
                {
                    throw new SymbolTranslationException(
                        $"Ambiguous contract resolution for symbol '{candidate.Symbol}': " +
                        $"multiple matching contracts found via reqMatchingSymbols (ConIds {uniqueMatch.ConId} and {contract.ConId}).",
                        candidate.Symbol);
                }

                uniqueMatch = contract;
            }

            if (uniqueMatch is not null)
            {
                return BuildResolvedContract(uniqueMatch, candidate);
            }

            throw new SymbolTranslationException(
                $"No matching contracts found for symbol '{candidate.Symbol}' via reqMatchingSymbols.",
                candidate.Symbol);
        }
        catch (Exception)
        {
            _wrapper.AbandonSymbolSamplesRequest(reqId);
            throw;
        }
    }
}
