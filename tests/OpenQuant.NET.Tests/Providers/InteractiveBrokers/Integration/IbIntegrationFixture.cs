using System;
using System.Threading;
using System.Threading.Tasks;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;
using Xunit;

namespace OpenQuant.Tests.Providers.InteractiveBrokers.Integration;

/// <summary>
/// Declares the collection that shares a single Interactive Brokers connection between tests.
/// </summary>
[CollectionDefinition(IbIntegrationFixture.CollectionName)]
public sealed class IbIntegrationCollection : ICollectionFixture<IbIntegrationFixture>
{
}

/// <summary>
/// Owns the single connection shared by the live Interactive Brokers integration tests. The
/// connection is opened once for the whole collection and closed when the collection finishes.
/// </summary>
public sealed class IbIntegrationFixture : IAsyncLifetime
{
    /// <summary>The xUnit collection name used by the live tests.</summary>
    public const string CollectionName = "InteractiveBrokers";

    private InteractiveBrokersClient? _client;
    private InteractiveBrokersProvider? _provider;

    /// <summary>Gets the connected client shared by the tests.</summary>
    public InteractiveBrokersClient Client =>
        _client ?? throw new InvalidOperationException("The Interactive Brokers integration fixture is not initialized.");

    /// <summary>Gets the provider shared by the tests.</summary>
    public InteractiveBrokersProvider Provider =>
        _provider ?? throw new InvalidOperationException("The Interactive Brokers integration fixture is not initialized.");

    /// <summary>Gets the configuration that enabled the tests.</summary>
    internal IbIntegrationConfig Config { get; private set; } = null!;

    /// <inheritdoc/>
    public async Task InitializeAsync()
    {
        if (!IbIntegrationConfigLoader.TryLoad(out IbIntegrationConfig? config, out string reason) || config is null)
        {
            throw new InvalidOperationException(reason);
        }

        Config = config;

        var client = new InteractiveBrokersClient(Config.ConnectTimeout);
        _client = client;

        try
        {
            // Warm the connection up once so a broken gateway fails every test with one clear error
            // instead of a different connection timeout per test.
            using var timeout = new CancellationTokenSource(Config.RequestTimeout);
            await client.GetAccountSummaryAsync(Config.ToConnectionInfo(), timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            _client = null;
            client.Dispose();
            throw;
        }

        // Create the owning-ctor provider on a ClientId no test uses (live tests use +1 and +2).
        var providerConnection = Config.ToConnectionInfo() with { ClientId = Config.ClientId + 5 };

        var provider = new InteractiveBrokersProvider(providerConnection);
        _provider = provider;

        try
        {
            using var timeout = new CancellationTokenSource(Config.RequestTimeout);
            await provider.GetAccountSummaryAsync(providerConnection, timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            _provider = null;
            provider.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public Task DisposeAsync()
    {
        _provider?.Dispose();
        _provider = null;
        _client?.Dispose();
        _client = null;
        return Task.CompletedTask;
    }
}
