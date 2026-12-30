namespace Aion;

public readonly record struct TimeSeriesPoint<T>(DateTimeOffset Timestamp, T Value);
