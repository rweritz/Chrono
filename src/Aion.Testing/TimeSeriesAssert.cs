using System.Globalization;
using System.Numerics;

namespace Aion.Testing;

/// <summary>
/// Provides framework-agnostic assertions for Aion time-series values.
/// </summary>
/// <remarks>Unmet expectations throw <see cref="TimeSeriesAssertionException"/>.
/// Invalid inputs throw argument exceptions.</remarks>
public static class TimeSeriesAssert
{
    /// <summary>
    /// Asserts that two time series have the same metadata and values within the supplied tolerance.
    /// </summary>
    public static void Equal<T>(
        IReadOnlyTimeSeries<T> expected,
        IReadOnlyTimeSeries<T> actual,
        T tolerance)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);

        if (tolerance < T.Zero)
            throw new ArgumentOutOfRangeException(nameof(tolerance), "Tolerance must not be negative.");

        if (expected.Granularity != actual.Granularity)
            Fail($"Time series granularity mismatch. Expected {expected.Granularity}. Actual {actual.Granularity}.");

        if (expected.Count != actual.Count)
            Fail($"Time series count mismatch. Expected {expected.Count}. Actual {actual.Count}.");

        var expectedPoints = expected.GetPoints().ToArray();
        var actualPoints = actual.GetPoints().ToArray();

        for (var i = 0; i < expectedPoints.Length; i++)
        {
            var expectedPoint = expectedPoints[i];
            var actualPoint = actualPoints[i];

            if (expectedPoint.Timestamp != actualPoint.Timestamp)
            {
                Fail(
                    $"Time series timestamp mismatch at index {i}. Expected {FormatTimestamp(expectedPoint.Timestamp)}. Actual {FormatTimestamp(actualPoint.Timestamp)}.");
            }

            var difference = T.Abs(expectedPoint.Value - actualPoint.Value);
            if (difference > tolerance)
            {
                Fail(
                    $"Time series value mismatch at {FormatTimestamp(expectedPoint.Timestamp)}. Expected {FormatValue(expectedPoint.Value)}. Actual {FormatValue(actualPoint.Value)}. Difference {FormatValue(difference)}. Tolerance {FormatValue(tolerance)}.");
            }
        }
    }

    /// <summary>
    /// Asserts that every explicit time-series value is within the inclusive range.
    /// </summary>
    public static void AllValuesInRange<T>(IReadOnlyTimeSeries<T> series, T min, T max)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.AllValuesInRange(Points(series), min, max, FormatTimestamp);
    }

    /// <summary>
    /// Asserts that every explicit time-series value is strictly greater than the supplied threshold.
    /// </summary>
    public static void AllValuesGreaterThan<T>(IReadOnlyTimeSeries<T> series, T threshold)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.AllValuesGreaterThan(Points(series), threshold, FormatTimestamp);
    }

    /// <summary>Asserts that every present value is strictly greater than zero.</summary>
    public static void AllValuesPositive<T>(IReadOnlyTimeSeries<T> series)
        where T : struct, INumber<T> =>
        AllValuesGreaterThan(series, T.Zero);

    /// <summary>Asserts that every present value is finite (neither infinite nor NaN).</summary>
    public static void AllValuesFinite<T>(IReadOnlyTimeSeries<T> series)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.AllValuesFinite(Points(series), FormatTimestamp);
    }

    /// <summary>Asserts that present values never decrease in timestamp order. Gaps are skipped and ties are allowed.</summary>
    public static void IsNondecreasing<T>(IReadOnlyTimeSeries<T> series)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.IsMonotonic(Points(series), ascending: true, FormatTimestamp);
    }

    /// <summary>Asserts that present values never increase in timestamp order. Gaps are skipped and ties are allowed.</summary>
    public static void IsNonincreasing<T>(IReadOnlyTimeSeries<T> series)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.IsMonotonic(Points(series), ascending: false, FormatTimestamp);
    }

    /// <summary>
    /// Asserts that a time series has the expected explicit point count.
    /// </summary>
    public static void HasCount<T>(IReadOnlyTimeSeries<T> series, int expectedCount)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasCount(series.Count, expectedCount);
    }

    /// <summary>Asserts that a time series has no observations.</summary>
    public static void IsEmpty<T>(IReadOnlyTimeSeries<T> series)
        where T : struct, INumber<T> =>
        HasCount(series, 0);

    /// <summary>
    /// Asserts that a time series has the expected granularity.
    /// </summary>
    public static void HasGranularity<T>(IReadOnlyTimeSeries<T> series, Granularity expectedGranularity)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasGranularity(series.Granularity, expectedGranularity);
    }

    /// <summary>Asserts that the earliest present observation is at the expected timestamp. Empty series fail.</summary>
    public static void HasMinDate<T>(IReadOnlyTimeSeries<T> series, DateTimeOffset expectedMinDate)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasEndpoint(series.Count, () => series.MinDate, expectedMinDate, "minimum", FormatTimestamp);
    }

    /// <summary>Asserts that the latest present observation is at the expected timestamp. Empty series fail.</summary>
    public static void HasMaxDate<T>(IReadOnlyTimeSeries<T> series, DateTimeOffset expectedMaxDate)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasEndpoint(series.Count, () => series.MaxDate, expectedMaxDate, "maximum", FormatTimestamp);
    }

    /// <summary>
    /// Asserts that a time series has the expected first and last present observations. Empty series fail.
    /// </summary>
    public static void HasDateRange<T>(
        IReadOnlyTimeSeries<T> series,
        DateTimeOffset expectedMinDate,
        DateTimeOffset expectedMaxDate)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasDateRange(series.Count, () => series.MinDate, () => series.MaxDate,
            expectedMinDate, expectedMaxDate, FormatTimestamp);
    }

    /// <summary>Asserts the bounds and number of change points in a bounded stepwise series.</summary>
    /// <remarks>
    /// Assumes contiguous observations. Counts the first observation and each value change through the
    /// inclusive end; an unchanged last value is not a separate change point. Does not check continuity.
    /// </remarks>
    public static void HasChangePointCount<T>(
        IReadOnlyTimeSeries<T> series, DateTimeOffset startInclusive, DateTimeOffset endInclusive, int expectedCount)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasChangePointCount(series.Count, () => series.MinDate, () => series.MaxDate,
            series.GetValues, startInclusive, endInclusive, expectedCount, FormatTimestamp);
    }

    /// <summary>
    /// Asserts that the sum of present values is within the supplied absolute tolerance. The empty sum is zero.
    /// </summary>
    public static void SumCloseTo<T>(IReadOnlyTimeSeries<T> series, T expectedSum, T tolerance)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.SummaryCloseTo<T, SumAggregator<T>>(series.GetValues, "sum", expectedSum, tolerance, allowEmpty: true);
    }

    /// <summary>Asserts that the minimum present value is within the supplied absolute tolerance. Empty series fail.</summary>
    public static void MinCloseTo<T>(IReadOnlyTimeSeries<T> series, T expectedMin, T tolerance)
        where T : struct, INumber<T>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.SummaryCloseTo<T, MinAggregator<T>>(series.GetValues, "minimum", expectedMin, tolerance);
    }

    /// <summary>Asserts that the maximum present value is within the supplied absolute tolerance. Empty series fail.</summary>
    public static void MaxCloseTo<T>(IReadOnlyTimeSeries<T> series, T expectedMax, T tolerance)
        where T : struct, INumber<T>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.SummaryCloseTo<T, MaxAggregator<T>>(series.GetValues, "maximum", expectedMax, tolerance);
    }

    /// <summary>Asserts that the mean of present values is within the supplied absolute tolerance. Empty series fail.</summary>
    /// <remarks>Aion accumulates and divides in <typeparamref name="T"/>; integer division truncates toward zero.</remarks>
    public static void MeanCloseTo<T>(IReadOnlyTimeSeries<T> series, T expectedMean, T tolerance)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.SummaryCloseTo<T, AverageAggregator<T>>(series.GetValues, "mean", expectedMean, tolerance);
    }

    /// <summary>
    /// Asserts that every adjacent time-series point is separated by exactly one grid interval.
    /// </summary>
    public static void HasNoGaps<T>(IReadOnlyTimeSeries<T> series)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);

        using var points = series.GetPoints().GetEnumerator();
        if (!points.MoveNext())
            return;

        var previous = points.Current.Timestamp;
        while (points.MoveNext())
        {
            var expectedNext = AddPeriod(previous, series.Granularity);
            var actualNext = points.Current.Timestamp;

            if (actualNext != expectedNext)
            {
                Fail(
                    $"Time series gap detected. Expected next timestamp {FormatTimestamp(expectedNext)} after {FormatTimestamp(previous)}. Actual {FormatTimestamp(actualNext)}.");
            }

            previous = actualNext;
        }
    }

    /// <summary>
    /// Asserts that a time series has a value at the timestamp within the finite, nonnegative absolute tolerance.
    /// </summary>
    public static void ValueAtCloseTo<T>(
        IReadOnlyTimeSeries<T> series,
        DateTimeOffset timestamp,
        T expectedValue,
        T tolerance)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.ValueAt<DateTimeOffset, T>(series.TryGetValue, timestamp, expectedValue, tolerance, FormatTimestamp);
    }

    /// <summary>Asserts that an observation is present at the timestamp and has the exact expected value.</summary>
    public static void ValueAt<T>(IReadOnlyTimeSeries<T> series, DateTimeOffset timestamp, T expectedValue)
        where T : struct, INumber<T> =>
        ValueAtCloseTo(series, timestamp, expectedValue, T.Zero);

    /// <summary>Asserts that no observation is present at the timestamp. A stored zero is present.</summary>
    public static void HasNoValueAt<T>(IReadOnlyTimeSeries<T> series, DateTimeOffset timestamp)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasNoValueAt<DateTimeOffset, T>(series.TryGetValue, timestamp, FormatTimestamp);
    }

    private static IEnumerable<(DateTimeOffset Timestamp, T Value)> Points<T>(IReadOnlyTimeSeries<T> series)
        where T : struct, INumber<T>
    {
        foreach (var point in series.GetPoints())
            yield return (point.Timestamp, point.Value);
    }

    private static string FormatTimestamp(DateTimeOffset timestamp) => timestamp.ToString("O", CultureInfo.InvariantCulture);

    private static string FormatValue<T>(T value)
        where T : struct, INumber<T> =>
        value.ToString(null, CultureInfo.InvariantCulture);

    private static DateTimeOffset AddPeriod(DateTimeOffset timestamp, Granularity granularity) =>
        granularity switch
        {
            Granularity.FiveMinutes => timestamp.AddMinutes(5),
            Granularity.QuaterHour => timestamp.AddMinutes(15),
            Granularity.HalfHour => timestamp.AddMinutes(30),
            Granularity.Hour => timestamp.AddHours(1),
            Granularity.HalfDay => timestamp.AddHours(12),
            Granularity.Day => timestamp.AddDays(1),
            Granularity.Week => timestamp.AddDays(7),
            Granularity.Month => timestamp.AddMonths(1),
            Granularity.QuaterYear => timestamp.AddMonths(3),
            Granularity.HalfYear => timestamp.AddMonths(6),
            Granularity.Year => timestamp.AddYears(1),
            _ => throw new NotSupportedException($"Granularity {granularity} does not support gap checks.")
        };

    private static void Fail(string message) => throw new TimeSeriesAssertionException(message);
}
