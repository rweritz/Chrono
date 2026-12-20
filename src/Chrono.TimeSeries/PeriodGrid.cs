namespace Chrono.TimeSeries;

/// <summary>UTC period operations shared by storage implementations and their consumers.</summary>
public static class PeriodGrid
{
    /// <summary>Checks alignment to the UTC grid. NonStandard accepts every timestamp.</summary>
    public static bool IsAligned(DateTimeOffset timestamp, Period period) =>
        PeriodGeometry.IsAligned(timestamp, period);

    /// <summary>Returns the UTC start of the standard period containing the timestamp.</summary>
    public static DateTimeOffset FloorToBucket(DateTimeOffset timestamp, Period period) =>
        PeriodGeometry.FloorToBucket(timestamp, period);

    /// <summary>Advances by a number of intervals on a standard period grid.</summary>
    public static DateTimeOffset AddPeriods(DateTimeOffset timestamp, Period period, long count = 1) =>
        PeriodGeometry.AddPeriods(timestamp, period, count);
}
