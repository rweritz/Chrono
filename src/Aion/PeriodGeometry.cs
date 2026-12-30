using System.Runtime.CompilerServices;

namespace Aion;

/// <summary>
/// Defines the canonical UTC geometry shared by every standard granularity.
/// </summary>
internal static class PeriodGeometry
{
    private const int _epochYear = 1970;
    private static readonly long _unixEpochUtcTicks = DateTimeOffset.UnixEpoch.UtcTicks;
    private static readonly long _mondayEpochUtcTicks =
        new DateTimeOffset(1970, 1, 5, 0, 0, 0, TimeSpan.Zero).UtcTicks;

    public static bool TryGetFixedTicks(Granularity granularity, out long ticks)
    {
        switch (granularity)
        {
            case Granularity.FiveMinutes:
                ticks = TimeSpan.TicksPerMinute * 5;
                return true;
            case Granularity.QuaterHour:
                ticks = TimeSpan.TicksPerMinute * 15;
                return true;
            case Granularity.HalfHour:
                ticks = TimeSpan.TicksPerMinute * 30;
                return true;
            case Granularity.Hour:
                ticks = TimeSpan.TicksPerHour;
                return true;
            case Granularity.HalfDay:
                ticks = TimeSpan.TicksPerHour * 12;
                return true;
            case Granularity.Day:
                ticks = TimeSpan.TicksPerDay;
                return true;
            case Granularity.Week:
                ticks = TimeSpan.TicksPerDay * 7;
                return true;
            default:
                ticks = 0;
                return false;
        }
    }

    public static bool IsAligned(DateTimeOffset timestamp, Granularity granularity)
    {
        if (granularity == Granularity.NonStandard)
            return true;

        if (TryGetFixedTicks(granularity, out var ticks))
        {
            var delta = timestamp.UtcTicks - GetAnchorUtcTicks(granularity);
            Math.DivRem(delta, ticks, out var remainder);
            return remainder == 0;
        }

        if (!TryGetCalendarMonths(granularity, out var monthsPerSlot))
            return false;

        var utc = timestamp.ToUniversalTime();
        var month = MonthsSinceEpoch(utc);
        return utc.Day == 1 && IsMidnight(utc) && month % monthsPerSlot == 0;
    }

    private static void ThrowMisaligned(long timestamp, Granularity granularity, string parameterName) =>
        throw new ArgumentException(
            $"Timestamp {new DateTimeOffset(timestamp, TimeSpan.Zero):O} is not aligned to the canonical UTC grid for {granularity}.",
            parameterName);

    /// <summary>Cached UTC addressing for a series with a single granularity and alignment mode.</summary>
    internal readonly struct SlotGrid
    {
        private readonly long _ticks;
        private readonly long _origin;
        private readonly int _months;

        public SlotGrid(Granularity granularity, AlignMode alignMode)
        {
            Granularity = granularity;
            AlignMode = alignMode;
            if (TryGetFixedTicks(granularity, out _ticks))
                _origin = GetAnchorUtcTicks(granularity);
            else if (!TryGetCalendarMonths(granularity, out _months))
                throw new NotSupportedException($"Granularity {granularity} does not have canonical slots.");
        }

        public Granularity Granularity { get; }
        public AlignMode AlignMode { get; }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public long ToSlot(DateTimeOffset timestamp) => ToSlot(timestamp.UtcTicks);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public long ToSlot(long utcTicks) => _ticks != 0
            ? FixedPeriodIndex(utcTicks, Granularity, AlignMode, _origin, _ticks)
            : CalendarSlotIndex(utcTicks, Granularity, AlignMode, _months);

        public long UtcTicksFromSlot(long slot) => _ticks != 0
            ? checked(_origin + slot * _ticks)
            : CalendarTicksFromSlot(slot, _months);
    }

