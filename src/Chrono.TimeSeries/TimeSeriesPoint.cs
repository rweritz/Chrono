namespace Chrono;

public readonly record struct TimeSeriesPoint<T>(DateTimeOffset Timestamp, T Value);
