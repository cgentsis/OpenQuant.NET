namespace OpenQuant.Infrastructure;

/// <summary>
/// Computes the days-to-expiry (DTE) for an option contract.
/// </summary>
/// <remarks>
/// <para>
/// DTE is the calendar-day difference between the current date and the expiry date;
/// 0 means the option expires today; negative values indicate the option has already
/// expired. Time-of-day is ignored — only the date portion is compared.
/// </para>
/// <para>
/// Both providers (Yahoo Finance and Interactive Brokers) use this shared formula
/// to ensure consistent DTE semantics across the platform.
/// </para>
/// </remarks>
internal static class ExpiryDays
{
    /// <summary>
    /// Computes the calendar-day difference between the current date and the expiry date.
    /// </summary>
    /// <param name="expiry">The option expiration date.</param>
    /// <param name="now">The current date/time (time component is ignored).</param>
    /// <returns>
    /// The number of calendar days from <paramref name="now"/> to <paramref name="expiry"/>.
    /// Zero means the option expires on the current date; a negative value means the
    /// option has already expired.
    /// </returns>
    public static int DaysToExpiry(DateTime expiry, DateTime now) => (expiry.Date - now.Date).Days;
}
