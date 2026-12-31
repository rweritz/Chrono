namespace Aion;

// Calendar providers are immutable. Local wall times use DateTimeKind.Unspecified
// so neither provider consults the host's local zone.
internal abstract class SeriesCalendar
{
    // A null calendar selects the canonical UTC grid and profile storage.
    internal static SeriesCalendar? Normalize(SeriesCalendar? calendar) =>
        calendar is { IsUtc: true } ? null : calendar;

    internal abstract bool IsUtc { get; }
    internal abstract string Id { get; }
    internal abstract string? Version { get; }
    internal abstract bool SameRules(SeriesCalendar other);
    internal abstract TimeSpan GetOffset(DateTimeOffset instant);

    // Ordered readers may reuse an offset strictly before the returned end.
    // A null offset requests direct provider lookups throughout that range.
    internal abstract TimeSpan? OffsetRange(long ticks, out long end);

    internal struct OffsetReader(SeriesCalendar calendar)
    {
        private long _end;
        private TimeSpan? _offset;

        internal TimeSpan Read(long ticks)
        {
            if (ticks >= _end)
                _offset = calendar.OffsetRange(ticks, out _end);
            return _offset ?? calendar.GetOffset(new(ticks, TimeSpan.Zero));
        }
    }

    // A positive offset can take the local clock into January 1, 10000.
    // Keep nominal ticks until resolution so midnight and noon can still
    // have valid UTC keys, even when the local projection would overflow.
    private static readonly long _year10000 = DateTime.MaxValue.Ticks + 1;

    private long NominalStart(DateTimeOffset instant, Granularity granularity)
    {
        long wall = instant.UtcTicks + GetOffset(instant).Ticks;
        if (PeriodGeometry.TryGetFixedTicks(granularity, out long ticks))
        {
            // A western offset can place local noon before year 1. Floor
            // towards negative infinity so the UTC start stays exact.
            long remainder = wall % ticks;
            return wall - (remainder < 0 ? remainder + ticks : remainder);
        }
        return wall >= _year10000 ? _year10000 : PeriodGeometry.FloorToBucket(new(wall, TimeSpan.Zero), granularity).Ticks;
    }

    // ToOffset rejects sub-minute offsets, offsets outside ±14 hours and local
    // dates outside the BCL range. ConvertTime would clamp overflowing dates.
    internal DateTimeOffset Project(DateTimeOffset utc) => utc.ToOffset(GetOffset(utc));

    internal static bool Compatible(SeriesCalendar? a, SeriesCalendar? b) =>
        ReferenceEquals(a, b) || (a is not null && b is not null && a.SameRules(b));

    // Use the canonical grid on wall clock fields only. Advance the nominal
    // boundary, never the resolved instant (a missing midnight may resolve to 01:00).
    internal IEnumerable<DateTimeOffset> Boundaries(DateTimeOffset first, Granularity granularity)
    {
        var nominal = NominalStart(first, granularity);
        bool fixedLength = PeriodGeometry.TryGetFixedTicks(granularity, out long step);
        long last = PeriodGeometry.FloorToBucket(DateTimeOffset.MaxValue, granularity).Ticks;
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
                nominal = PeriodGeometry.AddPeriods(new(nominal, TimeSpan.Zero), granularity).Ticks;
            else if (nominal == last)
                nominal = _year10000;
            else
                yield break;
        }
    }

    internal void Validate(DateTimeOffset timestamp, Granularity granularity)
    {
        if (Resolve(NominalStart(timestamp, granularity)) != timestamp)
            throw new ArgumentException($"Expected a {granularity} boundary in {Id}.", nameof(timestamp));
    }

    internal DateTimeOffset ResolveLocalBoundary(DateOnly day) => Resolve(day.ToDateTime(TimeOnly.MinValue).Ticks);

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

    private TimeZoneInfo.AdjustmentRule[]? _rules;

    internal override TimeSpan? OffsetRange(long ticks, out long end)
    {
        // GetAdjustmentRules copies the array. Share only immutable rules,
        // never the reader position or offsets, between enumerations.
        var rules = Volatile.Read(ref _rules) ?? LazyInitializer.EnsureInitialized(ref _rules, Zone.GetAdjustmentRules);
        if (rules.Length == 0)
        {
            end = long.MaxValue;
            return Zone.BaseUtcOffset;
        }

        // TimeZoneInfo exposes dates, not exact UTC intervals. Exclude the
        // boundary day and adjacent days (UTC offsets are within ±14 hours).
        // Also fence off year changes for rules spanning New Year.
        const long day = TimeSpan.TicksPerDay;
        int year = new DateTime(ticks).Year;
        long first = new DateTime(year, 1, 1).Ticks;
        long next = first + (DateTime.IsLeapYear(year) ? 366 : 365) * day;
        long limit = next;
        long directUntil = 0;
        Guard(first);
        Guard(next - day);
        foreach (var rule in rules)
        {
            if (rule.DateEnd.Ticks < first) continue;
            if (rule.DateStart.Ticks >= next) break;
            Guard(rule.DateStart.Ticks);
            Guard(rule.DateEnd.Ticks);
            GuardTransition(rule.DaylightTransitionStart);
            GuardTransition(rule.DaylightTransitionEnd);
        }
        end = directUntil > ticks ? directUntil : limit;
        return directUntil > ticks ? null : GetOffset(new(ticks, TimeSpan.Zero));

        void Guard(long date)
        {
            if (ticks < date - day)
                limit = Math.Min(limit, date - day);
            else if (ticks < date + 2 * day)
                directUntil = Math.Max(directUntil, date + 2 * day);
        }

        void GuardTransition(TimeZoneInfo.TransitionTime transition)
        {
            int month = transition.Month;
            if (month == 0) return;
            int days = DateTime.DaysInMonth(year, month);
            int date = Math.Min(transition.Day, days);
            if (!transition.IsFixedDateRule)
            {
                var start = new DateTime(year, month, 1);
                date = 1 + (transition.DayOfWeek - start.DayOfWeek + 7) % 7 + 7 * (transition.Week - 1);
                if (date > days) date -= 7;
            }
            Guard(new DateTime(year, month, date).Ticks);
        }
    }
}
