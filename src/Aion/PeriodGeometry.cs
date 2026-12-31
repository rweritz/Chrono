using System.Runtime.CompilerServices;

namespace Aion;

/// <summary>
/// Defines the canonical UTC geometry shared by every standard period.
/// </summary>
internal static class PeriodGeometry
{
    private const int _epochYear = 1970;
    private static readonly long _unixEpochUtcTicks = DateTimeOffset.UnixEpoch.UtcTicks;
    private static readonly long _mondayEpochUtcTicks =
        new DateTimeOffset(1970, 1, 5, 0, 0, 0, TimeSpan.Zero).UtcTicks;

    public static bool TryGetFixedTicks(Granularity period, out long ticks)
    {
        switch (period)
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

    public static bool IsAligned(DateTimeOffset timestamp, Granularity period)
    {
        if (period == Granularity.NonStandard)
            return true;

        if (TryGetFixedTicks(period, out var ticks))
        {
            var delta = timestamp.UtcTicks - GetAnchorUtcTicks(period);
            Math.DivRem(delta, ticks, out var remainder);
            return remainder == 0;
        }

        if (!TryGetCalendarMonths(period, out var monthsPerSlot))
            return false;

        var utc = timestamp.ToUniversalTime();
        var month = MonthsSinceEpoch(utc);
        return utc.Day == 1 && IsMidnight(utc) && month % monthsPerSlot == 0;
    }

    private static void ThrowMisaligned(long timestamp, Granularity period, string parameterName) =>
        throw new ArgumentException(
            $"Timestamp {new DateTimeOffset(timestamp, TimeSpan.Zero):O} is not aligned to the canonical UTC grid for {period}.",
            parameterName);

    /// <summary>Cached UTC addressing for a series with a single period.</summary>
    internal readonly struct SlotGrid
    {
        private readonly long _ticks;
        private readonly long _origin;
        private readonly int _months;

        public SlotGrid(Granularity period)
        {
            Period = period;
            if (TryGetFixedTicks(period, out _ticks))
                _origin = GetAnchorUtcTicks(period);
            else if (!TryGetCalendarMonths(period, out _months))
                throw new NotSupportedException($"Period {period} does not have canonical slots.");
        }

        public Granularity Period { get; }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public long ToSlot(DateTimeOffset timestamp) => ToSlot(timestamp.UtcTicks);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public long ToSlot(long utcTicks) => _ticks != 0
            ? FixedPeriodIndex(utcTicks, Period, _origin, _ticks)
            : CalendarSlotIndex(utcTicks, Period, _months);

        // Aggregation and run limits need the containing slot even between grid lines.
        public long FloorSlot(DateTimeOffset timestamp) => _ticks != 0
            ? DivideWithPositiveRemainder(timestamp.UtcTicks - _origin, _ticks).Quotient
            : DivideWithPositiveRemainder(MonthsSinceEpoch(timestamp.ToUniversalTime()), _months).Quotient;

        public long UtcTicksFromSlot(long slot) => _ticks != 0
            ? checked(_origin + slot * _ticks)
            : CalendarTicksFromSlot(slot, _months);
    }

    public static long ToSlot(DateTimeOffset timestamp, Granularity period) =>
        new SlotGrid(period).ToSlot(timestamp);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long FixedPeriodIndex(long timestamp, Granularity period, long origin, long ticks)
    {
        var slot = Math.DivRem(timestamp - origin, ticks, out var remainder);
        if (remainder != 0)
            ThrowMisaligned(timestamp, period, nameof(timestamp));
        return slot;
    }

    private static long CalendarSlotIndex(long timestamp, Granularity period, int months)
    {
        var utc = new DateTime(timestamp, DateTimeKind.Utc);
        var month = (utc.Year - _epochYear) * 12 + utc.Month - 1;
        var slot = Math.DivRem(month, months, out var remainder);
        if (remainder != 0 || utc.Day != 1 || utc.TimeOfDay != TimeSpan.Zero)
            ThrowMisaligned(timestamp, period, nameof(timestamp));

        return slot;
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

    public static DateTimeOffset FromSlot(long slot, Granularity period)
    {
        if (period == Granularity.NonStandard)
            throw new NotSupportedException($"Period {period} does not have canonical slots.");

        if (TryGetFixedTicks(period, out var ticks))
        {
            var utcTicks = checked(GetAnchorUtcTicks(period) + checked(slot * ticks));
            return new DateTimeOffset(utcTicks, TimeSpan.Zero);
        }

        if (!TryGetCalendarMonths(period, out var monthsPerSlot))
            throw new NotSupportedException($"Period {period} does not have canonical slots.");

        return new DateTimeOffset(CalendarTicksFromSlot(slot, monthsPerSlot), TimeSpan.Zero);
    }

    // UTC tick zero is Monday at midnight, aligned to every supported fixed grid.
    public static long FloorFixedTicks(long utcTicks, long ticksPerBucket) =>
        utcTicks - utcTicks % ticksPerBucket;

    public static DateTimeOffset FloorToBucket(DateTimeOffset timestamp, Granularity period)
    {
        if (period == Granularity.NonStandard)
            throw new NotSupportedException($"Period {period} does not have canonical buckets.");

        if (TryGetFixedTicks(period, out var ticks))
            return new DateTimeOffset(FloorFixedTicks(timestamp.UtcTicks, ticks), TimeSpan.Zero);

        if (!TryGetCalendarMonths(period, out var monthsPerSlot))
            throw new NotSupportedException($"Period {period} does not have canonical buckets.");

        var calendarMonth = MonthsSinceEpoch(timestamp.ToUniversalTime());
        var (calendarSlot, _) = DivideWithPositiveRemainder(calendarMonth, monthsPerSlot);
        return new DateTimeOffset(CalendarTicksFromSlot(calendarSlot, monthsPerSlot), TimeSpan.Zero);
    }

    public static DateTimeOffset AddPeriods(DateTimeOffset timestamp, Granularity period, long count = 1)
    {
        var slot = ToSlot(timestamp, period);
        return FromSlot(checked(slot + count), period);
    }

    private static long GetAnchorUtcTicks(Granularity period) =>
        period == Granularity.Week ? _mondayEpochUtcTicks : _unixEpochUtcTicks;

    private static bool TryGetCalendarMonths(Granularity period, out int monthsPerSlot)
    {
        monthsPerSlot = period switch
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
