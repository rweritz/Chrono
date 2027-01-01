using System.Numerics;
using Aion.Assertions;
using FluentAssertions;

namespace Aion.NodaTime.Assertions;

/// <summary>Provides FluentAssertions extensions for NodaTime series.</summary>
public static class NodaTimeSeriesShouldExtensions
{
    /// <summary>Returns FluentAssertions assertions for a read-only NodaTime series.</summary>
    public static NodaTimeSeriesAssertions<T> Should<T>(this IReadOnlyNodaTimeSeries<T> series)
        where T : struct, INumber<T> =>
        new(series);

    /// <summary>Returns FluentAssertions assertions for a concrete NodaTime series.</summary>
    public static NodaTimeSeriesAssertions<T> Should<T>(this NodaTimeSeries<T> series)
        where T : struct, INumber<T> =>
        new(series);

    /// <summary>Asserts the minimum present value within the supplied tolerance. Empty series fail.</summary>
    public static AndConstraint<NodaTimeSeriesAssertions<T>> HaveMinCloseTo<T>(
        this NodaTimeSeriesAssertions<T> assertions, T expectedMin, T tolerance)
        where T : struct, INumber<T>, IMinMaxValue<T> =>
        FluentAssertion.Check(assertions, () => NodaTimeSeriesAssert.MinCloseTo(assertions.Subject, expectedMin, tolerance));

    /// <summary>Asserts the maximum present value within the supplied tolerance. Empty series fail.</summary>
    public static AndConstraint<NodaTimeSeriesAssertions<T>> HaveMaxCloseTo<T>(
        this NodaTimeSeriesAssertions<T> assertions, T expectedMax, T tolerance)
        where T : struct, INumber<T>, IMinMaxValue<T> =>
        FluentAssertion.Check(assertions, () => NodaTimeSeriesAssert.MaxCloseTo(assertions.Subject, expectedMax, tolerance));
}
