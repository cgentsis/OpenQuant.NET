using IBApi;
using OpenQuant.Models;

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Low-level client abstraction over the Interactive Brokers API.
/// Implementations perform the actual network calls and translate IB responses
/// into the high-level model records.
/// </summary>
public interface IInteractiveBrokersClient
{
    /// <summary>
    /// Retrieves the account summary for the specified connection.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>The account summary.</returns>
    Task<AccountSummary> GetAccountSummaryAsync(
        IbConnectionInfo connectionInfo,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the current portfolio holdings for the specified connection.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>Read‑only list of holdings.</returns>
    Task<IReadOnlyList<PortfolioHolding>> GetHoldingsAsync(
        IbConnectionInfo connectionInfo,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all open orders for the specified connection.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>Read‑only list of open orders.</returns>
    Task<IReadOnlyList<OpenOrder>> GetOpenOrdersAsync(
        IbConnectionInfo connectionInfo,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves recent executed trades for the specified connection. When
    /// <see cref="IbConnectionInfo.AccountId"/> is set, returned executions are scoped to that account.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>Read‑only list of trades.</returns>
    Task<IReadOnlyList<Trade>> GetTradesAsync(
        IbConnectionInfo connectionInfo,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves margin information for the specified connection.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>Margin information.</returns>
    Task<MarginInfo> GetMarginInfoAsync(
        IbConnectionInfo connectionInfo,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves execution lots (per-fill lots) for the specified connection, optionally
    /// filtered by an <see cref="IBApi.ExecutionFilter"/>.
    ///
    /// Each execution lot represents a single fill — every partial fill, correction, or
    /// leg of a combo order appears as its own record. Unlike <see cref="GetTradesAsync"/>,
    /// which returns a simplified <see cref="Trade"/> model, this method returns full
    /// <see cref="ExecutionFill"/> records including commission and realized P&amp;L from
    /// the associated commission report.
    ///
    /// This method maps directly to the IB API's <c>reqExecutions</c> call. When
    /// <see cref="IbConnectionInfo.AccountId"/> is set, it is applied to the IB execution filter and
    /// returned fills are also scoped to that account.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <param name="executionFilter">
    /// Optional filter to narrow results. Pass <c>null</c> for a default filter that
    /// returns every execution of every client and order.
    /// </param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>Read‑only list of execution lots.</returns>
    Task<IReadOnlyList<ExecutionFill>> GetExecutionsAsync(
        IbConnectionInfo connectionInfo,
        IBApi.ExecutionFilter? executionFilter = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves execution lots (per-fill lots) for the specified connection, optionally
    /// filtered by an <see cref="IBApi.ExecutionFilter"/>.
    ///
    /// This is an alias for <see cref="GetExecutionsAsync"/> and exists for compatibility
    /// with callers that expect the traditional IB terminology of "execution lots".
    /// </summary>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <param name="executionFilter">
    /// Optional filter to narrow results. Pass <c>null</c> for a default filter that
    /// returns every execution of every client and order.
    /// </param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>Read‑only list of execution lots.</returns>
    Task<IReadOnlyList<ExecutionFill>> GetExecutionLotsAsync(
        IbConnectionInfo connectionInfo,
        IBApi.ExecutionFilter? executionFilter = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves historical OHLCV candle data for the specified contract and date range.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <param name="contract">IB contract representing the security.</param>
    /// <param name="from">Start of the date range (inclusive).</param>
    /// <param name="to">End of the date range (inclusive).</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>Read‑only list of <see cref="Candle"/> objects ordered by timestamp.</returns>
    Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(
            IbConnectionInfo connectionInfo,
            Contract contract,
            DateTimeOffset from,
            DateTimeOffset to,
            CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves option premium prices for the specified underlying symbol.
    ///
    /// The method enumerates option contracts via the IB API, applies the optional
    /// <paramref name="scope"/> filter (DTE window, strike range, right), requests
    /// market-data snapshots for each in-scope contract, and returns the results as
    /// <see cref="OptionQuote"/> records.
    ///
    /// If a snapshot request fails for an individual contract, that contract is
    /// silently skipped (the failure is logged to the console) rather than failing
    /// the entire call.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration.</param>
    /// <param name="symbol">The underlying ticker symbol (e.g. "AAPL").</param>
    /// <param name="scope">Optional scope filter for DTE, strike range, and option side.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>Read‑only list of option quotes, or an empty list when no contracts match.</returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="symbol"/> is null or empty.
    /// </exception>
    Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(
        IbConnectionInfo connectionInfo,
        string symbol,
        OptionScope? scope,
        CancellationToken cancellationToken = default);
}
