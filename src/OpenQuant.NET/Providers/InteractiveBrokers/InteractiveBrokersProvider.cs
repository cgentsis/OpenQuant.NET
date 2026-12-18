using System.Threading;
using System.Threading.Tasks;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// High-level provider that implements <see cref="IPortfolioProvider"/> using an <see cref="IInteractiveBrokersClient"/>.
/// The provider simply forwards calls to the injected client, allowing unit tests to mock
/// the client behavior.
/// </summary>
public sealed class InteractiveBrokersProvider : IPortfolioProvider
{
    private readonly IInteractiveBrokersClient _client;

    /// <summary>
    /// Initializes a new instance of the <see cref="InteractiveBrokersProvider"/> class.
    /// </summary>
    /// <param name="client">The low-level IB client used to retrieve data.</param>
    public InteractiveBrokersProvider(IInteractiveBrokersClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    /// <inheritdoc/>
    public string Name => "Interactive Brokers";

    /// <inheritdoc/>
    public Task<AccountSummary> GetAccountSummaryAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionInfo);
        return _client.GetAccountSummaryAsync(connectionInfo, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<PortfolioHolding>> GetHoldingsAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionInfo);
        return _client.GetHoldingsAsync(connectionInfo, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<OpenOrder>> GetOpenOrdersAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionInfo);
        return _client.GetOpenOrdersAsync(connectionInfo, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<Trade>> GetTradesAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionInfo);
        return _client.GetTradesAsync(connectionInfo, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<MarginInfo> GetMarginInfoAsync(IbConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionInfo);
        return _client.GetMarginInfoAsync(connectionInfo, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<ExecutionFill>> GetExecutionFillsAsync(IbConnectionInfo connectionInfo, IBApi.ExecutionFilter? executionFilter = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionInfo);
        return _client.GetExecutionsAsync(connectionInfo, executionFilter, cancellationToken);
    }
}
