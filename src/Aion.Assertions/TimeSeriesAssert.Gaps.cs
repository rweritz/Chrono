using System.Globalization;
using System.Numerics;

namespace Aion.Assertions;

public static partial class TimeSeriesAssert
{
    /// <summary>
    /// Asserts internal continuity: no expected slot is missing from the first through the last present observation.
    /// </summary>
    /// <remarks>
    /// Leading and trailing omissions are not detected; use <see cref="IsCompleteBetween{T}"/> for a required window.
    /// Empty and single-observation series pass. A stored zero is present. Through the hour, slots advance on elapsed
    /// UTC time; from half-days onward they follow the series calendar, including clock changes, months and leap years.
    /// </remarks>
    /// <exception cref="NotSupportedException">The series is irregular, or its local calendar rules are unavailable.</exception>
    public static void HasNoGaps<T>(IReadOnlyTimeSeries<T> series)
        where T : struct, INumber<T> =>
        GapContract.HasNoGaps(Subject(series));

    /// <summary>Asserts that at least one expected slot is missing between the first and last present observations.</summary>
    /// <exception cref="NotSupportedException">The series is irregular, or its local calendar rules are unavailable.</exception>
    public static void HasGaps<T>(IReadOnlyTimeSeries<T> series)
        where T : struct, INumber<T> =>
        GapContract.HasGaps(Subject(series));

    /// <summary>
    /// Asserts the number of gaps between the first and last present observations. A gap is a maximal run of
    /// consecutive missing expected slots.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedCount"/> is negative.</exception>
    /// <exception cref="NotSupportedException">The series is irregular, or its local calendar rules are unavailable.</exception>
    public static void HasGapCount<T>(IReadOnlyTimeSeries<T> series, int expectedCount)
        where T : struct, INumber<T>
    {
        var subject = Subject(series);
        GapContract.HasGapCount(subject, expectedCount);
    }

    /// <summary>
    /// Asserts the number of gaps over an explicit, strictly increasing grid of expected timestamps.
    /// Observations that are not on the grid do not fill a missing expected timestamp.
    /// </summary>
    /// <exception cref="ArgumentException">The grid is empty, unordered, contains duplicates, or is off a regular series grid.</exception>
    public static void HasGapCount<T>(IReadOnlyTimeSeries<T> series, IEnumerable<DateTimeOffset> expectedTimestamps, int expectedCount)
        where T : struct, INumber<T>
    {
        var subject = Subject(series);
        ArgumentNullException.ThrowIfNull(expectedTimestamps);
        GapContract.HasGapCount(subject, Ticks(expectedTimestamps), expectedCount);
    }

    /// <summary>Asserts the number of missing expected slots between the first and last present observations.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedCount"/> is negative.</exception>
    /// <exception cref="NotSupportedException">The series is irregular, or its local calendar rules are unavailable.</exception>
    public static void HasMissingObservationCount<T>(IReadOnlyTimeSeries<T> series, int expectedCount)
        where T : struct, INumber<T>
    {
        var subject = Subject(series);
        GapContract.HasMissingObservationCount(subject, expectedCount);
    }

    /// <summary>Asserts the number of missing timestamps in an explicit, strictly increasing expected grid.</summary>
    /// <exception cref="ArgumentException">The grid is empty, unordered, contains duplicates, or is off a regular series grid.</exception>
    public static void HasMissingObservationCount<T>(
        IReadOnlyTimeSeries<T> series, IEnumerable<DateTimeOffset> expectedTimestamps, int expectedCount)
        where T : struct, INumber<T>
    {
        var subject = Subject(series);
        ArgumentNullException.ThrowIfNull(expectedTimestamps);
        GapContract.HasMissingObservationCount(subject, Ticks(expectedTimestamps), expectedCount);
    }

    /// <summary>Asserts that every expected slot in the aligned, nonempty half-open window is missing.</summary>
    /// <exception cref="ArgumentException">The window is empty, inverted or not aligned to the series grid.</exception>
    /// <exception cref="NotSupportedException">The series is irregular, or its local calendar rules are unavailable.</exception>
    public static void HasGapBetween<T>(IReadOnlyTimeSeries<T> series, DateTimeOffset startInclusive, DateTimeOffset endExclusive)
        where T : struct, INumber<T> =>
        GapContract.HasGapBetween(Subject(series), startInclusive.UtcTicks, endExclusive.UtcTicks);

