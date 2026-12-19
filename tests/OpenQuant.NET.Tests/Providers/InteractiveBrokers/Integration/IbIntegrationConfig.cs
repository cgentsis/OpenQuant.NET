using System;
using OpenQuant.Models;

namespace OpenQuant.Tests.Providers.InteractiveBrokers.Integration;

/// <summary>
/// Configuration for the opt-in Interactive Brokers integration tests. It is deserialized from
/// <c>interactive-brokers.local.json</c> in the test output folder.
/// </summary>
internal sealed class IbIntegrationConfig
{
    /// <summary>Gets a value indicating whether the integration tests should run.</summary>
    public bool Enabled { get; init; }

    /// <summary>Gets the TWS or IB Gateway host.</summary>
    public string Host { get; init; } = "127.0.0.1";

    /// <summary>Gets the API port. Paper Gateway: 4002, paper TWS: 7497, live: 4001/7496.</summary>
    public int Port { get; init; } = 4002;

    /// <summary>Gets the API client identifier.</summary>
    public int ClientId { get; init; } = 11;

    /// <summary>Gets the optional account identifier. <c>null</c> uses the logged-in account.</summary>
    public string? AccountId { get; init; }

    /// <summary>Gets the socket handshake timeout in seconds.</summary>
    public double ConnectTimeoutSeconds { get; init; } = 10;

    /// <summary>Gets the per-request timeout in seconds.</summary>
    public double RequestTimeoutSeconds { get; init; } = 30;

    /// <summary>Gets a value indicating whether holdings must be non-empty.</summary>
    public bool RequireHoldings { get; init; }

    /// <summary>Gets a value indicating whether open orders must be non-empty.</summary>
    public bool RequireOpenOrders { get; init; }

    /// <summary>Gets a value indicating whether trades must be non-empty.</summary>
    public bool RequireTrades { get; init; }

    /// <summary>Gets a value indicating whether historical data must be non-empty.</summary>
    public bool RequireHistoricalData { get; init; }

    /// <summary>Gets the configured socket handshake timeout.</summary>
    public TimeSpan ConnectTimeout => TimeSpan.FromSeconds(ConnectTimeoutSeconds);

    /// <summary>Gets the configured per-request timeout.</summary>
    public TimeSpan RequestTimeout => TimeSpan.FromSeconds(RequestTimeoutSeconds);

    /// <summary>
    /// Creates the connection information used by the tests.
    /// </summary>
    /// <returns>The connection configuration.</returns>
    public IbConnectionInfo ToConnectionInfo()
    {
        return new IbConnectionInfo
        {
            Host = Host,
            Port = Port,
            ClientId = ClientId,
            AccountId = string.IsNullOrWhiteSpace(AccountId) ? null : AccountId.Trim(),
        };
    }

    /// <summary>
    /// Checks the configuration for values that would make the tests meaningless.
    /// </summary>
    /// <returns>An error message, or <c>null</c> when the configuration is usable.</returns>
    public string? GetValidationError()
    {
        if (string.IsNullOrWhiteSpace(Host))
        {
            return "host must not be empty.";
        }

        if (Port is < 1 or > 65535)
        {
            return $"port must be between 1 and 65535 (was {Port}).";
        }

        if (ClientId < 0)
        {
            return $"clientId must be zero or greater (was {ClientId}).";
        }

        if (ConnectTimeoutSeconds <= 0)
        {
            return $"connectTimeoutSeconds must be greater than zero (was {ConnectTimeoutSeconds}).";
        }

        if (RequestTimeoutSeconds <= 0)
        {
            return $"requestTimeoutSeconds must be greater than zero (was {RequestTimeoutSeconds}).";
        }

        return null;
    }
}
