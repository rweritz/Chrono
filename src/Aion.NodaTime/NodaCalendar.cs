using NodaTime;
using NodaTime.TimeZones;

namespace Aion.NodaTime;

internal sealed class NodaCalendar : SeriesCalendar
{
    // A mutable result can be extended in either direction. When two providers
    // return different instances, compare offsets over Aion's entire range.
    private static readonly ZoneEqualityComparer _rules =
        ZoneEqualityComparer.ForInterval(new Interval(NodaConstants.BclEpoch, Instant.MaxValue));

    internal static DateTimeZone? ZoneFor(SeriesCalendar? calendar) =>
        calendar is null ? DateTimeZone.Utc : (calendar as NodaCalendar)?.Zone;

    internal DateTimeZone Zone { get; }

    internal static NodaCalendar? For(DateTimeZone? zone) => zone is null ? null : new(zone);

    internal NodaCalendar(DateTimeZone zone, string? version = null)
    {
        ArgumentNullException.ThrowIfNull(zone);
        Zone = zone;
        Version = version;
        // An arbitrary provider may use exactly the same ID with different rules.
        if (version is null && ReferenceEquals(zone, DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone.Id)))
            Version = DateTimeZoneProviders.Tzdb.VersionId;
    }

    internal static bool HasUtcRules(DateTimeZone zone) =>
        zone.MinOffset == Offset.Zero && zone.MaxOffset == Offset.Zero;

    internal override bool IsUtc => HasUtcRules(Zone);
    internal override string Id => Zone.Id;
    internal override string? Version { get; }

    internal override TimeSpan GetOffset(DateTimeOffset instant) =>
        Zone.GetUtcOffset(InstantConversion.FromUtcTicks(instant.UtcTicks)).ToTimeSpan();

    internal override TimeSpan? OffsetRange(long ticks, out long end)
    {
        var interval = Zone.GetZoneInterval(InstantConversion.FromUtcTicks(ticks));
        // Round down conservatively. A sub-tick boundary can cause one
        // additional lookup, but never extends the offset past the transition.
        end = interval.HasEnd
            ? interval.End.ToUnixTimeTicks() + DateTime.UnixEpoch.Ticks
            : long.MaxValue;
        return interval.WallOffset.ToTimeSpan();
    }

    protected override DateTimeOffset Resolve(long wall)
    {
        if (wall < 0 || wall > DateTime.MaxValue.Ticks)
            return base.Resolve(wall);

        var mapping = Zone.MapLocal(LocalDateTime.FromDateTime(new DateTime(wall, DateTimeKind.Unspecified)));
        // AtLeniently would shift a skipped time by the duration of the gap,
        // which need not begin exactly at the requested boundary.
        if (mapping.Count == 0)
            return InstantConversion.ToNative(mapping.LateInterval.Start);

        // EarlyInterval covers both unique and ambiguous mappings. Construct
        // UTC ticks directly to range-check a successor beyond year 9999.
        return new DateTimeOffset(wall - mapping.EarlyInterval.WallOffset.Ticks, TimeSpan.Zero);
    }

    internal override bool SameRules(SeriesCalendar other) =>
        other is NodaCalendar calendar &&
        (ReferenceEquals(Zone, calendar.Zone) || _rules.Equals(Zone, calendar.Zone));
}
