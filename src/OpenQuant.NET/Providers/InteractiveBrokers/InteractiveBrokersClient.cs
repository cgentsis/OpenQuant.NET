using IBApi;
using OpenQuant.Models;

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Basic implementation of <see cref="IInteractiveBrokersClient"/> that uses the official
/// OpenTws.IbApi library. The full implementation would translate the asynchronous
/// callback‑based IB API into task‑based results. For unit‑testing the provider
/// the concrete class is not required – a mock client can be injected – but the
/// class is provided to satisfy the runtime contract.
/// </summary>
public sealed class InteractiveBrokersClient : IInteractiveBrokersClient
{
    /// <inheritdoc/>
    public Task<AccountSummary> GetAccountSummaryAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        // A full implementation would connect to TWS/IB Gateway, request the
        // account summary via EClient.reqAccountSummary, and collect the data via
        // the EWrapper callbacks. This is beyond the scope of the current task.
        // Throwing NotSupportedException clearly signals that the method is not
        // usable in this minimal version.
        throw new NotSupportedException("InteractiveBrokersClient.GetAccountSummaryAsync is not implemented in the minimal version.");
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<PortfolioHolding>> GetHoldingsAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException("InteractiveBrokersClient.GetHoldingsAsync is not implemented in the minimal version.");
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<OpenOrder>> GetOpenOrdersAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException("InteractiveBrokersClient.GetOpenOrdersAsync is not implemented in the minimal version.");
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<Trade>> GetTradesAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException("InteractiveBrokersClient.GetTradesAsync is not implemented in the minimal version.");
    }

    /// <inheritdoc/>
    public Task<MarginInfo> GetMarginInfoAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException("InteractiveBrokersClient.GetMarginInfoAsync is not implemented in the minimal version.");
    }
}
