namespace OpenQuant.Models;

/// <summary>
/// Margin information for an Interactive Brokers account.
/// </summary>
public sealed record MarginInfo
{
    /// <summary>Gets the required initial margin.</summary>
    public required decimal InitialMargin { get; init; }

    /// <summary>Gets the required maintenance margin.</summary>
    public required decimal MaintenanceMargin { get; init; }

    /// <summary>Gets the amount of funds available for new positions.</summary>
    public required decimal AvailableFunds { get; init; }
}
