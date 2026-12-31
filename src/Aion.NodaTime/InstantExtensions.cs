using NodaTime;

namespace Aion.NodaTime;

/// <summary>UTC grid operations on instants.</summary>
public static class InstantExtensions
{
    /// <summary>Checks alignment to the canonical UTC grid, ignoring local calendar rules.
    /// <see cref="Granularity.NonStandard"/> accepts every representable instant.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The instant is outside UTC years 1 through 9999
    /// or cannot be represented in whole 100-nanosecond ticks.</exception>
    public static bool IsAligned(Instant timestamp, Granularity granularity) =>
        GranularityGrid.IsAligned(InstantConversion.ToNative(timestamp), granularity);

    /// <summary>Returns the greatest canonical UTC slot start at or before the instant.
    /// This operation ignores local calendar rules.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The instant is outside UTC years 1 through 9999
    /// or cannot be represented in whole 100-nanosecond ticks.</exception>
    /// <exception cref="NotSupportedException">The granularity has no canonical grid, including NonStandard.</exception>
    public static Instant FloorTo(this Instant timestamp, Granularity granularity) =>
        InstantConversion.ToInstant(InstantConversion.ToNative(timestamp).FloorTo(granularity));

    /// <summary>Moves an aligned instant by a signed number of canonical UTC intervals,
    /// ignoring local calendar rules.</summary>
    /// <exception cref="ArgumentException">The instant is not aligned to the grid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The input or result is outside UTC years
    /// 1 through 9999, or the input does not have whole 100-nanosecond tick precision.</exception>
    /// <exception cref="NotSupportedException">The granularity has no canonical grid, including NonStandard.</exception>
    /// <exception cref="OverflowException">The interval arithmetic overflowed.</exception>
    public static Instant AddIntervals(Instant timestamp, Granularity granularity, long count = 1) =>
        InstantConversion.ToInstant(GranularityGrid.AddIntervals(InstantConversion.ToNative(timestamp), granularity, count));
}
