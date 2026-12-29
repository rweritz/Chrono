using NodaTime;
using NodaTime.TimeZones;

namespace Chrono.TimeSeries.NodaTime;

internal sealed class NodaCalendar : SeriesCalendar
{
    // A mutable result can be extended in either direction. When two providers
    // return different instances, compare offsets over Chrono's entire range.
    private static readonly ZoneEqualityComparer _rules =
        ZoneEqualityComparer.ForInterval(new Interval(NodaConstants.BclEpoch, Instant.MaxValue));
    private readonly DateTimeZone _zone;

    internal NodaCalendar(DateTimeZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        _zone = zone;
        // An arbitrary provider may use exactly the same ID with different rules.
        if (ReferenceEquals(zone, DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone.Id)))
            Version = DateTimeZoneProviders.Tzdb.VersionId;
    }

    internal override bool IsUtc => _zone.MinOffset == Offset.Zero && _zone.MaxOffset == Offset.Zero;
    internal override string Id => _zone.Id;
    internal override string? Version { get; }

    internal override DateTime ToLocal(DateTimeOffset instant) =>
        new(instant.UtcTicks + _zone.GetUtcOffset(InstantConversion.ToInstant(instant)).Ticks,
            DateTimeKind.Unspecified);

    internal override DateTimeOffset Resolve(DateTime local)
    {
        var mapping = _zone.MapLocal(LocalDateTime.FromDateTime(local));
        // AtLeniently would shift a skipped time by the duration of the gap,
        // which need not begin exactly at the requested boundary.
        if (mapping.Count == 0)
            return InstantConversion.ToNative(mapping.LateInterval.Start);

        // EarlyInterval covers both unique and ambiguous mappings. Construct
        // UTC ticks directly to range-check a successor beyond year 9999.
        return new DateTimeOffset(local.Ticks - mapping.EarlyInterval.WallOffset.Ticks, TimeSpan.Zero);
    }

    internal override bool SameRules(SeriesCalendar other) =>
        other is NodaCalendar calendar &&
        (ReferenceEquals(_zone, calendar._zone) || _rules.Equals(_zone, calendar._zone));
}
