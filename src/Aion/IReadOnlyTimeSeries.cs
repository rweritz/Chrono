using System.Numerics;

namespace Aion;

/// <summary>Ordered explicit observations. A missing timestamp never inherits a value.</summary>
public interface IReadOnlyTimeSeries<T> where T : struct, INumber<T>
{
    /// <summary>The observation grid, or NonStandard for exact irregular instants.</summary>
    Granularity Granularity { get; }
    /// <summary>Preferred storage for a copy.</summary>
    TimeSeriesProfile Profile => TimeSeriesProfile.Performance;
    /// <summary>UTC by default. Null when the retained rules have no native zone.</summary>
    TimeZoneInfo? TimeZone => CalendarId == "UTC" ? TimeZoneInfo.Utc : null;
    /// <summary>Series time zone identifier. UTC and equivalent zones use "UTC".</summary>
    /// <remarks>Custom non-UTC sources must implement both <see cref="CalendarId"/> and
    /// <see cref="TimeZone"/> with the zone's identifier and matching rules.</remarks>
    string CalendarId => "UTC";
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
    /// <summary>Enumerates observations in instant order at offset zero, skipping gaps.</summary>
    IEnumerable<TimeSeriesPoint<T>> GetUtcPoints();
    /// <summary>Projects each observation using the series offset at that instant.</summary>
    /// <exception cref="NotSupportedException">The source supplies no time zone rules.</exception>
    /// <exception cref="ArgumentException">A local timestamp cannot be represented exactly.</exception>
    IEnumerable<TimeSeriesPoint<T>> GetZonedPoints()
    {
        var zone = TimeZone ?? throw new NotSupportedException("No time zone rules are available.");
        foreach (var point in GetUtcPoints())
            yield return new(point.Timestamp.ToOffset(zone.GetUtcOffset(point.Timestamp)), point.Value);
    }
    /// <summary>Enumerates present values in instant order, including zeros.</summary>
    IEnumerable<T> GetValues() => GetUtcPoints().Select(p => p.Value);
}
