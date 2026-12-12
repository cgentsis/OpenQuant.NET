using System.Collections.Generic;
using System.Globalization;

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Parses decimal values from Interactive Brokers account summary dictionaries.
/// </summary>
internal static class AccountSummaryParser
{
    /// <summary>
    /// Parses a decimal value from the account summary dictionary.
    /// </summary>
    /// <param name="dict">The account summary data dictionary.</param>
    /// <param name="tag">The tag to look up.</param>
    /// <returns>The parsed decimal value, or <c>0m</c> if the tag is missing or invalid.</returns>
    internal static decimal ParseDecimal(Dictionary<string, (string value, string currency)> dict, string tag)
    {
        if (dict.TryGetValue(tag, out var pair) && decimal.TryParse(pair.value, NumberStyles.Any, CultureInfo.InvariantCulture, out var result))
        {
            return result;
        }

        return 0m;
    }
}
