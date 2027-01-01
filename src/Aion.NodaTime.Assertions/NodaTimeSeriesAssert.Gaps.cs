using System.Numerics;
using System.Runtime.CompilerServices;
using Aion.Assertions;
using NodaTime;

namespace Aion.NodaTime.Assertions;

public static partial class NodaTimeSeriesAssert
{
    /// <summary>
    /// Asserts internal continuity: no expected slot is missing from the first through the last present observation.
    /// </summary>
    /// <remarks>
    /// Leading and trailing omissions are not detected; use <see cref="IsCompleteBetween{T}"/> for a required window.
    /// Empty and single-observation series pass. A stored zero is present. Through the hour, slots advance on elapsed
    /// UTC time; from half-days onward they follow the series zone, including clock changes, months and leap years.
    /// </remarks>
    /// <exception cref="NotSupportedException">The series is irregular, or its local calendar rules are unavailable.</exception>
    public static void HasNoGaps<T>(IReadOnlyNodaTimeSeries<T> series)
        where T : struct, INumber<T> =>
        GapContract.HasNoGaps(Subject(series));

    /// <summary>Asserts that at least one expected slot is missing between the first and last present observations.</summary>
    /// <exception cref="NotSupportedException">The series is irregular, or its local calendar rules are unavailable.</exception>
    public static void HasGaps<T>(IReadOnlyNodaTimeSeries<T> series)
        where T : struct, INumber<T> =>
        GapContract.HasGaps(Subject(series));

    /// <summary>
    /// Asserts the number of gaps between the first and last present observations. A gap is a maximal run of
    /// consecutive missing expected slots.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedCount"/> is negative.</exception>
    /// <exception cref="NotSupportedException">The series is irregular, or its local calendar rules are unavailable.</exception>
    public static void HasGapCount<T>(IReadOnlyNodaTimeSeries<T> series, int expectedCount)
        where T : struct, INumber<T> =>
        GapContract.HasGapCount(Subject(series), expectedCount);

    /// <summary>
    /// Asserts the number of gaps over an explicit, strictly increasing grid of expected instants.
    /// Observations that are not on the grid do not fill a missing expected instant.
    /// </summary>
    /// <exception cref="ArgumentException">The grid is empty, unordered, contains duplicates or sub-tick instants,
    /// or is off a regular series grid.</exception>
    public static void HasGapCount<T>(IReadOnlyNodaTimeSeries<T> series, IEnumerable<Instant> expectedTimestamps, int expectedCount)
        where T : struct, INumber<T>
    {
        var subject = Subject(series);
        GapContract.HasGapCount(subject, Ticks(expectedTimestamps), expectedCount);
    }

    /// <summary>Asserts the number of missing expected slots between the first and last present observations.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedCount"/> is negative.</exception>
    /// <exception cref="NotSupportedException">The series is irregular, or its local calendar rules are unavailable.</exception>
    public static void HasMissingObservationCount<T>(IReadOnlyNodaTimeSeries<T> series, int expectedCount)
        where T : struct, INumber<T> =>
        GapContract.HasMissingObservationCount(Subject(series), expectedCount);

    /// <summary>Asserts the number of missing instants in an explicit, strictly increasing expected grid.</summary>
    /// <exception cref="ArgumentException">The grid is empty, unordered, contains duplicates or sub-tick instants,
    /// or is off a regular series grid.</exception>
    public static void HasMissingObservationCount<T>(
        IReadOnlyNodaTimeSeries<T> series, IEnumerable<Instant> expectedTimestamps, int expectedCount)
        where T : struct, INumber<T>
    {
        var subject = Subject(series);
        GapContract.HasMissingObservationCount(subject, Ticks(expectedTimestamps), expectedCount);
    }

    /// <summary>Asserts that every expected slot in the aligned, nonempty half-open window is missing.</summary>
    /// <exception cref="ArgumentException">The window is empty, inverted, sub-tick or not aligned to the series grid.</exception>
    /// <exception cref="NotSupportedException">The series is irregular, or its local calendar rules are unavailable.</exception>
    public static void HasGapBetween<T>(IReadOnlyNodaTimeSeries<T> series, Instant startInclusive, Instant endExclusive)
        where T : struct, INumber<T> =>
        GapContract.HasGapBetween(Subject(series), Ticks(startInclusive), Ticks(endExclusive));

