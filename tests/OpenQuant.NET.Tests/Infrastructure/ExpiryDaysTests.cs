using System;
using OpenQuant.Infrastructure;

using Xunit;

namespace OpenQuant.Tests.Infrastructure;

public class ExpiryDaysTests
{
    [Fact]
    public void DaysToExpiry_SameDay_ReturnsZero()
    {
        var sameDay = new DateTime(2026, 1, 15, 10, 30, 0, DateTimeKind.Utc);
        Assert.Equal(0, ExpiryDays.DaysToExpiry(sameDay, sameDay));
    }

    [Fact]
    public void DaysToExpiry_FutureDateOnly_ReturnsPositive()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var expiry = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(1, ExpiryDays.DaysToExpiry(expiry, now));
    }

    [Fact]
    public void DaysToExpiry_PastDate_ReturnsNegative()
    {
        var now = new DateTime(2026, 1, 5, 12, 0, 0, DateTimeKind.Utc);
        var expiry = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(-3, ExpiryDays.DaysToExpiry(expiry, now));
    }

    [Fact]
    public void DaysToExpiry_TimeOfDayIgnored()
    {
        // Expiry 2026-01-02T16:00Z, now 2026-01-01T00:00Z → 1 calendar day.
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var expiry = new DateTime(2026, 1, 2, 16, 0, 0, DateTimeKind.Utc);
        Assert.Equal(1, ExpiryDays.DaysToExpiry(expiry, now));
    }

    [Fact]
    public void DaysToExpiry_NegativeNow_ReturnsCorrectDifference()
    {
        // Even when 'now' is in the past, the calendar-day difference is correct.
        var now = new DateTime(2025, 12, 30, 0, 0, 0, DateTimeKind.Utc);
        var expiry = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(3, ExpiryDays.DaysToExpiry(expiry, now));
    }

    [Fact]
    public void DaysToExpiry_MonthBoundary()
    {
        var now = new DateTime(2026, 1, 31, 0, 0, 0, DateTimeKind.Utc);
        var expiry = new DateTime(2026, 2, 28, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(28, ExpiryDays.DaysToExpiry(expiry, now));
    }

    [Fact]
    public void DaysToExpiry_YearBoundary()
    {
        var now = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);
        var expiry = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(1, ExpiryDays.DaysToExpiry(expiry, now));
    }
}
