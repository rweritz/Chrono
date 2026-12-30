using System.Numerics;

namespace Aion.Testing;

/// <summary>
/// Provides FluentAssertions <c>Should()</c> extensions for Aion time-series values.
/// </summary>
public static class TimeSeriesShouldExtensions
{
    /// <summary>
    /// Returns FluentAssertions assertions for a Aion time series.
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
}