    /// <summary>
    /// Asserts that every expected slot in the aligned, nonempty half-open window is present, including the
    /// leading and trailing slots. Observations outside the window are ignored.
    /// </summary>
    /// <remarks>An inclusive bounded series from <c>a</c> through <c>b</c> is complete over [<c>a</c>, next slot after <c>b</c>).</remarks>
    /// <exception cref="ArgumentException">The window is empty, inverted, sub-tick or not aligned to the series grid.</exception>
    /// <exception cref="NotSupportedException">The series is irregular, or its local calendar rules are unavailable.</exception>
    public static void IsCompleteBetween<T>(IReadOnlyNodaTimeSeries<T> series, Instant startInclusive, Instant endExclusive)
        where T : struct, INumber<T> =>
        GapContract.IsCompleteBetween(Subject(series), Ticks(startInclusive), Ticks(endExclusive));

    /// <summary>
    /// Asserts that every instant of an explicit, strictly increasing expected grid is present.
    /// Use this for irregular series; additional observations are ignored.
    /// </summary>
    /// <exception cref="ArgumentException">The grid is empty, unordered, contains duplicates or sub-tick instants,
    /// or is off a regular series grid.</exception>
    public static void IsComplete<T>(IReadOnlyNodaTimeSeries<T> series, IEnumerable<Instant> expectedTimestamps)
        where T : struct, INumber<T>
    {
        var subject = Subject(series);
        GapContract.IsComplete(subject, Ticks(expectedTimestamps));
    }

    /// <summary>
    /// Asserts that both series have the same missing slots in the aligned, nonempty half-open window. Values are ignored.
    /// </summary>
    /// <remarks>Both series must share the granularity and, from half-days onward, the zone rules.</remarks>
    /// <exception cref="ArgumentException">The window is empty, inverted, sub-tick or not aligned to the series grid.</exception>
    /// <exception cref="NotSupportedException">A series is irregular, or its local calendar rules are unavailable.</exception>
    public static void HasSameGapsAs<T>(
        IReadOnlyNodaTimeSeries<T> expected, IReadOnlyNodaTimeSeries<T> actual, Instant startInclusive, Instant endExclusive)
        where T : struct, INumber<T> =>
        GapContract.HasSameGapsAs(Subject(expected), Subject(actual), Ticks(startInclusive), Ticks(endExclusive));

    /// <summary>
    /// Asserts that both series have the same missing instants in an explicit, strictly increasing grid. Values are ignored.
    /// </summary>
    /// <exception cref="ArgumentException">The grid is empty, unordered, contains duplicates or sub-tick instants,
    /// or is off a regular series grid.</exception>
    public static void HasSameGapsAs<T>(
        IReadOnlyNodaTimeSeries<T> expected, IReadOnlyNodaTimeSeries<T> actual, IEnumerable<Instant> expectedTimestamps)
        where T : struct, INumber<T>
    {
        var left = Subject(expected);
        var right = Subject(actual);
        GapContract.HasSameGapsAs(left, right, Ticks(expectedTimestamps));
    }

    private static long Ticks(Instant instant, [CallerArgumentExpression(nameof(instant))] string? name = null)
    {
        try
        {
            return InstantConversion.ToUtcTicks(instant);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new ArgumentOutOfRangeException(name, exception.Message);
        }
    }

    private static IEnumerable<long> Ticks(IEnumerable<Instant> instants)
    {
        ArgumentNullException.ThrowIfNull(instants, "expectedTimestamps");
        return instants.Select(instant => Ticks(instant, "expectedTimestamps"));
    }

    private static GapSubject Subject<T>(IReadOnlyNodaTimeSeries<T> series, [CallerArgumentExpression(nameof(series))] string? name = null)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series, name);
        var calendar = CalendarOf(series, out var rulesAvailable);
        return new(
            SlotGeometry.For(series.Granularity, calendar, series.CalendarId, rulesAvailable),
            () => series.Count,
            () => InstantConversion.ToUtcTicks(series.MinDate),
            () => InstantConversion.ToUtcTicks(series.MaxDate),
            () => series.GetUtcPoints().Select(point => InstantConversion.ToUtcTicks(point.Timestamp)),
            ticks => FormatTimestamp(InstantConversion.FromUtcTicks(ticks)));
    }

    private static SeriesCalendar? CalendarOf<T>(IReadOnlyNodaTimeSeries<T> series, out bool rulesAvailable)
        where T : struct, INumber<T>
    {
        rulesAvailable = true;
        if (MetadataViews.Unwrap(series) is NodaTimeSeries<T> concrete)
            return concrete.Source.Calendar;
        if (series.TimeZone is { } zone)
            return SeriesCalendar.Normalize(NodaCalendar.For(zone));
        rulesAvailable = series.CalendarId == "UTC";
        return null;
    }
}
