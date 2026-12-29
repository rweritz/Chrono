using System.Runtime.CompilerServices;
using NodaTime;

namespace Chrono.TimeSeries.NodaTime;

internal static class InstantConversion
{
    // ToUnixTimeTicks would silently round sub-tick instants. NodaTime returns
    // floor seconds and a nonnegative remainder even before the Unix epoch.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static long ToUtcTicks(in Instant instant)
    {
        var (seconds, nanos) = instant.ToUnixTimeSecondsAndNanoseconds();
        long ticks = DateTime.UnixEpoch.Ticks + seconds * TimeSpan.TicksPerSecond;
        if (nanos == 0 && ticks >= 0)
            return ticks;
        if (ticks < 0 || nanos % NodaConstants.NanosecondsPerTick != 0)
            throw new ArgumentOutOfRangeException(nameof(instant),
                "Chrono requires UTC years 1 through 9999 and exact 100-nanosecond ticks.");
        // Instant.MaxValue is in the last second of year 9999.
        return ticks + nanos / NodaConstants.NanosecondsPerTick;
    }

    internal static DateTimeOffset ToNative(Instant instant) => new(ToUtcTicks(instant), TimeSpan.Zero);

    internal static Instant FromUtcTicks(long ticks) => Instant.FromUnixTimeTicks(ticks - DateTime.UnixEpoch.Ticks);

    internal static Instant ToInstant(DateTimeOffset timestamp) => Instant.FromDateTimeOffset(timestamp);
}
