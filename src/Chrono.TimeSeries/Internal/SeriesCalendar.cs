namespace Chrono.TimeSeries;

// Calendar providers are immutable. Local wall times use DateTimeKind.Unspecified
// so neither provider consults the host's local zone.
internal abstract class SeriesCalendar
{
    internal abstract bool IsUtc { get; }
    internal abstract string Id { get; }
    internal abstract string? Version { get; }
    internal abstract bool SameRules(SeriesCalendar other);
    internal abstract DateTime ToLocal(DateTimeOffset instant);
    internal abstract DateTimeOffset Resolve(DateTime local);

    internal static bool Compatible(SeriesCalendar? a, SeriesCalendar? b) =>
        ReferenceEquals(a, b) || (a is not null && b is not null && a.SameRules(b));

    // Use the canonical grid on wall clock fields only. Advance the nominal
    // boundary, never the resolved instant (a missing midnight may resolve to 01:00).
    internal IEnumerable<DateTimeOffset> Boundaries(DateTimeOffset first, Granularity period)
    {
        var local = new DateTimeOffset(ToLocal(first).Ticks, TimeSpan.Zero);
        var nominal = PeriodGeometry.FloorToBucket(local, period);
        var last = PeriodGeometry.FloorToBucket(DateTimeOffset.MaxValue, period);
        DateTimeOffset? previous = null;
        while (true)
        {
            DateTimeOffset resolved;
            try
            {
                resolved = Resolve(nominal.DateTime);
            }
            catch (ArgumentOutOfRangeException) when (nominal.Year == 9999 && previous.HasValue)
            {
                yield break;
            }

            // A whole skipped date can resolve to the next date's start.
            if (previous is null || resolved > previous)
            {
                yield return resolved;
                previous = resolved;
            }
            if (nominal == last)
                yield break;
            nominal = PeriodGeometry.AddPeriods(nominal, period);
        }
    }

    internal void Validate(DateTimeOffset timestamp, Granularity period)
    {
        if (Boundaries(timestamp, period).First() != timestamp)
            throw new ArgumentException($"Expected a {period} boundary in {Id}.", nameof(timestamp));
    }
}

internal sealed class NativeCalendar(TimeZoneInfo zone) : SeriesCalendar
{
    private readonly TimeZoneInfo _zone = zone;
    internal override bool IsUtc => _zone.HasSameRules(TimeZoneInfo.Utc);
    internal override string Id => _zone.Id;
    internal override string? Version => null;
    internal override bool SameRules(SeriesCalendar other) =>
        other is NativeCalendar native && _zone.HasSameRules(native._zone);

    internal override DateTime ToLocal(DateTimeOffset instant) =>
        new(checked(instant.UtcTicks + _zone.GetUtcOffset(instant).Ticks), DateTimeKind.Unspecified);

    internal override DateTimeOffset Resolve(DateTime local)
    {
        // Try the pre-transition offset first. This also handles midnight folds
        // and changes to the base offset that IsAmbiguousTime can miss.
        long wall = local.Ticks;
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
            throw new ArgumentOutOfRangeException(nameof(local), "Boundary is outside the UTC tick range.");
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

    private long Offset(long utc) => _zone.GetUtcOffset(new DateTimeOffset(utc, TimeSpan.Zero)).Ticks;
    private static bool InRange(long ticks) => (ulong)ticks <= (ulong)DateTime.MaxValue.Ticks;
}
