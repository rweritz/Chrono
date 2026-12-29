using System.Collections;
using System.Numerics;
using NodaTime;
using static Chrono.TimeSeries.NodaTime.InstantConversion;

namespace Chrono.TimeSeries.NodaTime;

/// <summary>Numeric observations at absolute instants with 100-nanosecond precision.</summary>
public sealed class NodaTimeSeries<T> : IReadOnlyNodaTimeSeries<T>, IEnumerable<NodaTimeSeriesPoint<T>>
    where T : struct, INumber<T>
{
    internal NodaTimeSeries(TimeSeries<T> source) => Source = source;

    internal TimeSeries<T> Source { get; }

    /// <summary>Creates a series with strict alignment. NonStandard selects irregular storage.</summary>
    public static NodaTimeSeries<T> Create(Granularity period, TimeSeriesProfile profile = TimeSeriesProfile.Performance,
        int capacity = 0) => new(TimeSeries<T>.Create(period, profile, capacity));

    /// <summary>Creates an empty series using the supplied alignment, profile and capacity hint.</summary>
    public static NodaTimeSeries<T> Create(Granularity period, TimeSeriesOptions options) =>
        new(TimeSeries<T>.Create(period, options));

    /// <summary>Creates a series of exact instants without grid alignment.</summary>
    public static NodaTimeSeries<T> CreateIrregular(int capacity = 0) => new(TimeSeries<T>.CreateIrregular(capacity));

    /// <inheritdoc/>
    public Granularity Period => Source.Period;
    /// <inheritdoc/>
    public AlignMode AlignMode => Source.AlignMode;
    /// <inheritdoc/>
    public TimeSeriesProfile Profile => Source.Profile;
    /// <inheritdoc/>
    public string? CalendarId => Source.CalendarId;
    /// <inheritdoc/>
    public string? CalendarVersion => Source.CalendarVersion;
    /// <inheritdoc/>
    public int Count => Source.Count;
    /// <inheritdoc/>
    public Instant MinDate => FromUtcTicks(Source.MinUtcTicks);
    /// <inheritdoc/>
    public Instant MaxDate => FromUtcTicks(Source.MaxUtcTicks);

    /// <inheritdoc/>
    public T this[Instant timestamp]
    {
        get => Source.GetAtTicks(ToUtcTicks(timestamp));
        set => Set(timestamp, value);
    }

    /// <inheritdoc/>
    public bool TryGetValue(Instant timestamp, out T value) => Source.TryGetAtTicks(ToUtcTicks(timestamp), out value);

    /// <summary>Inserts or replaces one observation.</summary>
    public void Set(Instant timestamp, T value) => Source.SetAtTicks(ToUtcTicks(timestamp), value);

    /// <summary>Assigns every grid slot in the half-open interval.</summary>
    public void SetSegment(Instant startInclusive, Instant endExclusive, T value) =>
        Source.SetSegmentAtTicks(ToUtcTicks(startInclusive), ToUtcTicks(endExclusive), value);

    /// <summary>Deletes an observation and returns whether it existed.</summary>
    public bool Remove(Instant timestamp) => Source.RemoveAtTicks(ToUtcTicks(timestamp));

    /// <summary>Deletes observations in the half-open interval.</summary>
    public void RemoveSegment(Instant startInclusive, Instant endExclusive) =>
        Source.RemoveSegmentAtTicks(ToUtcTicks(startInclusive), ToUtcTicks(endExclusive));

    /// <summary>Removes all observations, leaving the series ready for reuse.</summary>
    public void Clear() => Source.Clear();

    /// <summary>Repacks adaptive blocks or trims unused irregular capacity.</summary>
    public void Optimize() => Source.Optimize();

    /// <summary>Reports storage utilization without changing observations.</summary>
    public TimeSeriesStatistics GetStatistics() => Source.GetStatistics();

    /// <inheritdoc/>
    public IEnumerable<NodaTimeSeriesPoint<T>> GetPoints() => GetPoints(Source);

    internal static IEnumerable<NodaTimeSeriesPoint<T>> GetPoints(TimeSeries<T> source)
    {
        foreach (var (ticks, value) in source.GetTickPoints())
            yield return new(FromUtcTicks(ticks), value);
    }

    /// <summary>Enumerates maximal constant runs on a regular grid, ending at each gap.</summary>
    public IEnumerable<NodaTimeSeriesRun<T>> GetRuns() => ConvertRuns(Source.GetRuns());

    private static IEnumerable<NodaTimeSeriesRun<T>> ConvertRuns(IEnumerable<TimeSeriesRun<T>> runs)
    {
        foreach (var run in runs)
            yield return new(ToInstant(run.StartInclusive), run.EndExclusive is { } end ? ToInstant(end) : null, run.Value);
    }

    /// <summary>Enumerates observations in ascending order.</summary>
    public IEnumerator<NodaTimeSeriesPoint<T>> GetEnumerator() => GetPoints().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Adds corresponding values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator +(NodaTimeSeries<T> left, NodaTimeSeries<T> right) =>
        NodaTimeSeriesMath.Add(left, right);

    /// <summary>Adds a scalar to each observation, preserving gaps.</summary>
    public static NodaTimeSeries<T> operator +(NodaTimeSeries<T> source, T scalar) =>
        NodaTimeSeriesMath.Add(source, scalar);

    /// <summary>Subtracts corresponding values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator -(NodaTimeSeries<T> left, NodaTimeSeries<T> right) =>
        NodaTimeSeriesMath.Subtract(left, right);

    /// <summary>Subtracts a scalar from each observation, preserving gaps.</summary>
    public static NodaTimeSeries<T> operator -(NodaTimeSeries<T> source, T scalar) =>
        NodaTimeSeriesMath.Subtract(source, scalar);

    /// <summary>Multiplies corresponding values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator *(NodaTimeSeries<T> left, NodaTimeSeries<T> right) =>
        NodaTimeSeriesMath.Multiply(left, right);

    /// <summary>Multiplies each observation by a scalar, preserving gaps.</summary>
    public static NodaTimeSeries<T> operator *(NodaTimeSeries<T> source, T scalar) =>
        NodaTimeSeriesMath.Multiply(source, scalar);

    /// <summary>Divides corresponding values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator /(NodaTimeSeries<T> left, NodaTimeSeries<T> right) =>
        NodaTimeSeriesMath.Divide(left, right);

    /// <summary>Divides each observation by a scalar, preserving gaps.</summary>
    public static NodaTimeSeries<T> operator /(NodaTimeSeries<T> source, T scalar) =>
        NodaTimeSeriesMath.Divide(source, scalar);
}
