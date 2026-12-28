using System.Numerics;

namespace Chrono.TimeSeries;

/// <summary>Ordered explicit observations. A missing timestamp never inherits a value.</summary>
public interface IReadOnlyTimeSeries<T> where T : struct, INumber<T>
{
    /// <summary>The UTC grid, or NonStandard for exact irregular instants.</summary>
    Granularity Period { get; }
    /// <summary>The number of present observations, including zero values.</summary>
    int Count { get; }
    /// <summary>The earliest observation. Throws InvalidOperationException if empty.</summary>
    DateTimeOffset MinDate { get; }
    /// <summary>The latest observation. Throws InvalidOperationException if empty.</summary>
    DateTimeOffset MaxDate { get; }
    /// <summary>Returns true for a present observation. Missing timestamps yield false and zero.</summary>
    bool TryGetValue(DateTimeOffset timestamp, out T value);
    /// <summary>Reads a single observation. Missing timestamps throw KeyNotFoundException.</summary>
    T this[DateTimeOffset timestamp] { get; }
    /// <summary>Enumerates all observations in ascending UTC order, skipping gaps.</summary>
    IEnumerable<TimeSeriesPoint<T>> GetPoints();
}
