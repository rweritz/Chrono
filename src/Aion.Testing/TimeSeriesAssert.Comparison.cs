using System.Numerics;

namespace Aion.Testing;

public static partial class TimeSeriesAssert
{
    /// <summary>Asserts that two series have the same granularity and the exact same observations.</summary>
    /// <remarks>
    /// Observations are aligned by UTC instant, so presentation offsets, storage profiles and calendar
    /// metadata are ignored (use <see cref="CalendarEqual{T}"/> for calendar identity). A missing,
    /// unexpected or differing instant counts once. The failure reports the total and the first ten
    /// differences. Identical values, including equal infinities and signed zeros, match; NaN never matches.
    /// </remarks>
    public static void Equal<T>(IReadOnlyTimeSeries<T> expected, IReadOnlyTimeSeries<T> actual)
        where T : struct, INumber<T> =>
        Equal(expected, actual, ValueTolerance<T>.Exact);

    /// <summary>Asserts that two series have the same granularity, instants and values within an absolute tolerance.</summary>
    /// <param name="expected">The reference series.</param>
    /// <param name="actual">The series under test.</param>
    /// <param name="tolerance">The finite, nonnegative maximum absolute difference. Zero requires exact equality.</param>
    /// <remarks>See <see cref="Equal{T}(IReadOnlyTimeSeries{T}, IReadOnlyTimeSeries{T})"/> for alignment and diagnostics.</remarks>
    public static void Equal<T>(IReadOnlyTimeSeries<T> expected, IReadOnlyTimeSeries<T> actual, T tolerance)
        where T : struct, INumber<T> =>
        Equal(expected, actual, ValueTolerance<T>.Create(tolerance, absoluteName: nameof(tolerance)));

    /// <summary>
    /// Asserts that two series have the same granularity and instants and that each finite value satisfies
    /// |actual - expected| &lt;= max(<paramref name="absoluteTolerance"/>, <paramref name="relativeTolerance"/> × |expected|).
    /// </summary>
    /// <param name="expected">The reference series.</param>
    /// <param name="actual">The series under test.</param>
    /// <param name="absoluteTolerance">The finite, nonnegative absolute bound. It is the only bound when the expected value is zero.</param>
    /// <param name="relativeTolerance">The finite, nonnegative fraction of the expected magnitude, such as 0.01 for 1%.
    /// Fractions apply to integer series too.</param>
    /// <remarks>
    /// Integer and decimal values are compared exactly, using the shortest decimal form of
    /// <paramref name="relativeTolerance"/>, without overflow. Floating-point values are compared in their
    /// own type. Nonfinite values match only when identical; NaN never matches.
    /// </remarks>
    public static void Equal<T>(
        IReadOnlyTimeSeries<T> expected, IReadOnlyTimeSeries<T> actual, T absoluteTolerance, double relativeTolerance)
        where T : struct, INumber<T> =>
        Equal(expected, actual, ValueTolerance<T>.Create(absoluteTolerance, relativeTolerance));

    private static void Equal<T>(IReadOnlyTimeSeries<T> expected, IReadOnlyTimeSeries<T> actual, ValueTolerance<T> tolerance)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        SeriesComparison.Equal(expected.Granularity, actual.Granularity, Points(expected), Points(actual), tolerance,
            timestamp => FormatObservation(expected, timestamp), timestamp => FormatObservation(actual, timestamp));
    }

    /// <summary>Asserts that two series have observations at the same instants, ignoring values and granularity.</summary>
    /// <remarks>Instants are compared in UTC; presentation offsets are ignored. The failure lists missing
    /// and unexpected instants separately, bounded to the first ten.</remarks>
    public static void TimestampsEqual<T>(IReadOnlyTimeSeries<T> expected, IReadOnlyTimeSeries<T> actual)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        SeriesComparison.TimestampsEqual(Points(expected), Points(actual),
            timestamp => FormatObservation(expected, timestamp), timestamp => FormatObservation(actual, timestamp));
    }

    /// <summary>Asserts that the ordered present values are exactly equal, ignoring timestamps and granularity.</summary>
    /// <remarks>Values are paired by position. Extra or missing trailing values are reported by index.</remarks>
    public static void ValuesEqual<T>(IReadOnlyTimeSeries<T> expected, IReadOnlyTimeSeries<T> actual)
        where T : struct, INumber<T> =>
        ValuesEqual(expected, actual, ValueTolerance<T>.Exact);

    /// <summary>Asserts that the ordered present values are equal within a finite, nonnegative absolute tolerance,
    /// ignoring timestamps and granularity.</summary>
    public static void ValuesEqual<T>(IReadOnlyTimeSeries<T> expected, IReadOnlyTimeSeries<T> actual, T tolerance)
        where T : struct, INumber<T> =>
        ValuesEqual(expected, actual, ValueTolerance<T>.Create(tolerance, absoluteName: nameof(tolerance)));

    /// <summary>Asserts that the ordered present values satisfy the combined tolerance rule of
    /// <see cref="Equal{T}(IReadOnlyTimeSeries{T}, IReadOnlyTimeSeries{T}, T, double)"/>, ignoring timestamps and granularity.</summary>
    public static void ValuesEqual<T>(
        IReadOnlyTimeSeries<T> expected, IReadOnlyTimeSeries<T> actual, T absoluteTolerance, double relativeTolerance)
        where T : struct, INumber<T> =>
        ValuesEqual(expected, actual, ValueTolerance<T>.Create(absoluteTolerance, relativeTolerance));

    /// <summary>Asserts that two series retain the same calendar: zone ID, rule version and
    /// <see cref="TimeZoneInfo"/> rule availability. Observations are not read.</summary>
    /// <remarks>The canonical UTC calendar has the identifier UTC and no rule version.</remarks>
    public static void CalendarEqual<T>(IReadOnlyTimeSeries<T> expected, IReadOnlyTimeSeries<T> actual)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        SeriesComparison.CalendarEqual(Calendar(expected), Calendar(actual));
    }

    private static void ValuesEqual<T>(IReadOnlyTimeSeries<T> expected, IReadOnlyTimeSeries<T> actual, ValueTolerance<T> tolerance)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        SeriesComparison.ValuesEqual(expected.GetValues(), actual.GetValues(), tolerance);
    }

    private static SeriesComparison.CalendarIdentity Calendar<T>(IReadOnlyTimeSeries<T> series)
        where T : struct, INumber<T> =>
        new(series.CalendarId, series.CalendarVersion, series.TimeZone is not null, nameof(TimeZoneInfo));
}