    public static long ToSlot(DateTimeOffset timestamp, Granularity granularity)
    {
        if (TryGetFixedTicks(granularity, out var ticks))
            return FixedPeriodIndex(timestamp.UtcTicks, granularity, AlignMode.Strict, GetAnchorUtcTicks(granularity), ticks);

        if (TryGetCalendarMonths(granularity, out var months))
            return CalendarSlotIndex(timestamp.UtcTicks, granularity, AlignMode.Strict, months);

        throw new NotSupportedException($"Granularity {granularity} does not have canonical slots.");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long FixedPeriodIndex(long timestamp, Granularity granularity, AlignMode mode, long origin, long ticks)
    {
        var slot = Math.DivRem(timestamp - origin, ticks, out var remainder);
        if (remainder == 0)
            return slot;
        if (mode != AlignMode.Truncate)
            ThrowMisaligned(timestamp, granularity, nameof(timestamp));

        // Integer division rounds toward zero. Truncation needs the earlier boundary.
        return remainder < 0 ? slot - 1 : slot;
    }

    private static long CalendarSlotIndex(long timestamp, Granularity granularity, AlignMode mode, int months)
    {
        var utc = new DateTime(timestamp, DateTimeKind.Utc);
        var month = (utc.Year - _epochYear) * 12 + utc.Month - 1;
        var slot = Math.DivRem(month, months, out var remainder);
        if (mode != AlignMode.Truncate &&
            (remainder != 0 || utc.Day != 1 || utc.TimeOfDay != TimeSpan.Zero))
            ThrowMisaligned(timestamp, granularity, nameof(timestamp));

        return remainder < 0 ? slot - 1 : slot;
    }

    // Express target slot zero in source slots. Weeks start on Monday, four
    // days after the Unix epoch used by shorter periods. All calendar grids
    // share January 1970 as their origin.
    public static bool TryGetSlotGrouping(Granularity source, Granularity target, out int factor, out long targetOrigin)
    {
        targetOrigin = 0;
        if (TryGetFixedTicks(source, out var step) && TryGetFixedTicks(target, out var width) && width % step == 0)
        {
            factor = checked((int)(width / step));
            targetOrigin = (GetAnchorUtcTicks(target) - GetAnchorUtcTicks(source)) / step;
            return true;
        }

        if (TryGetCalendarMonths(source, out var months) && TryGetCalendarMonths(target, out var span) && span % months == 0)
        {
            factor = span / months;
            return true;
        }

        factor = 0;
        return false;
    }

    public static DateTimeOffset FromSlot(long slot, Granularity granularity)
    {
        if (granularity == Granularity.NonStandard)
            throw new NotSupportedException($"Granularity {granularity} does not have canonical slots.");

        if (TryGetFixedTicks(granularity, out var ticks))
        {
            var utcTicks = checked(GetAnchorUtcTicks(granularity) + checked(slot * ticks));
            return new DateTimeOffset(utcTicks, TimeSpan.Zero);
        }

        if (!TryGetCalendarMonths(granularity, out var monthsPerSlot))
            throw new NotSupportedException($"Granularity {granularity} does not have canonical slots.");

        return new DateTimeOffset(CalendarTicksFromSlot(slot, monthsPerSlot), TimeSpan.Zero);
    }

    // UTC tick zero is Monday at midnight, aligned to every supported fixed grid.
    public static long FloorFixedTicks(long utcTicks, long ticksPerBucket) =>
        utcTicks - utcTicks % ticksPerBucket;

    public static DateTimeOffset FloorToBucket(DateTimeOffset timestamp, Granularity granularity)
    {
        if (granularity == Granularity.NonStandard)
            throw new NotSupportedException($"Granularity {granularity} does not have canonical buckets.");

        if (TryGetFixedTicks(granularity, out var ticks))
            return new DateTimeOffset(FloorFixedTicks(timestamp.UtcTicks, ticks), TimeSpan.Zero);

        if (!TryGetCalendarMonths(granularity, out var monthsPerSlot))
            throw new NotSupportedException($"Granularity {granularity} does not have canonical buckets.");

        var calendarMonth = MonthsSinceEpoch(timestamp.ToUniversalTime());
        var (calendarSlot, _) = DivideWithPositiveRemainder(calendarMonth, monthsPerSlot);
        return new DateTimeOffset(CalendarTicksFromSlot(calendarSlot, monthsPerSlot), TimeSpan.Zero);
    }

    public static DateTimeOffset AddPeriods(DateTimeOffset timestamp, Granularity granularity, long count = 1)
    {
        var slot = ToSlot(timestamp, granularity);
        return FromSlot(checked(slot + count), granularity);
    }

    private static long GetAnchorUtcTicks(Granularity granularity) =>
        granularity == Granularity.Week ? _mondayEpochUtcTicks : _unixEpochUtcTicks;

    private static bool TryGetCalendarMonths(Granularity granularity, out int monthsPerSlot)
    {
        monthsPerSlot = granularity switch
        {
            Granularity.Month => 1,
            Granularity.QuaterYear => 3,
            Granularity.HalfYear => 6,
            Granularity.Year => 12,
            _ => 0
        };

        return monthsPerSlot != 0;
    }

    private static long CalendarTicksFromSlot(long slot, int monthsPerSlot)
    {
        var month = checked(slot * monthsPerSlot);
        var (yearOffset, monthOffset) = DivideWithPositiveRemainder(month, 12);
        var year = checked(_epochYear + checked((int)yearOffset));
        return new DateTime(year, checked((int)monthOffset + 1), 1).Ticks;
    }

    private static long MonthsSinceEpoch(DateTimeOffset utc) =>
        checked((utc.Year - _epochYear) * 12L + utc.Month - 1);

    private static (long Quotient, long Remainder) DivideWithPositiveRemainder(long value, long divisor)
    {
        var quotient = Math.DivRem(value, divisor, out var remainder);
        if (remainder < 0)
        {
            remainder += divisor;
            quotient--;
        }

        return (quotient, remainder);
    }

    private static bool IsMidnight(DateTimeOffset timestamp) => timestamp.TimeOfDay == TimeSpan.Zero;
}
