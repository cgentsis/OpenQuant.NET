namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Snapshot of the latest bid/ask/last prices received for an IB market-data request.
/// </summary>
/// <param name="bid">The latest bid price, or <c>null</c> if not available.</param>
/// <param name="ask">The latest ask price, or <c>null</c> if not available.</param>
/// <param name="last">The latest last/trade price, or <c>null</c> if not available.</param>
internal sealed record OptionSnapshot(
    double? bid,
    double? ask,
    double? last);
