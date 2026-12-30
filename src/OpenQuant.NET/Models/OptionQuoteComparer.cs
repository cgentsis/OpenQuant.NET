using System.Collections.Generic;

namespace OpenQuant.Models;

/// <summary>
/// Compares <see cref="OptionQuote"/> instances for sorting the option chain.
/// </summary>
/// <remarks>
/// <para>
/// Sorts by <see cref="OptionQuote.Expiry"/> ascending, then by
/// <see cref="OptionQuote.Strike"/> ascending, then by
/// <see cref="OptionQuote.Right"/> ascending (Call = 0 before Put = 1).
/// </para>
/// <para>
/// This ordering matches the documented contract of
/// <see cref="IOptionsProvider.GetOptionPricesAsync"/> which requires results
/// "ordered by expiry then strike".
/// </para>
/// </remarks>
internal sealed class OptionQuoteComparer : IComparer<OptionQuote>
{
    /// <summary>
    /// A cached singleton instance to avoid repeated allocations during sort.
    /// </summary>
    internal static readonly OptionQuoteComparer Default = new();

    /// <inheritdoc/>
    public int Compare(OptionQuote? a, OptionQuote? b)
    {
        if (a is null)
        {
            return b is null ? 0 : -1;
        }

        if (b is null)
        {
            return 1;
        }

        var cmp = a.Expiry.CompareTo(b.Expiry);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = a.Strike.CompareTo(b.Strike);
        if (cmp != 0)
        {
            return cmp;
        }

        return a.Right.CompareTo(b.Right);
    }
}
