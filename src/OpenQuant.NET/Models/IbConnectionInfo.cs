namespace OpenQuant.Models;

/// <summary>
/// Connection configuration for Interactive Brokers TWS or IB Gateway.
/// </summary>
public sealed record IbConnectionInfo
{
    /// <summary>Gets the hostname or IP address of the TWS/IB Gateway instance.</summary>
    public required string Host { get; init; }

    /// <summary>Gets the port number on which the API server listens (default 7496 for TWS, 4001 for IB Gateway).</summary>
    public required int Port { get; init; }

    /// <summary>Gets the client identifier used to distinguish this client from others.</summary>
    public required int ClientId { get; init; }

    /// <summary>Gets the Interactive Brokers account identifier (e.g., "U1234567").</summary>
    public string? AccountId { get; init; }
}
