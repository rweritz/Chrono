using System.Numerics;
using NodaTime;

namespace Aion.NodaTime;

/// <summary>A single observation at an absolute instant.</summary>
public readonly record struct NodaTimeSeriesPoint<T>(Instant Timestamp, T Value);

/// <summary>A local reading with its zone, offset and unambiguous instant.</summary>
public readonly record struct ZonedTimeSeriesPoint<T>(ZonedDateTime Timestamp, T Value);

/// <summary>Adjacent equal observations. A null end exceeds the representable range.</summary>
public readonly record struct NodaTimeSeriesRun<T>(Instant StartInclusive, Instant? EndExclusive, T Value);

/// <summary>Ordered observations with NodaTime timestamps.</summary>
public interface IReadOnlyNodaTimeSeries<T> where T : struct, INumber<T>
{
    /// <summary>The grid, or NonStandard for exact irregular instants.</summary>
    Granularity Granularity { get; }
    /// <summary>The requested storage profile.</summary>
    TimeSeriesProfile Profile => TimeSeriesProfile.Performance;
    /// <summary>The series zone, UTC by default, or null if the provider cannot supply a NodaTime zone.</summary>
    DateTimeZone? TimeZone => CalendarId == SeriesCalendar.UtcId ? DateTimeZone.Utc : null;
    /// <summary>The retained calendar zone identifier. Defaults to UTC.</summary>
    string CalendarId => SeriesCalendar.UtcId;
    /// <summary>Calendar rule version, when available.</summary>
    string? CalendarVersion => null;
    /// <summary>Number of observations including zeros.</summary>
    int Count { get; }
    /// <summary>Earliest observation. Throws InvalidOperationException if empty.</summary>
    Instant MinDate { get; }
    /// <summary>Latest observation. Throws InvalidOperationException if empty.</summary>
    Instant MaxDate { get; }
    /// <summary>Returns true for present observations, false and zero for gaps.</summary>
    /// <exception cref="ArgumentException">The timestamp is off the regular grid.</exception>
    bool TryGetValue(Instant timestamp, out T value);
    /// <summary>Reads one observation. Missing timestamps throw KeyNotFoundException.</summary>
    /// <exception cref="ArgumentException">The timestamp is off the regular grid.</exception>
    T this[Instant timestamp] { get; }
    /// <summary>Lazily enumerates observations as instants in ascending order, skipping gaps.</summary>
    IEnumerable<NodaTimeSeriesPoint<T>> GetUtcPoints();
    /// <summary>Lazily enumerates observations in instant order using the retained rules, skipping gaps.</summary>
    /// <remarks>The default implementation projects UTC points using <see cref="TimeZone"/>.
    /// Views of native rules use the exact fixed offset at each instant. <see cref="CalendarId"/> identifies the original zone.</remarks>
    /// <exception cref="NotSupportedException">The default implementation has no time zone rules.</exception>
    IEnumerable<ZonedTimeSeriesPoint<T>> GetZonedPoints()
    {
        var zone = TimeZone ?? throw new NotSupportedException("No time zone rules are available. Supply TimeZone or implement GetZonedPoints().");
        foreach (var point in GetUtcPoints())
            yield return new(point.Timestamp.InZone(zone), point.Value);
    }
    /// <summary>Enumerates present values in instant order, including zeros.</summary>
    IEnumerable<T> GetValues() => GetUtcPoints().Select(p => p.Value);
}
