using System.Numerics;
using Aion.Assertions;
using FluentAssertions;
using FluentAssertions.Primitives;
using NodaTime;

namespace Aion.NodaTime.Assertions;

/// <summary>Provides FluentAssertions assertions for Aion series with NodaTime instants.</summary>
/// <typeparam name="T">The numeric value type stored by the time series.</typeparam>
public sealed class NodaTimeSeriesAssertions<T> : ReferenceTypeAssertions<IReadOnlyNodaTimeSeries<T>, NodaTimeSeriesAssertions<T>>
    where T : struct, INumber<T>
{
    /// <summary>Initializes assertions for the supplied series.</summary>
    public NodaTimeSeriesAssertions(IReadOnlyNodaTimeSeries<T> subject) : base(subject)
    {
    }

    /// <inheritdoc />
    protected override string Identifier => "NodaTime series";

    /// <summary>Asserts that the time series has the expected explicit point count.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveCount(int expectedCount) =>
        Check(() => NodaTimeSeriesAssert.HasCount(Subject, expectedCount));

    /// <summary>Asserts that the time series has no observations.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> BeEmpty() =>
        Check(() => NodaTimeSeriesAssert.IsEmpty(Subject));

    /// <summary>Asserts that the time series has the expected granularity.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveGranularity(Granularity expectedGranularity) =>
        Check(() => NodaTimeSeriesAssert.HasGranularity(Subject, expectedGranularity));

    /// <summary>Asserts the first present instant. Empty series fail.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveMinDate(Instant expectedMinDate) =>
        Check(() => NodaTimeSeriesAssert.HasMinDate(Subject, expectedMinDate));

    /// <summary>Asserts the last present instant. Empty series fail.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveMaxDate(Instant expectedMaxDate) =>
        Check(() => NodaTimeSeriesAssert.HasMaxDate(Subject, expectedMaxDate));

    /// <summary>Asserts the first and last present instants. Empty series fail.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveDateRange(Instant expectedMinDate, Instant expectedMaxDate) =>
        Check(() => NodaTimeSeriesAssert.HasDateRange(Subject, expectedMinDate, expectedMaxDate));

    /// <summary>Asserts the inclusive bounds and number of change points in a bounded stepwise series.</summary>
    /// <remarks>This check assumes contiguous observations; it does not verify continuity.</remarks>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveChangePointCount(
        Instant startInclusive, Instant endInclusive, int expectedCount) =>
        Check(() => NodaTimeSeriesAssert.HasChangePointCount(Subject, startInclusive, endInclusive, expectedCount));

    /// <summary>Asserts that the time series contains the exact expected value at the instant.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> ContainValueAt(Instant timestamp, T expectedValue) =>
        Check(() => NodaTimeSeriesAssert.ValueAt(Subject, timestamp, expectedValue));

    /// <summary>Asserts that the time series contains the expected value at the instant within a tolerance.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> ContainValueAt(Instant timestamp, T expectedValue, T tolerance) =>
        Check(() => NodaTimeSeriesAssert.ValueAtCloseTo(Subject, timestamp, expectedValue, tolerance));

    /// <summary>Asserts that there is no observation at the instant. A stored zero is present.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveNoValueAt(Instant timestamp) =>
        Check(() => NodaTimeSeriesAssert.HasNoValueAt(Subject, timestamp));

    /// <summary>Asserts that the granularity, observation instants and values match exactly.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> BeEquivalentTo(IReadOnlyNodaTimeSeries<T> expected) =>
        Check(() => NodaTimeSeriesAssert.Equal(expected, Subject));

    /// <summary>Asserts matching granularity and instants, and values within an absolute tolerance.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> BeEquivalentTo(IReadOnlyNodaTimeSeries<T> expected, T tolerance) =>
        Check(() => NodaTimeSeriesAssert.Equal(expected, Subject, tolerance));

    /// <summary>
    /// Asserts matching granularity and instants, allowing the greater of the absolute tolerance and the relative
    /// tolerance times the expected value's magnitude. Use zero absolute tolerance for a relative-only comparison.
    /// </summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> BeEquivalentTo(
        IReadOnlyNodaTimeSeries<T> expected, T absoluteTolerance, double relativeTolerance) =>
        Check(() => NodaTimeSeriesAssert.Equal(expected, Subject, absoluteTolerance, relativeTolerance));

    /// <summary>Asserts matching structure and values within an absolute tolerance; an alias for <c>BeEquivalentTo</c>.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> BeStructurallyEquivalentTo(IReadOnlyNodaTimeSeries<T> expected, T tolerance) =>
        BeEquivalentTo(expected, tolerance);

    /// <summary>Asserts matching observation instants, ignoring values, granularity and calendar.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveSameTimestampsAs(IReadOnlyNodaTimeSeries<T> expected) =>
        Check(() => NodaTimeSeriesAssert.TimestampsEqual(expected, Subject));

    /// <summary>Asserts that the ordered values match exactly, ignoring timestamps and granularity.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveSameValuesAs(IReadOnlyNodaTimeSeries<T> expected) =>
        Check(() => NodaTimeSeriesAssert.ValuesEqual(expected, Subject));

    /// <summary>Asserts that the ordered values match within an absolute tolerance, ignoring timestamps and granularity.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveSameValuesAs(IReadOnlyNodaTimeSeries<T> expected, T tolerance) =>
        Check(() => NodaTimeSeriesAssert.ValuesEqual(expected, Subject, tolerance));

    /// <summary>Asserts matching ordered values using absolute and expected-relative tolerances, ignoring timestamps and granularity.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveSameValuesAs(
        IReadOnlyNodaTimeSeries<T> expected, T absoluteTolerance, double relativeTolerance) =>
        Check(() => NodaTimeSeriesAssert.ValuesEqual(expected, Subject, absoluteTolerance, relativeTolerance));

    /// <summary>Asserts that the series have matching calendar identity, ignoring observations.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveSameCalendarAs(IReadOnlyNodaTimeSeries<T> expected) =>
        Check(() => NodaTimeSeriesAssert.CalendarEqual(expected, Subject));

    /// <summary>Asserts that the sum of present values is within the supplied tolerance.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveSumCloseTo(T expectedSum, T tolerance) =>
        Check(() => NodaTimeSeriesAssert.SumCloseTo(Subject, expectedSum, tolerance));

    /// <summary>Asserts that the mean of present values is within the supplied tolerance.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveMeanCloseTo(T expectedMean, T tolerance) =>
        Check(() => NodaTimeSeriesAssert.MeanCloseTo(Subject, expectedMean, tolerance));

    /// <summary>Asserts that every present value is within the inclusive range.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> OnlyContainValuesInRange(T min, T max) =>
        Check(() => NodaTimeSeriesAssert.AllValuesInRange(Subject, min, max));

    /// <summary>Asserts that every present value is strictly greater than the supplied threshold.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveAllValuesGreaterThan(T threshold) =>
        Check(() => NodaTimeSeriesAssert.AllValuesGreaterThan(Subject, threshold));

    /// <summary>Asserts that all present values are strictly positive.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveAllValuesPositive() =>
        Check(() => NodaTimeSeriesAssert.AllValuesPositive(Subject));

    /// <summary>Asserts that all present values are finite.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveAllValuesFinite() =>
        Check(() => NodaTimeSeriesAssert.AllValuesFinite(Subject));

    /// <summary>Asserts that present values never decrease in instant order. Ties are allowed.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> BeNondecreasing() =>
        Check(() => NodaTimeSeriesAssert.IsNondecreasing(Subject));

    /// <summary>Asserts that present values never increase in instant order. Ties are allowed.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> BeNonincreasing() =>
        Check(() => NodaTimeSeriesAssert.IsNonincreasing(Subject));

    /// <summary>Asserts that there are no missing slots between observations.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveNoGaps() =>
        Check(() => NodaTimeSeriesAssert.HasNoGaps(Subject));

    /// <summary>Asserts that at least one slot is missing between present observations.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveGaps() =>
        Check(() => NodaTimeSeriesAssert.HasGaps(Subject));

    /// <summary>Asserts the number of runs of missing slots between present observations.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveGapCount(int expectedCount) =>
        Check(() => NodaTimeSeriesAssert.HasGapCount(Subject, expectedCount));

    /// <summary>Asserts the number of runs of missing instants on an explicit expected grid.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveGapCount(IEnumerable<Instant> expectedTimestamps, int expectedCount) =>
        Check(() => NodaTimeSeriesAssert.HasGapCount(Subject, expectedTimestamps, expectedCount));

    /// <summary>Asserts that every slot in the half-open window is missing.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveGapBetween(Instant startInclusive, Instant endExclusive) =>
        Check(() => NodaTimeSeriesAssert.HasGapBetween(Subject, startInclusive, endExclusive));

    /// <summary>Asserts that every slot in the half-open window is present.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> BeCompleteBetween(Instant startInclusive, Instant endExclusive) =>
        Check(() => NodaTimeSeriesAssert.IsCompleteBetween(Subject, startInclusive, endExclusive));

    /// <summary>Asserts that every instant on an explicit expected grid is present, ignoring extra observations.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> BeComplete(IEnumerable<Instant> expectedTimestamps) =>
        Check(() => NodaTimeSeriesAssert.IsComplete(Subject, expectedTimestamps));

    /// <summary>Asserts the number of missing slots between the first and last observations.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveMissingObservationCount(int expectedCount) =>
        Check(() => NodaTimeSeriesAssert.HasMissingObservationCount(Subject, expectedCount));

    /// <summary>Asserts the number of missing instants on an explicit expected grid.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveMissingObservationCount(
        IEnumerable<Instant> expectedTimestamps, int expectedCount) =>
        Check(() => NodaTimeSeriesAssert.HasMissingObservationCount(Subject, expectedTimestamps, expectedCount));

    /// <summary>Asserts matching missing slots over a half-open window, ignoring values.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveSameGapsAs(
        IReadOnlyNodaTimeSeries<T> expected, Instant startInclusive, Instant endExclusive) =>
        Check(() => NodaTimeSeriesAssert.HasSameGapsAs(expected, Subject, startInclusive, endExclusive));

    /// <summary>Asserts matching missing instants on an explicit expected grid, ignoring values.</summary>
    public AndConstraint<NodaTimeSeriesAssertions<T>> HaveSameGapsAs(
        IReadOnlyNodaTimeSeries<T> expected, IEnumerable<Instant> expectedTimestamps) =>
        Check(() => NodaTimeSeriesAssert.HasSameGapsAs(expected, Subject, expectedTimestamps));

    private AndConstraint<NodaTimeSeriesAssertions<T>> Check(Action assertion) => FluentAssertion.Check(this, assertion);
}
