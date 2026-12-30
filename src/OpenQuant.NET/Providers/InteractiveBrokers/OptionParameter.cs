namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Parameter metadata reported by the IB <c>securityDefinitionOptionParameter</c> callback.
/// Each call represents one option contract specification for the requested underlying.
/// </summary>
/// <param name="exchange">The exchange where the option trades.</param>
/// <param name="underlyingConId">The underlying contract ID.</param>
/// <param name="tradingClass">The trading class of the option (e.g. "ESP").</param>
/// <param name="multiplier">The contract multiplier (e.g. "100").</param>
/// <param name="expirations">The list of available expiration dates.</param>
/// <param name="strikes">The list of available strike prices.</param>
internal sealed record OptionParameter(
    string exchange,
    int underlyingConId,
    string tradingClass,
    string multiplier,
    IReadOnlyList<string> expirations,
    IReadOnlyList<string> strikes);
