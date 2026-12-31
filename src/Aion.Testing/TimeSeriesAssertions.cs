using System.Numerics;
using FluentAssertions;
using FluentAssertions.Execution;
using FluentAssertions.Primitives;

namespace Aion.Testing;

/// <summary>
/// Provides FluentAssertions assertions for Aion time-series values.
/// </summary>
/// <typeparam name="T">The numeric value type stored by the time series.</typeparam>
public class TimeSeriesAssertions<T> : ReferenceTypeAssertions<IReadOnlyTimeSeries<T>, TimeSeriesAssertions<T>>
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
    public AndConstraint<TimeSeriesAssertions<T>> HaveCount(int expectedCount)
    {
        RunAssertion(() => TimeSeriesAssert.HasCount(Subject, expectedCount));
        return new AndConstraint<TimeSeriesAssertions<T>>(this);
    }

    /// <summary>
    /// Asserts that the time series has the expected granularity.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveGranularity(Granularity expectedGranularity)
    {
        RunAssertion(() => TimeSeriesAssert.HasGranularity(Subject, expectedGranularity));
        return new AndConstraint<TimeSeriesAssertions<T>>(this);
    }

    /// <summary>
    /// Asserts that the time series has the expected minimum explicit point timestamp.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveMinDate(DateTimeOffset expectedMinDate)
    {
        RunAssertion(() => TimeSeriesAssert.HasDateRange(Subject, expectedMinDate, Subject.MaxDate));
        return new AndConstraint<TimeSeriesAssertions<T>>(this);
    }

    /// <summary>
    /// Asserts that the time series has the expected maximum explicit point timestamp.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveMaxDate(DateTimeOffset expectedMaxDate)
    {
        RunAssertion(() => TimeSeriesAssert.HasDateRange(Subject, Subject.MinDate, expectedMaxDate));
        return new AndConstraint<TimeSeriesAssertions<T>>(this);
    }

    /// <summary>
    /// Asserts that the time series contains the expected value at the timestamp.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> ContainValueAt(DateTimeOffset timestamp, T expectedValue) =>
        ContainValueAt(timestamp, expectedValue, T.Zero);

    /// <summary>
    /// Asserts that the time series contains the expected value at the timestamp within the supplied tolerance.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> ContainValueAt(DateTimeOffset timestamp, T expectedValue, T tolerance)
    {
        RunAssertion(() => TimeSeriesAssert.ValueAtCloseTo(Subject, timestamp, expectedValue, tolerance));
        return new AndConstraint<TimeSeriesAssertions<T>>(this);
    }

    /// <summary>
    /// Asserts that the time series has the same granularity, explicit timestamps, and values as another series.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> BeStructurallyEquivalentTo(
        IReadOnlyTimeSeries<T> expected,
        T tolerance)
    {
        RunAssertion(() => TimeSeriesAssert.Equal(expected, Subject, tolerance));
        return new AndConstraint<TimeSeriesAssertions<T>>(this);
    }

    /// <summary>
    /// Asserts that the time series has the same granularity, explicit timestamps, and values as another series.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> BeEquivalentTo(
        IReadOnlyTimeSeries<T> expected,
        T tolerance) =>
        BeStructurallyEquivalentTo(expected, tolerance);

    /// <summary>
    /// Asserts that every adjacent time-series point is separated by exactly one grid interval.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveNoGaps()
    {
        RunAssertion(() => TimeSeriesAssert.HasNoGaps(Subject));
        return new AndConstraint<TimeSeriesAssertions<T>>(this);
    }

    /// <summary>
    /// Asserts that the sum of explicit time-series values is within the supplied tolerance.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveSumCloseTo(T expectedSum, T tolerance)
    {
        RunAssertion(() => TimeSeriesAssert.SumCloseTo(Subject, expectedSum, tolerance));
        return new AndConstraint<TimeSeriesAssertions<T>>(this);
    }

    /// <summary>
    /// Asserts that every explicit time-series value is within the inclusive range.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> OnlyContainValuesInRange(T min, T max)
    {
        RunAssertion(() => TimeSeriesAssert.AllValuesInRange(Subject, min, max));
        return new AndConstraint<TimeSeriesAssertions<T>>(this);
    }

    /// <summary>
    /// Asserts that every explicit time-series value is strictly greater than the supplied threshold.
    /// </summary>
    public AndConstraint<TimeSeriesAssertions<T>> HaveAllValuesGreaterThan(T threshold)
    {
        RunAssertion(() => TimeSeriesAssert.AllValuesGreaterThan(Subject, threshold));
        return new AndConstraint<TimeSeriesAssertions<T>>(this);
    }

    private static void RunAssertion(Action assertion)
    {
        try
        {
            assertion();
        }
        catch (TimeSeriesAssertionException ex)
        {
            Execute.Assertion.FailWith(ex.Message);
        }
    }
}
