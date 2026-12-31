namespace Aion.EntityFrameworkCore.PostgreSQL;

internal static class SeriesCalendarStorage
{
    public static string? GetPersistableZone(SeriesCalendar? calendar)
    {
        if (calendar is null)
            return null;
        if (calendar is not NativeCalendar native)
            throw new NotSupportedException("PostgreSQL series storage requires a native TimeZoneInfo calendar.");
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(native.Id, out var zone) || !zone.HasSameRules(native.Zone))
            throw new NotSupportedException($"Time zone '{native.Id}' must match an installed system time zone to be stored by ID.");
        return native.Id;
    }

    public static NativeCalendar? RestoreZone(string? id) =>
        id is null ? null : new NativeCalendar(TimeZoneInfo.FindSystemTimeZoneById(id));

    public static void ValidateLayout(SeriesStorage layout, Granularity granularity, string? timeZoneId)
    {
        if (layout == SeriesStorage.Chunks &&
            (granularity == Granularity.NonStandard || (timeZoneId is not null && granularity >= Granularity.HalfDay)))
            throw new NotSupportedException("Irregular series and zoned series from half-days onward require SeriesStorage.Points.");
    }

    public static void ValidatePrecision(DateTimeOffset timestamp, string parameter)
    {
        if (timestamp.UtcTicks % 10 != 0)
            throw new ArgumentException($"Timestamp {timestamp:O} is finer than PostgreSQL microsecond precision.", parameter);
    }
}
