using NodaTime;

namespace Aion.NodaTime;

/// <summary>UTC grid operations on instants.</summary>
public static class InstantExtensions
{
    /// <summary>Returns the greatest canonical UTC slot start at or before the instant.
    /// This operation ignores local calendar rules.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The instant is outside UTC years 1 through 9999
    /// or cannot be represented in whole 100-nanosecond ticks.</exception>
    /// <exception cref="NotSupportedException">The granularity has no canonical grid, including NonStandard.</exception>
    public static Instant FloorTo(this Instant timestamp, Granularity granularity) =>
        InstantConversion.ToInstant(InstantConversion.ToNative(timestamp).FloorTo(granularity));
}
