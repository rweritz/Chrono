namespace Aion;

/// <summary>UTC granularity operations shared by storage implementations and their consumers.</summary>
public static class GranularityGrid
{
    /// <summary>Checks alignment to the UTC grid. NonStandard accepts every timestamp.</summary>
    public static bool IsAligned(DateTimeOffset timestamp, Granularity granularity) =>
        PeriodGeometry.IsAligned(timestamp, granularity);

    /// <summary>Returns the UTC start of the standard granularity containing the timestamp.</summary>
    public static DateTimeOffset FloorToBucket(DateTimeOffset timestamp, Granularity granularity) =>
        PeriodGeometry.FloorToBucket(timestamp, granularity);

    /// <summary>Returns the greatest canonical UTC slot start at or before the timestamp, with zero offset.
    /// This operation ignores local calendar rules.</summary>
    /// <exception cref="NotSupportedException">The granularity has no canonical grid, including NonStandard.</exception>
    public static DateTimeOffset FloorTo(this DateTimeOffset timestamp, Granularity granularity) =>
        PeriodGeometry.FloorToBucket(timestamp, granularity);

    /// <summary>Advances by a number of intervals on a standard granularity grid.</summary>
    public static DateTimeOffset AddIntervals(DateTimeOffset timestamp, Granularity granularity, long count = 1) =>
        PeriodGeometry.AddPeriods(timestamp, granularity, count);
}
