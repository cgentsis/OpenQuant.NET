namespace OpenQuant;

using System.Threading;
using System.Threading.Tasks;
using OpenQuant.Models;

/// <summary>
/// Provides read‑only portfolio information from a brokerage service.
/// </summary>
public interface IPortfolioProvider
{
    /// <summary>Gets the display name of the provider.</summary>
    string Name { get; }

    /// <summary>Retrieves the high‑level account summary.</summary>
    Task<AccountSummary> GetAccountSummaryAsync(
        IbConnectionInfo connectionInfo,
        CancellationToken cancellationToken = default);

    /// <summary>Retrieves the current portfolio holdings.</summary>
    Task<IReadOnlyList<PortfolioHolding>> GetHoldingsAsync(
        IbConnectionInfo connectionInfo,
        CancellationToken cancellationToken = default);

    /// <summary>Retrieves all open orders for the account.</summary>
    Task<IReadOnlyList<OpenOrder>> GetOpenOrdersAsync(
        IbConnectionInfo connectionInfo,
        CancellationToken cancellationToken = default);

    /// <summary>Retrieves recent trades (executions) for the account.</summary>
    Task<IReadOnlyList<Trade>> GetTradesAsync(
        IbConnectionInfo connectionInfo,
        CancellationToken cancellationToken = default);

    /// <summary>Retrieves margin information for the account.</summary>
    Task<MarginInfo> GetMarginInfoAsync(
        IbConnectionInfo connectionInfo,
        CancellationToken cancellationToken = default);
}
