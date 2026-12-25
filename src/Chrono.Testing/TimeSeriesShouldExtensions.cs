using System.Numerics;
using Chrono.TimeSeries;

namespace Chrono.Testing;

/// <summary>
/// Provides FluentAssertions <c>Should()</c> extensions for Chrono time-series values.
/// </summary>
public static class TimeSeriesShouldExtensions
{
    /// <summary>
    /// Returns FluentAssertions assertions for a Chrono time series.
    /// </summary>
    public static TimeSeriesAssertions<T> Should<T>(this IReadOnlyTimeSeries<T> series)
        where T : struct, INumber<T> =>
        new(series);

    /// <summary>
    /// Returns FluentAssertions assertions for a concrete Chrono time series.
    /// </summary>
    public static TimeSeriesAssertions<T> Should<T>(this TimeSeries<T> series)
        where T : struct, INumber<T> =>
        new(series);
}
