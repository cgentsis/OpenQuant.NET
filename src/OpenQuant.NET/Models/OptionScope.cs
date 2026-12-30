namespace OpenQuant.Models;

/// <summary>
/// Filters the option chain returned by <see cref="IOptionsProvider.GetOptionPricesAsync"/>.
/// All properties are <c>init</c>-only so the scope is immutable after construction.
/// </summary>
public sealed record OptionScope
{
    /// <summary>
    /// Gets the minimum strike price (inclusive). <c>null</c> means no lower bound.
    /// </summary>
    public double? MinStrike { get; init; }

    /// <summary>
    /// Gets the maximum strike price (inclusive). <c>null</c> means no upper bound.
    /// </summary>
    public double? MaxStrike { get; init; }

    /// <summary>
    /// Gets the minimum days-to-expiry (inclusive). <c>null</c> means no lower bound.
    /// When <see cref="MinExpiryDays"/> equals <see cref="MaxExpiryDays"/>, only that
    /// specific days-to-expiry value is selected.
    /// DTE is the calendar-day difference between the current date and the expiry date
    /// (0 = expires today); bounds are inclusive.
    /// </summary>
    public int? MinExpiryDays { get; init; }

    /// <summary>
    /// Gets the maximum days-to-expiry (inclusive). <c>null</c> means no upper bound.
    /// When <see cref="MinExpiryDays"/> equals <see cref="MaxExpiryDays"/>, only that
    /// specific days-to-expiry value is selected.
    /// DTE is the calendar-day difference between the current date and the expiry date
    /// (0 = expires today); bounds are inclusive.
    /// </summary>
    public int? MaxExpiryDays { get; init; }

    /// <summary>
    /// Gets the option side filter. Defaults to <see cref="OptionRights.All"/> (both calls and puts).
    /// </summary>
    public OptionRights Right { get; init; } = OptionRights.All;
}
