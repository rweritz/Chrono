namespace Aion;

/// <summary>UTC period operations shared by storage implementations and their consumers.</summary>
public static class PeriodGrid
{
    /// <summary>Checks alignment to the UTC grid. NonStandard accepts every timestamp.</summary>
    public static bool IsAligned(DateTimeOffset timestamp, Granularity period) =>
        PeriodGeometry.IsAligned(timestamp, period);

    /// <summary>Returns the UTC start of the standard period containing the timestamp.</summary>
    public static DateTimeOffset FloorToBucket(DateTimeOffset timestamp, Granularity period) =>
        PeriodGeometry.FloorToBucket(timestamp, period);

    /// <summary>Returns the greatest canonical UTC slot start at or before the timestamp, with zero offset.
    /// This operation ignores local calendar rules.</summary>
    /// <exception cref="NotSupportedException">The period has no canonical grid, including NonStandard.</exception>
    public static DateTimeOffset FloorTo(this DateTimeOffset timestamp, Granularity period) =>
        PeriodGeometry.FloorToBucket(timestamp, period);

    /// <summary>Advances by a number of intervals on a standard period grid.</summary>
    public static DateTimeOffset AddPeriods(DateTimeOffset timestamp, Granularity period, long count = 1) =>
        PeriodGeometry.AddPeriods(timestamp, period, count);
}
