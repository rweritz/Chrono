namespace Chrono.TimeSeries;

// Calendar providers are immutable. Local wall times use DateTimeKind.Unspecified
// so neither provider consults the host's local zone.
internal abstract class SeriesCalendar
{
    internal abstract bool IsUtc { get; }
    internal abstract string Id { get; }
    internal abstract string? Version { get; }
    internal abstract bool SameRules(SeriesCalendar other);
    internal abstract TimeSpan GetOffset(DateTimeOffset instant);

    // A positive offset can take the local clock into January 1, 10000.
    // Keep nominal ticks until resolution so midnight and noon can still
    // have valid UTC keys, even when the local projection would overflow.
    private static readonly long _year10000 = DateTime.MaxValue.Ticks + 1;

    private long NominalStart(DateTimeOffset instant, Granularity period)
    {
        long wall = instant.UtcTicks + GetOffset(instant).Ticks;
        if (PeriodGeometry.TryGetFixedTicks(period, out long ticks))
        {
            // A western offset can place local noon before year 1. Floor
            // towards negative infinity so the UTC start stays exact.
            long remainder = wall % ticks;
            return wall - (remainder < 0 ? remainder + ticks : remainder);
        }
        return wall >= _year10000 ? _year10000 : PeriodGeometry.FloorToBucket(new(wall, TimeSpan.Zero), period).Ticks;
    }

    // ToOffset rejects sub-minute offsets, offsets outside ±14 hours and local
    // dates outside the BCL range. ConvertTime would clamp overflowing dates.
    internal DateTimeOffset Project(DateTimeOffset utc) => utc.ToOffset(GetOffset(utc));

    internal static bool Compatible(SeriesCalendar? a, SeriesCalendar? b) =>
        ReferenceEquals(a, b) || (a is not null && b is not null && a.SameRules(b));

    // Use the canonical grid on wall clock fields only. Advance the nominal
    // boundary, never the resolved instant (a missing midnight may resolve to 01:00).
    internal IEnumerable<DateTimeOffset> Boundaries(DateTimeOffset first, Granularity period)
    {
        var nominal = NominalStart(first, period);
        bool fixedLength = PeriodGeometry.TryGetFixedTicks(period, out long step);
        long last = PeriodGeometry.FloorToBucket(DateTimeOffset.MaxValue, period).Ticks;
        DateTimeOffset? previous = null;
        while (nominal < _year10000 + TimeSpan.TicksPerDay)
        {
            DateTimeOffset resolved;
            try
            {
                resolved = Resolve(nominal);
            }
            catch (ArgumentOutOfRangeException) when (nominal >= last && previous.HasValue)
            {
                yield break;
            }

            // A whole skipped date can resolve to the next date's start.
            if (previous is null || resolved > previous)
            {
                yield return resolved;
                previous = resolved;
            }
            if (fixedLength)
                nominal += step;
            else if (nominal < last)
                nominal = PeriodGeometry.AddPeriods(new(nominal, TimeSpan.Zero), period).Ticks;
            else if (nominal == last)
                nominal = _year10000;
            else
                yield break;
        }
    }

    internal void Validate(DateTimeOffset timestamp, Granularity period)
    {
        if (Resolve(NominalStart(timestamp, period)) != timestamp)
            throw new ArgumentException($"Expected a {period} boundary in {Id}.", nameof(timestamp));
    }

    // Providers with a local mapping API can use it within their local date
    // range. Offset-based resolution only needs representable UTC instants.
    protected virtual DateTimeOffset Resolve(long wall)
    {
        // Try the pre-transition offset first. This also handles midnight folds
        // and changes to the base offset that IsAmbiguousTime can miss.
        long before = Math.Max(0, wall - 2 * TimeSpan.TicksPerDay);
        long earlier = wall - Offset(before);
        if (InRange(earlier) && earlier + Offset(earlier) == wall)
            return new(earlier, TimeSpan.Zero);

        long after = Math.Min(DateTime.MaxValue.Ticks, wall + 2 * TimeSpan.TicksPerDay);
        long later = wall - Offset(after);
        if (InRange(later) && later + Offset(later) == wall)
            return new(later, TimeSpan.Zero);

        // A missing local time has no inverse. Find the first representable
        // instant after the gap, including non-hour and date-line changes.
        if (before + Offset(before) > wall || after + Offset(after) < wall)
            throw new ArgumentOutOfRangeException(nameof(wall), "Boundary is outside the UTC tick range.");
        while (before + 1 < after)
        {
            long mid = before + (after - before) / 2;
            if (mid + Offset(mid) < wall)
                before = mid;
            else
                after = mid;
        }
        return new(after, TimeSpan.Zero);
    }

    private long Offset(long utc) => GetOffset(new(utc, TimeSpan.Zero)).Ticks;
    private static bool InRange(long ticks) => (ulong)ticks <= (ulong)DateTime.MaxValue.Ticks;
}

internal sealed class NativeCalendar(TimeZoneInfo zone, string? version = null) : SeriesCalendar
{
    internal static NativeCalendar? For(TimeZoneInfo? zone) => zone is null ? null : new(zone);

    internal TimeZoneInfo Zone { get; } = zone;
    internal override bool IsUtc => Zone.HasSameRules(TimeZoneInfo.Utc);
    internal override string Id => Zone.Id;
    internal override string? Version => version;
    internal override bool SameRules(SeriesCalendar other) =>
        other is NativeCalendar native && Zone.HasSameRules(native.Zone);

    internal override TimeSpan GetOffset(DateTimeOffset instant) => Zone.GetUtcOffset(instant);
}
