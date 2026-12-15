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
    /// Retrieves recent executed trades for the specified connection.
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
}
