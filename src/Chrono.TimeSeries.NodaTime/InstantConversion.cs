using NodaTime;

namespace Chrono.TimeSeries.NodaTime;

internal static class InstantConversion
{
    internal static DateTimeOffset ToNative(Instant instant)
    {
        // Instant.ToDateTimeOffset silently drops fractional ticks. Check before
        // converting, including before any truncating grid alignment.
        var elapsed = instant - NodaConstants.BclEpoch;
        if (elapsed < Duration.Zero || elapsed.NanosecondOfDay % NodaConstants.NanosecondsPerTick != 0)
            throw new ArgumentOutOfRangeException(nameof(instant),
                "Chrono requires UTC years 1 through 9999 and exact 100-nanosecond ticks.");
        return new DateTimeOffset(elapsed.BclCompatibleTicks, TimeSpan.Zero);
    }

    internal static Instant ToInstant(DateTimeOffset timestamp) => Instant.FromDateTimeOffset(timestamp);
}
