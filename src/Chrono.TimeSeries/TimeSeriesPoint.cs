namespace Chrono.TimeSeries;

/// <summary>One observation with the offset selected by the native enumeration.</summary>
public readonly record struct TimeSeriesPoint<T>(DateTimeOffset Timestamp, T Value);
