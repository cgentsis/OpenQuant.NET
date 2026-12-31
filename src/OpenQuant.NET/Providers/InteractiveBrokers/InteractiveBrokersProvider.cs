using System;
using System.Threading;
using System.Threading.Tasks;
using OpenQuant.Infrastructure;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// High-level provider that implements <see cref="IPortfolioProvider"/> and <see cref="IOptionsProvider"/>
/// using an <see cref="IInteractiveBrokersClient"/>. The provider forwards calls to the injected or
/// internally-created client, allowing unit tests to mock the client behavior.
///
/// Two constructors are supported:
/// <list type="bullet">
///   <item><description>
///     <see cref="InteractiveBrokersProvider(IInteractiveBrokersClient)"/> — legacy path.
///     The caller supplies an externally-created client. <see cref="IOptionsProvider.GetOptionPricesAsync"/>
///     throws <see cref="InvalidOperationException"/> on this path because the provider cannot know
///     which <see cref="IbConnectionInfo"/> to use.
///   </description></item>
///   <item><description>
///     <see cref="InteractiveBrokersProvider(IbConnectionInfo, RetryOptions?)"/> — owning path.
///     The provider creates and owns its own <see cref="InteractiveBrokersClient"/> and can fully
///     implement <see cref="IOptionsProvider"/>.
///   </description></item>
/// </list>
/// </summary>
public sealed class InteractiveBrokersProvider : IPortfolioProvider, IOptionsProvider, IDisposable
{
    private readonly IInteractiveBrokersClient _client;
    private readonly IbConnectionInfo? _connectionInfo;
    private readonly bool _ownsClient;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="InteractiveBrokersProvider"/> class.
    /// </summary>
    /// <param name="client">The low-level IB client used to retrieve data.</param>
    public InteractiveBrokersProvider(IInteractiveBrokersClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _connectionInfo = null;
        _ownsClient = false;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="InteractiveBrokersProvider"/> class that creates
    /// and owns its own <see cref="InteractiveBrokersClient"/>.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration for the IB API.</param>
    /// <param name="retryOptions">Optional retry policy configuration. Defaults to a new <see cref="RetryOptions"/>.</param>
    public InteractiveBrokersProvider(IbConnectionInfo connectionInfo, RetryOptions? retryOptions = null)
        : this(connectionInfo, retryOptions, client: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="InteractiveBrokersProvider"/> class.
    /// Intended for test use: allows injecting a concrete client instance.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration for the IB API.</param>
    /// <param name="retryOptions">Optional retry policy configuration. Defaults to a new <see cref="RetryOptions"/>.</param>
    /// <param name="client">The client instance to use. When <c>null</c>, a new <see cref="InteractiveBrokersClient"/> is created.</param>
    internal InteractiveBrokersProvider(IbConnectionInfo connectionInfo, RetryOptions? retryOptions, IInteractiveBrokersClient? client)
    {
        ArgumentNullException.ThrowIfNull(connectionInfo);
        _connectionInfo = connectionInfo;
        _ownsClient = true;
        _client = client ?? new InteractiveBrokersClient();
        if (_client is InteractiveBrokersClient concreteClient)
        {
            concreteClient.RetryOptions = retryOptions ?? new RetryOptions();
        }
    }

    /// <inheritdoc/>
    public string Name => "Interactive Brokers";

    /// <summary>
    /// Gets or sets the optional TWS market-data type forwarded to the concrete client for option
    /// snapshots (e.g. <c>4</c> for delayed-frozen data when live options data is not subscribed).
    /// Defaults to <c>null</c> (TWS default). No-op when using a non-concrete client.
    /// </summary>
    public int? OptionSnapshotMarketDataType
    {
        get => _client is InteractiveBrokersClient concrete ? concrete.OptionSnapshotMarketDataType : null;
        set
        {
            if (_client is InteractiveBrokersClient concrete)
            {
                concrete.OptionSnapshotMarketDataType = value;
            }
        }
    }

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

    /// <inheritdoc/>
    public Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(string symbol, OptionScope? scope = null, CancellationToken cancellationToken = default)
    {
        if (!_ownsClient)
        {
            throw new InvalidOperationException(
                "Option price retrieval requires the InteractiveBrokersProvider(IbConnectionInfo) constructor. "
                + "The provider was constructed with an externally supplied IInteractiveBrokersClient, "
                + "which cannot determine which IbConnectionInfo to use.");
        }

        return _client.GetOptionPricesAsync(_connectionInfo!, symbol, scope, cancellationToken);
    }

    /// <summary>
    /// Disposes the resources used by the provider.
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases the unmanaged resources used by the provider and optionally disposes the managed client.
    /// </summary>
    /// <param name="disposing"><c>true</c> to release both managed and unmanaged resources; <c>false</c> to release only unmanaged resources.</param>
    private void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (disposing && _ownsClient && _client is IDisposable disposableClient)
        {
            disposableClient.Dispose();
        }
    }
}
