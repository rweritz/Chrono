namespace Aion;

/// <summary>One observation with the offset selected by the point reader.</summary>
public readonly record struct TimeSeriesPoint<T>(DateTimeOffset Timestamp, T Value);