    /// <summary>
    /// Asserts that every expected slot in the aligned, nonempty half-open window is present, including the
    /// leading and trailing slots. Observations outside the window are ignored.
    /// </summary>
    /// <remarks>An inclusive bounded series from <c>a</c> through <c>b</c> is complete over [<c>a</c>, next slot after <c>b</c>).</remarks>
    /// <exception cref="ArgumentException">The window is empty, inverted or not aligned to the series grid.</exception>
    /// <exception cref="NotSupportedException">The series is irregular, or its local calendar rules are unavailable.</exception>
    public static void IsCompleteBetween<T>(IReadOnlyTimeSeries<T> series, DateTimeOffset startInclusive, DateTimeOffset endExclusive)
        where T : struct, INumber<T> =>
        GapContract.IsCompleteBetween(Subject(series), startInclusive.UtcTicks, endExclusive.UtcTicks);

    /// <summary>
    /// Asserts that every timestamp of an explicit, strictly increasing expected grid is present.
    /// Use this for irregular series; additional observations are ignored.
    /// </summary>
    /// <exception cref="ArgumentException">The grid is empty, unordered, contains duplicates, or is off a regular series grid.</exception>
    public static void IsComplete<T>(IReadOnlyTimeSeries<T> series, IEnumerable<DateTimeOffset> expectedTimestamps)
        where T : struct, INumber<T>
    {
        var subject = Subject(series);
        ArgumentNullException.ThrowIfNull(expectedTimestamps);
        GapContract.IsComplete(subject, Ticks(expectedTimestamps));
    }

    /// <summary>
    /// Asserts that both series have the same missing slots in the aligned, nonempty half-open window. Values are ignored.
    /// </summary>
    /// <remarks>Both series must share the granularity and, from half-days onward, the calendar rules.</remarks>
    /// <exception cref="ArgumentException">The window is empty, inverted or not aligned to the series grid.</exception>
    /// <exception cref="NotSupportedException">A series is irregular, or its local calendar rules are unavailable.</exception>
    public static void HasSameGapsAs<T>(
        IReadOnlyTimeSeries<T> expected, IReadOnlyTimeSeries<T> actual, DateTimeOffset startInclusive, DateTimeOffset endExclusive)
        where T : struct, INumber<T> =>
        GapContract.HasSameGapsAs(Subject(expected), Subject(actual), startInclusive.UtcTicks, endExclusive.UtcTicks);

    /// <summary>
    /// Asserts that both series have the same missing timestamps in an explicit, strictly increasing grid. Values are ignored.
    /// </summary>
    /// <exception cref="ArgumentException">The grid is empty, unordered, contains duplicates, or is off a regular series grid.</exception>
    public static void HasSameGapsAs<T>(
        IReadOnlyTimeSeries<T> expected, IReadOnlyTimeSeries<T> actual, IEnumerable<DateTimeOffset> expectedTimestamps)
        where T : struct, INumber<T>
    {
        var left = Subject(expected);
        var right = Subject(actual);
        ArgumentNullException.ThrowIfNull(expectedTimestamps);
        GapContract.HasSameGapsAs(left, right, Ticks(expectedTimestamps));
    }

    private static IEnumerable<long> Ticks(IEnumerable<DateTimeOffset> timestamps) =>
        timestamps.Select(timestamp => timestamp.UtcTicks);

    private static GapSubject Subject<T>(IReadOnlyTimeSeries<T> series, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(series))] string? name = null)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series, name);
        var calendar = CalendarOf(series, out var rulesAvailable);
        return new(
            SlotGeometry.For(series.Granularity, calendar, series.CalendarId, rulesAvailable),
            () => series.Count,
            () => series.MinDate.UtcTicks,
            () => series.MaxDate.UtcTicks,
            () => series.GetUtcPoints().Select(point => point.Timestamp.UtcTicks),
            ticks => FormatTicks(ticks, calendar));
    }

    private static SeriesCalendar? CalendarOf<T>(IReadOnlyTimeSeries<T> series, out bool rulesAvailable)
        where T : struct, INumber<T>
    {
        rulesAvailable = true;
        if (MetadataViews.Unwrap(series) is TimeSeries<T> concrete)
            return concrete.Calendar;
        if (series.TimeZone is { } zone)
            return SeriesCalendar.Normalize(new NativeCalendar(zone));
        rulesAvailable = series.CalendarId == "UTC";
        return null;
    }

    // Local offsets keep both instants of a repeated hour distinct.
    private static string FormatTicks(long ticks, SeriesCalendar? calendar)
    {
        var utc = new DateTimeOffset(ticks, TimeSpan.Zero);
        try
        {
            return (calendar?.Project(utc) ?? utc).ToString("O", CultureInfo.InvariantCulture);
        }
        catch (ArgumentException)
        {
            return FormatTimestamp(utc);
        }
    }
}
