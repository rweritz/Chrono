using System.Numerics;

namespace Aion;

/// <summary>Ordered explicit observations. A missing timestamp never inherits a value.</summary>
public interface IReadOnlyTimeSeries<T> where T : struct, INumber<T>
{
    /// <summary>The observation grid, or NonStandard for exact irregular instants.</summary>
    Granularity Granularity { get; }
    /// <summary>Preferred storage for a copy.</summary>
    TimeSeriesProfile Profile => TimeSeriesProfile.Performance;
    /// <summary>The series zone, UTC by default. Null when the retained rules have no native zone.</summary>
    TimeZoneInfo? TimeZone => CalendarId == SeriesCalendar.UtcId ? TimeZoneInfo.Utc : null;
    /// <summary>The retained calendar zone identifier. Defaults to UTC.</summary>
    string CalendarId => SeriesCalendar.UtcId;
    /// <summary>Provider rule version when available.</summary>
    string? CalendarVersion => null;
    /// <summary>The number of present observations, including zero values.</summary>
    int Count { get; }
    /// <summary>The earliest observation with the series offset at that instant.</summary>
    /// <exception cref="InvalidOperationException">The series is empty.</exception>
    /// <exception cref="ArgumentException">The local timestamp cannot be represented exactly.</exception>
    DateTimeOffset MinDate { get; }
    /// <summary>The latest observation with the series offset at that instant.</summary>
    /// <exception cref="InvalidOperationException">The series is empty.</exception>
    /// <exception cref="ArgumentException">The local timestamp cannot be represented exactly.</exception>
    DateTimeOffset MaxDate { get; }
    /// <summary>Returns true for a present observation. Missing timestamps yield false and zero.</summary>
    /// <exception cref="ArgumentException">The timestamp is off the regular grid.</exception>
    bool TryGetValue(DateTimeOffset timestamp, out T value);
    /// <summary>Reads a single observation. Missing timestamps throw KeyNotFoundException.</summary>
    /// <exception cref="ArgumentException">The timestamp is off the regular grid.</exception>
    T this[DateTimeOffset timestamp] { get; }
    /// <summary>Lazily enumerates observations in instant order with offset zero, skipping gaps.</summary>
    IEnumerable<TimeSeriesPoint<T>> GetUtcPoints();
    /// <summary>Lazily enumerates observations in instant order with the series offset, skipping gaps.</summary>
    /// <remarks>The default implementation projects UTC points using <see cref="TimeZone"/>.</remarks>
    /// <exception cref="NotSupportedException">The default implementation has no time zone rules.</exception>
    /// <exception cref="ArgumentException">A local timestamp cannot be represented exactly.</exception>
    IEnumerable<TimeSeriesPoint<T>> GetZonedPoints()
    {
        var zone = TimeZone ?? throw new NotSupportedException("No time zone rules are available. Supply TimeZone or implement GetZonedPoints().");
        foreach (var point in GetUtcPoints())
            yield return new(point.Timestamp.ToOffset(zone.GetUtcOffset(point.Timestamp)), point.Value);
    }
    /// <summary>Enumerates present values in instant order, including zeros.</summary>
    IEnumerable<T> GetValues() => GetUtcPoints().Select(p => p.Value);
}
