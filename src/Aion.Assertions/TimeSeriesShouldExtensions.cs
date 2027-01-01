using System.Numerics;
using FluentAssertions;

namespace Aion.Assertions;

/// <summary>
/// Provides FluentAssertions extensions for Aion time-series values.
/// </summary>
public static class TimeSeriesShouldExtensions
{
    /// <summary>
    /// Returns FluentAssertions assertions for a read-only Aion time series.
    /// </summary>
    public static TimeSeriesAssertions<T> Should<T>(this IReadOnlyTimeSeries<T> series)
        where T : struct, INumber<T> =>
        new(series);

    /// <summary>
    /// Returns FluentAssertions assertions for a concrete Aion time series.
    /// </summary>
    public static TimeSeriesAssertions<T> Should<T>(this TimeSeries<T> series)
        where T : struct, INumber<T> =>
        new(series);

    /// <summary>Asserts the minimum present value within the supplied tolerance. Empty series fail.</summary>
    public static AndConstraint<TimeSeriesAssertions<T>> HaveMinCloseTo<T>(
        this TimeSeriesAssertions<T> assertions, T expectedMin, T tolerance)
        where T : struct, INumber<T>, IMinMaxValue<T> =>
        FluentAssertion.Check(assertions, () => TimeSeriesAssert.MinCloseTo(assertions.Subject, expectedMin, tolerance));

    /// <summary>Asserts the maximum present value within the supplied tolerance. Empty series fail.</summary>
    public static AndConstraint<TimeSeriesAssertions<T>> HaveMaxCloseTo<T>(
        this TimeSeriesAssertions<T> assertions, T expectedMax, T tolerance)
        where T : struct, INumber<T>, IMinMaxValue<T> =>
        FluentAssertion.Check(assertions, () => TimeSeriesAssert.MaxCloseTo(assertions.Subject, expectedMax, tolerance));
}
