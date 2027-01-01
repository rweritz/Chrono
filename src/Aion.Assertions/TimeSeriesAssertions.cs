using System.Numerics;
using FluentAssertions;
using FluentAssertions.Primitives;

namespace Aion.Assertions;

/// <summary>
/// Provides FluentAssertions assertions for Aion time-series values.
/// </summary>
/// <typeparam name="T">The numeric value type stored by the time series.</typeparam>
public sealed class TimeSeriesAssertions<T> : ReferenceTypeAssertions<IReadOnlyTimeSeries<T>, TimeSeriesAssertions<T>>
    where T : struct, INumber<T>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TimeSeriesAssertions{T}"/> class.
    /// </summary>
    public TimeSeriesAssertions(IReadOnlyTimeSeries<T> subject)
        : base(subject)
    {
    }

    /// <inheritdoc />
    protected override string Identifier => "time series";

    /// <summary>
    /// Asserts that the time series has the expected explicit point count.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveCount(int expectedCount) =>
        Check(() => TimeSeriesAssert.HasCount(Subject, expectedCount));

    /// <summary>Asserts that the time series has no observations.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> BeEmpty() =>
        Check(() => TimeSeriesAssert.IsEmpty(Subject));

    /// <summary>
    /// Asserts that the time series has the expected granularity.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveGranularity(Granularity expectedGranularity) =>
        Check(() => TimeSeriesAssert.HasGranularity(Subject, expectedGranularity));

    /// <summary>
    /// Asserts that the time series has the expected minimum explicit point timestamp.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveMinDate(DateTimeOffset expectedMinDate) =>
        Check(() => TimeSeriesAssert.HasMinDate(Subject, expectedMinDate));

    /// <summary>
    /// Asserts that the time series has the expected maximum explicit point timestamp.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveMaxDate(DateTimeOffset expectedMaxDate) =>
        Check(() => TimeSeriesAssert.HasMaxDate(Subject, expectedMaxDate));

    /// <summary>Asserts the first and last present timestamps. Empty series fail.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveDateRange(DateTimeOffset expectedMinDate, DateTimeOffset expectedMaxDate) =>
        Check(() => TimeSeriesAssert.HasDateRange(Subject, expectedMinDate, expectedMaxDate));

    /// <summary>Asserts the inclusive bounds and number of change points in a bounded stepwise series.</summary>
    /// <remarks>This check assumes contiguous observations; it does not verify continuity.</remarks>
    public AndConstraint<TimeSeriesAssertions<T>> HaveChangePointCount(
        DateTimeOffset startInclusive, DateTimeOffset endInclusive, int expectedCount) =>
        Check(() => TimeSeriesAssert.HasChangePointCount(Subject, startInclusive, endInclusive, expectedCount));

    /// <summary>
    /// Asserts that the time series contains the expected value at the timestamp.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> ContainValueAt(DateTimeOffset timestamp, T expectedValue) =>
        Check(() => TimeSeriesAssert.ValueAt(Subject, timestamp, expectedValue));

    /// <summary>
    /// Asserts that the time series contains the expected value at the timestamp within the supplied tolerance.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> ContainValueAt(DateTimeOffset timestamp, T expectedValue, T tolerance) =>
        Check(() => TimeSeriesAssert.ValueAtCloseTo(Subject, timestamp, expectedValue, tolerance));

    /// <summary>Asserts that there is no observation at the timestamp. A stored zero is present.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveNoValueAt(DateTimeOffset timestamp) =>
        Check(() => TimeSeriesAssert.HasNoValueAt(Subject, timestamp));

    /// <summary>Asserts that the granularity, observation instants and values match exactly.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> BeEquivalentTo(IReadOnlyTimeSeries<T> expected) =>
        Check(() => TimeSeriesAssert.Equal(expected, Subject));

    /// <summary>
    /// Asserts that the granularity and observation instants match, and that values match within an absolute tolerance.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> BeEquivalentTo(IReadOnlyTimeSeries<T> expected, T tolerance) =>
        Check(() => TimeSeriesAssert.Equal(expected, Subject, tolerance));

    /// <summary>
    /// Asserts matching granularity and instants, allowing the greater of the absolute tolerance and the relative
    /// tolerance times the expected value's magnitude. Use zero absolute tolerance for a relative-only comparison.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> BeEquivalentTo(
        IReadOnlyTimeSeries<T> expected, T absoluteTolerance, double relativeTolerance) =>
        Check(() => TimeSeriesAssert.Equal(expected, Subject, absoluteTolerance, relativeTolerance));

    /// <summary>Asserts matching structure and values within an absolute tolerance; an alias for <c>BeEquivalentTo</c>.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> BeStructurallyEquivalentTo(IReadOnlyTimeSeries<T> expected, T tolerance) =>
        BeEquivalentTo(expected, tolerance);

    /// <summary>Asserts matching observation instants, ignoring values, granularity and calendar.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveSameTimestampsAs(IReadOnlyTimeSeries<T> expected) =>
        Check(() => TimeSeriesAssert.TimestampsEqual(expected, Subject));

    /// <summary>Asserts that the ordered values match exactly, ignoring timestamps and granularity.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveSameValuesAs(IReadOnlyTimeSeries<T> expected) =>
        Check(() => TimeSeriesAssert.ValuesEqual(expected, Subject));

    /// <summary>Asserts that the ordered values match within an absolute tolerance, ignoring timestamps and granularity.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveSameValuesAs(IReadOnlyTimeSeries<T> expected, T tolerance) =>
        Check(() => TimeSeriesAssert.ValuesEqual(expected, Subject, tolerance));

    /// <summary>Asserts matching ordered values using absolute and expected-relative tolerances, ignoring timestamps and granularity.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveSameValuesAs(
        IReadOnlyTimeSeries<T> expected, T absoluteTolerance, double relativeTolerance) =>
        Check(() => TimeSeriesAssert.ValuesEqual(expected, Subject, absoluteTolerance, relativeTolerance));

    /// <summary>Asserts that the series have matching calendar identity, ignoring observations.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveSameCalendarAs(IReadOnlyTimeSeries<T> expected) =>
        Check(() => TimeSeriesAssert.CalendarEqual(expected, Subject));

    /// <summary>
    /// Asserts that there are no missing slots between observations.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveNoGaps() =>
        Check(() => TimeSeriesAssert.HasNoGaps(Subject));

    /// <summary>
    /// Asserts that the sum of explicit time-series values is within the supplied tolerance.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveSumCloseTo(T expectedSum, T tolerance) =>
        Check(() => TimeSeriesAssert.SumCloseTo(Subject, expectedSum, tolerance));

    /// <summary>Asserts that the mean of present values is within the supplied tolerance.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveMeanCloseTo(T expectedMean, T tolerance) =>
        Check(() => TimeSeriesAssert.MeanCloseTo(Subject, expectedMean, tolerance));

    /// <summary>
    /// Asserts that every explicit time-series value is within the inclusive range.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> OnlyContainValuesInRange(T min, T max) =>
        Check(() => TimeSeriesAssert.AllValuesInRange(Subject, min, max));

    /// <summary>
    /// Asserts that every explicit time-series value is strictly greater than the supplied threshold.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveAllValuesGreaterThan(T threshold) =>
        Check(() => TimeSeriesAssert.AllValuesGreaterThan(Subject, threshold));

    /// <summary>Asserts that all present values are strictly positive.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveAllValuesPositive() =>
        Check(() => TimeSeriesAssert.AllValuesPositive(Subject));

    /// <summary>Asserts that all present values are finite.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveAllValuesFinite() =>
        Check(() => TimeSeriesAssert.AllValuesFinite(Subject));

    /// <summary>Asserts that present values never decrease in timestamp order. Ties are allowed.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> BeNondecreasing() =>
        Check(() => TimeSeriesAssert.IsNondecreasing(Subject));

    /// <summary>Asserts that present values never increase in timestamp order. Ties are allowed.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> BeNonincreasing() =>
        Check(() => TimeSeriesAssert.IsNonincreasing(Subject));

    /// <summary>Asserts that at least one slot is missing between present observations.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveGaps() =>
        Check(() => TimeSeriesAssert.HasGaps(Subject));

    /// <summary>Asserts the number of runs of missing slots between present observations.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveGapCount(int expectedCount) =>
        Check(() => TimeSeriesAssert.HasGapCount(Subject, expectedCount));

    /// <summary>Asserts the number of runs of missing timestamps on an explicit expected grid.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveGapCount(IEnumerable<DateTimeOffset> expectedTimestamps, int expectedCount) =>
        Check(() => TimeSeriesAssert.HasGapCount(Subject, expectedTimestamps, expectedCount));

    /// <summary>Asserts that every slot in the half-open window is missing.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveGapBetween(DateTimeOffset startInclusive, DateTimeOffset endExclusive) =>
        Check(() => TimeSeriesAssert.HasGapBetween(Subject, startInclusive, endExclusive));

    /// <summary>Asserts that every slot in the half-open window is present.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> BeCompleteBetween(DateTimeOffset startInclusive, DateTimeOffset endExclusive) =>
        Check(() => TimeSeriesAssert.IsCompleteBetween(Subject, startInclusive, endExclusive));

    /// <summary>Asserts that every timestamp on an explicit expected grid is present, ignoring extra observations.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> BeComplete(IEnumerable<DateTimeOffset> expectedTimestamps) =>
        Check(() => TimeSeriesAssert.IsComplete(Subject, expectedTimestamps));

    /// <summary>Asserts the number of missing slots between the first and last observations.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveMissingObservationCount(int expectedCount) =>
        Check(() => TimeSeriesAssert.HasMissingObservationCount(Subject, expectedCount));

    /// <summary>Asserts the number of missing timestamps on an explicit expected grid.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveMissingObservationCount(
        IEnumerable<DateTimeOffset> expectedTimestamps, int expectedCount) =>
        Check(() => TimeSeriesAssert.HasMissingObservationCount(Subject, expectedTimestamps, expectedCount));

    /// <summary>Asserts matching missing slots over a half-open window, ignoring values.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveSameGapsAs(
        IReadOnlyTimeSeries<T> expected, DateTimeOffset startInclusive, DateTimeOffset endExclusive) =>
        Check(() => TimeSeriesAssert.HasSameGapsAs(expected, Subject, startInclusive, endExclusive));

    /// <summary>Asserts matching missing timestamps on an explicit expected grid, ignoring values.</summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveSameGapsAs(
        IReadOnlyTimeSeries<T> expected, IEnumerable<DateTimeOffset> expectedTimestamps) =>
        Check(() => TimeSeriesAssert.HasSameGapsAs(expected, Subject, expectedTimestamps));

    private AndConstraint<TimeSeriesAssertions<T>> Check(Action assertion) => FluentAssertion.Check(this, assertion);
}
