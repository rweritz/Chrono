using System.Numerics;
using NodaTime;

namespace Chrono.TimeSeries.NodaTime;

/// <summary>A single observation at an absolute instant.</summary>
public readonly record struct NodaTimeSeriesPoint<T>(Instant Timestamp, T Value);

/// <summary>Adjacent equal observations. A null end exceeds the representable range.</summary>
public readonly record struct NodaTimeSeriesRun<T>(Instant StartInclusive, Instant? EndExclusive, T Value);

/// <summary>Ordered observations with NodaTime timestamps.</summary>
public interface IReadOnlyNodaTimeSeries<T> where T : struct, INumber<T>
{
    /// <summary>The grid, or NonStandard for exact irregular instants.</summary>
    Granularity Period { get; }
    /// <summary>The requested storage profile.</summary>
    TimeSeriesProfile Profile => TimeSeriesProfile.Performance;
    /// <summary>How input timestamps are aligned.</summary>
    AlignMode AlignMode => AlignMode.Strict;
    /// <summary>Calendar identifier for zoned results, if present.</summary>
    string? CalendarId => null;
    /// <summary>Calendar rule version, when available.</summary>
    string? CalendarVersion => null;
    /// <summary>Number of observations including zeros.</summary>
    int Count { get; }
    /// <summary>Earliest observation. Throws InvalidOperationException if empty.</summary>
    Instant MinDate { get; }
    /// <summary>Latest observation. Throws InvalidOperationException if empty.</summary>
    Instant MaxDate { get; }
    /// <summary>Returns true for present observations, false and zero for gaps.</summary>
    bool TryGetValue(Instant timestamp, out T value);
    /// <summary>Reads one observation. Missing timestamps throw KeyNotFoundException.</summary>
    T this[Instant timestamp] { get; }
    /// <summary>Enumerates observations in ascending order, skipping gaps.</summary>
    IEnumerable<NodaTimeSeriesPoint<T>> GetPoints();
}
