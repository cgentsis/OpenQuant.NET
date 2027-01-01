using IBApi;
using OpenQuant.Models;
using OpenQuant.Symbols;

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Resolves a candidate <see cref="Contract"/> to an authoritative Interactive Brokers
/// contract with a valid <see cref="Contract.ConId"/> using <c>reqContractDetails</c>
/// with an optional <c>reqMatchingSymbols</c> fallback.
/// </summary>
/// <remarks>
/// This interface provides the authoritative contract resolution that the offline
/// <see cref="ISymbolTranslator"/> cannot supply. Implementations must return a contract
/// with <see cref="Contract.ConId"/> greater than zero.
/// </remarks>
public interface IIbContractResolver
{
    /// <summary>
    /// Resolves a candidate <see cref="Contract"/> to an authoritative IB contract with a valid
    /// <see cref="Contract.ConId"/>.
    /// </summary>
    /// <param name="connectionInfo">Connection configuration for the IB client.</param>
    /// <param name="candidate">The candidate contract to resolve.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An authoritative <see cref="Contract"/> with <see cref="Contract.ConId"/> greater than zero.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="candidate"/> (or its <see cref="Contract.Symbol"/>, <see cref="Contract.SecType"/>, or <see cref="Contract.Currency"/>) is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when <see cref="Contract.Symbol"/>, <see cref="Contract.SecType"/>, or <see cref="Contract.Currency"/> on <paramref name="candidate"/> is empty or whitespace.</exception>
    /// <exception cref="SymbolTranslationException">Thrown when no unique match exists.</exception>
    Task<Contract> ResolveContractAsync(
        IbConnectionInfo connectionInfo,
        Contract candidate,
        CancellationToken cancellationToken = default);
}
