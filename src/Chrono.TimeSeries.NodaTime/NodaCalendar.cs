using System.Runtime.CompilerServices;
using NodaTime;
using NodaTime.TimeZones;

namespace Chrono.TimeSeries.NodaTime;

internal sealed class NodaCalendar : SeriesCalendar
{
    // A mutable result can be extended in either direction. When two providers
    // return different instances, compare offsets over Chrono's entire range.
    private static readonly ZoneEqualityComparer _rules =
        ZoneEqualityComparer.ForInterval(new Interval(NodaConstants.BclEpoch, Instant.MaxValue));

    // Build the adapter only when a native view needs a typed zone. Key by
    // provider instance, never by ID (custom zones can reuse any name).
    private static readonly ConditionalWeakTable<NativeCalendar, BclDateTimeZone> _adapters = new();

    internal static DateTimeZone ZoneFor(SeriesCalendar? calendar) => calendar switch
    {
        null => DateTimeZone.Utc,
        NodaCalendar noda => noda.Zone,
        NativeCalendar native => _adapters.GetValue(native, static c => BclDateTimeZone.FromTimeZoneInfo(c.Zone)),
        _ => throw new NotSupportedException("Unknown calendar provider.")
    };

    internal DateTimeZone Zone { get; }

    internal static NodaCalendar? For(DateTimeZone? zone) => zone is null ? null : new(zone);

    internal NodaCalendar(DateTimeZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        Zone = zone;
        // An arbitrary provider may use exactly the same ID with different rules.
        if (ReferenceEquals(zone, DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone.Id)))
            Version = DateTimeZoneProviders.Tzdb.VersionId;
    }

    internal override bool IsUtc => Zone.MinOffset == Offset.Zero && Zone.MaxOffset == Offset.Zero;
    internal override string Id => Zone.Id;
    internal override string? Version { get; }

    internal override TimeSpan GetOffset(DateTimeOffset instant) =>
        Zone.GetUtcOffset(InstantConversion.FromUtcTicks(instant.UtcTicks)).ToTimeSpan();

    internal override DateTimeOffset Resolve(DateTime local)
    {
        var mapping = Zone.MapLocal(LocalDateTime.FromDateTime(local));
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
        (ReferenceEquals(Zone, calendar.Zone) || _rules.Equals(Zone, calendar.Zone));
}
