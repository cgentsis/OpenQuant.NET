using System.Collections.Generic;
using System.Threading;
using OpenQuant.Models;

namespace OpenQuant;

/// <summary>
/// Defines the contract for an option premium provider that retrieves a snapshot of
/// option chain prices. Contracts where all three prices (bid, ask, last) are null
/// are omitted from the result.
/// </summary>
public interface IOptionsProvider
{
    /// <summary>
    /// Retrieves option premium quotes for the given underlying <paramref name="symbol"/>.
    /// </summary>
    /// <param name="symbol">The underlying ticker symbol (e.g. "AAPL").</param>
    /// <param name="scope">Optional scope filter. A <c>null</c> value returns all expiries,
    /// all strikes, and both call and put sides. When provided, only in-scope contracts
    /// are included in the result.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>A read-only list of option quotes ordered by expiry then strike,
    /// then by right (Call before Put). DTE is the calendar-day difference between the
    /// current date and the expiry date (0 = expires today); bounds are inclusive.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the provider was constructed with an externally supplied
    /// <see cref="Providers.InteractiveBrokers.IInteractiveBrokersClient"/> rather than the
    /// <c>InteractiveBrokersProvider(IbConnectionInfo)</c> constructor. In that case the provider
    /// cannot determine which connection to use for option retrieval.
    /// </exception>
    Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(
        string symbol,
        OptionScope? scope = null,
        CancellationToken cancellationToken = default);
}
