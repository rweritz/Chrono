using System.Numerics;
using Aion.Assertions;
using NodaTime;
using NodaTime.Text;

namespace Aion.NodaTime.Assertions;

/// <summary>Provides framework-independent assertions for Aion series with NodaTime timestamps.</summary>
/// <remarks>Unmet expectations throw <see cref="TimeSeriesAssertionException"/>.
/// Invalid inputs throw argument exceptions.</remarks>
public static partial class NodaTimeSeriesAssert
{
    /// <summary>Asserts that a time series has the expected number of present observations.</summary>
    public static void HasCount<T>(IReadOnlyNodaTimeSeries<T> series, int expectedCount)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasCount(series.Count, expectedCount);
    }

    /// <summary>Asserts that a time series has no observations.</summary>
    public static void IsEmpty<T>(IReadOnlyNodaTimeSeries<T> series)
        where T : struct, INumber<T> =>
        HasCount(series, 0);

    /// <summary>Asserts that a time series has the expected granularity.</summary>
    public static void HasGranularity<T>(IReadOnlyNodaTimeSeries<T> series, Granularity expectedGranularity)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasGranularity(series.Granularity, expectedGranularity);
    }

    /// <summary>Asserts that the earliest present observation is at the expected instant. Empty series fail.</summary>
    public static void HasMinDate<T>(IReadOnlyNodaTimeSeries<T> series, Instant expectedMinDate)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasEndpoint(series.Count, () => series.MinDate, expectedMinDate, "minimum", FormatTimestamp);
    }

    /// <summary>Asserts that the latest present observation is at the expected instant. Empty series fail.</summary>
    public static void HasMaxDate<T>(IReadOnlyNodaTimeSeries<T> series, Instant expectedMaxDate)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasEndpoint(series.Count, () => series.MaxDate, expectedMaxDate, "maximum", FormatTimestamp);
    }

    /// <summary>Asserts that a time series has the expected first and last present observations. Empty series fail.</summary>
    public static void HasDateRange<T>(IReadOnlyNodaTimeSeries<T> series, Instant expectedMinDate, Instant expectedMaxDate)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasDateRange(series.Count, () => series.MinDate, () => series.MaxDate,
            expectedMinDate, expectedMaxDate, FormatTimestamp);
    }

    /// <summary>Asserts that an observation is present at the instant and has the exact expected value.</summary>
    public static void ValueAt<T>(IReadOnlyNodaTimeSeries<T> series, Instant timestamp, T expectedValue)
        where T : struct, INumber<T> =>
        ValueAtCloseTo(series, timestamp, expectedValue, T.Zero);

    /// <summary>Asserts that no observation is present at the instant. A stored zero is present.</summary>
    public static void HasNoValueAt<T>(IReadOnlyNodaTimeSeries<T> series, Instant timestamp)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasNoValueAt<Instant, T>(series.TryGetValue, timestamp, FormatTimestamp);
    }

    /// <summary>Asserts that a time series has a value at the instant within the finite, nonnegative absolute tolerance.</summary>
    public static void ValueAtCloseTo<T>(IReadOnlyNodaTimeSeries<T> series, Instant timestamp, T expectedValue, T tolerance)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.ValueAt<Instant, T>(series.TryGetValue, timestamp, expectedValue, tolerance, FormatTimestamp);
    }

    /// <summary>Asserts that every present value is within the inclusive range.</summary>
    public static void AllValuesInRange<T>(IReadOnlyNodaTimeSeries<T> series, T min, T max)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.AllValuesInRange(Points(series), min, max, FormatTimestamp);
    }

    /// <summary>Asserts that every present value is strictly greater than the supplied threshold.</summary>
    public static void AllValuesGreaterThan<T>(IReadOnlyNodaTimeSeries<T> series, T threshold)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.AllValuesGreaterThan(Points(series), threshold, FormatTimestamp);
    }

    /// <summary>Asserts that every present value is strictly greater than zero.</summary>
    public static void AllValuesPositive<T>(IReadOnlyNodaTimeSeries<T> series)
        where T : struct, INumber<T> =>
        AllValuesGreaterThan(series, T.Zero);

    /// <summary>Asserts that every present value is finite (neither infinite nor NaN).</summary>
    public static void AllValuesFinite<T>(IReadOnlyNodaTimeSeries<T> series)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.AllValuesFinite(Points(series), FormatTimestamp);
    }

    /// <summary>Asserts that present values never decrease in instant order. Gaps are skipped and ties are allowed.</summary>
    public static void IsNondecreasing<T>(IReadOnlyNodaTimeSeries<T> series)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.IsMonotonic(Points(series), ascending: true, FormatTimestamp);
    }

    /// <summary>Asserts that present values never increase in instant order. Gaps are skipped and ties are allowed.</summary>
    public static void IsNonincreasing<T>(IReadOnlyNodaTimeSeries<T> series)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.IsMonotonic(Points(series), ascending: false, FormatTimestamp);
    }

    /// <summary>Asserts that the sum of present values is within the supplied absolute tolerance. The empty sum is zero.</summary>
    public static void SumCloseTo<T>(IReadOnlyNodaTimeSeries<T> series, T expectedSum, T tolerance)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.SummaryCloseTo<T, SumAggregator<T>>(series.GetValues, "sum", expectedSum, tolerance, allowEmpty: true);
    }

    /// <summary>Asserts that the minimum present value is within the supplied absolute tolerance. Empty series fail.</summary>
    public static void MinCloseTo<T>(IReadOnlyNodaTimeSeries<T> series, T expectedMin, T tolerance)
        where T : struct, INumber<T>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.SummaryCloseTo<T, MinAggregator<T>>(series.GetValues, "minimum", expectedMin, tolerance);
    }

    /// <summary>Asserts that the maximum present value is within the supplied absolute tolerance. Empty series fail.</summary>
    public static void MaxCloseTo<T>(IReadOnlyNodaTimeSeries<T> series, T expectedMax, T tolerance)
        where T : struct, INumber<T>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.SummaryCloseTo<T, MaxAggregator<T>>(series.GetValues, "maximum", expectedMax, tolerance);
    }

    /// <summary>Asserts that the mean of present values is within the supplied absolute tolerance. Empty series fail.</summary>
    /// <remarks>Aion accumulates and divides in <typeparamref name="T"/>; integer division truncates toward zero.</remarks>
    public static void MeanCloseTo<T>(IReadOnlyNodaTimeSeries<T> series, T expectedMean, T tolerance)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.SummaryCloseTo<T, AverageAggregator<T>>(series.GetValues, "mean", expectedMean, tolerance);
    }

    /// <summary>Asserts the bounds and number of change points in a bounded stepwise series.</summary>
    /// <remarks>
    /// Counts the points returned by <see cref="NodaTimeSeries{T}.GetChangePoints"/> through the inclusive end:
    /// the first observation, each value change and each observation after a gap. An unchanged last value
    /// is not a separate change point. Does not check continuity.
    /// </remarks>
    /// <exception cref="NotSupportedException">The series is irregular or its calendar rules are unavailable.</exception>
    public static void HasChangePointCount<T>(
        IReadOnlyNodaTimeSeries<T> series, Instant startInclusive, Instant endInclusive, int expectedCount)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(series);
        AssertionContract.HasChangePointCount(series.Count, () => series.MinDate, () => series.MaxDate,
            () => (series as NodaTimeSeries<T> ?? series.ToDateTimeOffsetSeries().AsNodaTimeSeries()).GetChangePoints(),
            startInclusive, endInclusive, expectedCount, FormatTimestamp);
    }

    private static IEnumerable<(Instant Timestamp, T Value)> Points<T>(IReadOnlyNodaTimeSeries<T> series)
        where T : struct, INumber<T>
    {
        foreach (var point in series.GetUtcPoints())
            yield return (point.Timestamp, point.Value);
    }

    private static string FormatTimestamp(Instant timestamp) => InstantPattern.ExtendedIso.Format(timestamp);
}
