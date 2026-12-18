using System;
using System.Collections.Generic;
using System.Globalization;
using IBApi;

namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// Parses decimal values from Interactive Brokers account summary dictionaries.
/// </summary>
internal static class AccountSummaryParser
{
    /// <summary>
    /// Attempts to parse a required account summary value, distinguishing missing or invalid data from a real zero.
    /// </summary>
    /// <param name="dict">The account summary data dictionary.</param>
    /// <param name="tag">The tag to look up.</param>
    /// <returns>The parsed decimal value.</returns>
    /// <exception cref="InvalidOperationException">The tag is missing or cannot be parsed as a decimal.</exception>
    internal static decimal RequireDecimal(Dictionary<string, (string value, string currency)> dict, string tag)
    {
        if (TryParseDecimal(dict, tag, out decimal result))
        {
            return result;
        }

        throw new InvalidOperationException($"IB account summary tag '{tag}' is missing or not a valid decimal.");
    }

    /// <summary>
    /// Attempts to parse an account summary value without throwing.
    /// </summary>
    /// <param name="dict">The account summary data dictionary.</param>
    /// <param name="tag">The tag to look up.</param>
    /// <param name="result">The parsed value when successful.</param>
    /// <returns><c>true</c> when the tag was present and valid.</returns>
    internal static bool TryParseDecimal(
        Dictionary<string, (string value, string currency)> dict,
        string tag,
        out decimal result)
    {
        if (dict.TryGetValue(tag, out (string value, string currency) pair))
        {
            return decimal.TryParse(
                pair.value,
                NumberStyles.Any,
                CultureInfo.InvariantCulture,
                out result);
        }

        result = 0m;
        return false;
    }

    /// <summary>
    /// Attempts to resolve a cash balance from account summary data, preferring
    /// <c>SettledCash</c> (cash actually available for trading) and falling back to
    /// <c>TotalCashValue</c> when settled cash is unavailable.
    /// </summary>
    /// <param name="dict">The account summary data dictionary.</param>
    /// <param name="result">The resolved cash balance when successful.</param>
    /// <returns>
    /// <c>true</c> when either <c>SettledCash</c> or <c>TotalCashValue</c> was present
    /// and parseable; <c>false</c> when neither was available.
    /// </returns>
    internal static bool TryGetCashBalance(
        Dictionary<string, (string value, string currency)> dict,
        out decimal result)
    {
        // Prefer SettledCash — it excludes unsettled proceeds and is the true
        // cash available for trading.
        if (TryParseDecimal(dict, AccountSummaryTags.SettledCash, out result))
        {
            return true;
        }

        // Fall back to TotalCashValue when settled cash is not reported.
        if (TryParseDecimal(dict, AccountSummaryTags.TotalCashValue, out result))
        {
            return true;
        }

        result = 0m;
        return false;
    }

    /// <summary>
    /// Resolves a cash balance from account summary data, throwing when neither
    /// <c>SettledCash</c> nor <c>TotalCashValue</c> is available or parseable.
    /// </summary>
    /// <param name="dict">The account summary data dictionary.</param>
    /// <returns>The resolved cash balance.</returns>
    /// <exception cref="InvalidOperationException">Neither SettledCash nor TotalCashValue is available or parseable.</exception>
    internal static decimal RequireCashBalance(Dictionary<string, (string value, string currency)> dict)
    {
        if (TryGetCashBalance(dict, out decimal result))
        {
            return result;
        }

        throw new InvalidOperationException(
            "IB account summary did not include a valid SettledCash or TotalCashValue value. "
            + "This may indicate the account is not yet fully initialised or the tags are unavailable.");
    }
}
