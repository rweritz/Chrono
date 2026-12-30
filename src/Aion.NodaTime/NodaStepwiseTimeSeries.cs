using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using global::NodaTime;
using static Aion.NodaTime.InstantConversion;

namespace Aion.NodaTime;

/// <summary>A nonempty inclusive range with a value at every aligned instant.</summary>
public interface IReadOnlyNodaStepwiseTimeSeries<T> : IReadOnlyNodaTimeSeries<T> where T : struct, INumber<T>
{
    /// <summary>First covered slot, inclusive.</summary>
    Instant LogicalRangeStart { get; }
    /// <summary>Last covered slot, inclusive.</summary>
    Instant LogicalRangeEnd { get; }
    /// <summary>Number of covered slots, equal to Count.</summary>
    int LogicalSlotCount { get; }
    /// <summary>Number of run starts plus the end marker if it is not already a run start.</summary>
    int ChangePointCount { get; }
    /// <summary>Enumerates changes in order, always including both endpoints.</summary>
    IEnumerable<NodaTimeSeriesPoint<T>> GetChangePoints();
}

/// <summary>Contiguous coverage on a regular grid, with inclusive bounds and no gap-producing operations.</summary>
public sealed partial class NodaStepwiseTimeSeries<T> : IReadOnlyNodaStepwiseTimeSeries<T>, IEnumerable<NodaTimeSeriesPoint<T>>
    where T : struct, INumber<T>
{
    internal StepwiseTimeSeries<T> Source { get; }

    /// <summary>Fills the inclusive logical range with the initial value on the specified UTC grid.</summary>
    public NodaStepwiseTimeSeries(Granularity granularity, Instant logicalRangeStart, Instant logicalRangeEnd,
        T initialValue, AlignMode alignMode = AlignMode.Strict)
        : this(new StepwiseTimeSeries<T>(granularity, ToUtcTicks(logicalRangeStart), ToUtcTicks(logicalRangeEnd), initialValue, alignMode)) { }

    /// <summary>Fills the inclusive range using elapsed UTC slots through the hour and strict local boundaries thereafter.</summary>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public NodaStepwiseTimeSeries(Granularity granularity, Instant logicalRangeStart, Instant logicalRangeEnd,
        T initialValue, AlignMode alignMode = AlignMode.Strict, DateTimeZone? timeZone = null)
        : this(new StepwiseTimeSeries<T>(granularity, ToUtcTicks(logicalRangeStart), ToUtcTicks(logicalRangeEnd),
            initialValue, alignMode, NodaCalendar.For(timeZone))) { }

    internal NodaStepwiseTimeSeries(StepwiseTimeSeries<T> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Source = source;
    }

    /// <summary>Copies a regular, nonempty series without gaps into an independent bounded series.</summary>
    public static bool TryCreate(NodaTimeSeries<T> source, [NotNullWhen(true)] out NodaStepwiseTimeSeries<T>? result)
    {
        ArgumentNullException.ThrowIfNull(source);
        result = StepwiseTimeSeries<T>.TryCreate(source.Source, out var bounded) ? new(bounded) : null;
        return result is not null;
    }

    /// <inheritdoc/>
    public Granularity Granularity => Source.Granularity;
    /// <inheritdoc/>
    public AlignMode AlignMode => Source.AlignMode;
    /// <inheritdoc/>
    public TimeSeriesProfile Profile => Source.Profile;
    /// <inheritdoc/>
    public DateTimeZone? TimeZone => NodaCalendar.ZoneFor(Source.Storage.Calendar);
    /// <inheritdoc/>
    public string? CalendarId => Source.CalendarId;
    /// <inheritdoc/>
    public string? CalendarVersion => Source.CalendarVersion;
    /// <inheritdoc/>
    public int Count => Source.Count;
    /// <inheritdoc/>
    public Instant MinDate => FromUtcTicks(Source.Storage.MinUtcTicks);
    /// <inheritdoc/>
    public Instant MaxDate => FromUtcTicks(Source.Storage.MaxUtcTicks);
    /// <inheritdoc/>
    public Instant LogicalRangeStart => MinDate;
    /// <inheritdoc/>
    public Instant LogicalRangeEnd => MaxDate;
    /// <inheritdoc/>
    public int LogicalSlotCount => Count;
    /// <inheritdoc/>
    public int ChangePointCount => Source.ChangePointCount;
    /// <inheritdoc/>
    public T this[Instant timestamp]
    {
        get => Source.Storage.GetAtTicks(ToUtcTicks(timestamp));
        set => Set(timestamp, value);
    }

    /// <inheritdoc/>
    public bool TryGetValue(Instant timestamp, out T value) => Source.Storage.TryGetAtTicks(ToUtcTicks(timestamp), out value);

    /// <summary>Assigns a single slot, allowing contiguous expansion on either side.</summary>
    public void Set(Instant timestamp, T value) => Source.SetAtTicks(ToUtcTicks(timestamp), value);

    /// <summary>Assigns a half-open interval, allowing contiguous expansion on either side.</summary>
    public void SetSegment(Instant startInclusive, Instant endExclusive, T value) =>
        Source.SetSegmentAtTicks(ToUtcTicks(startInclusive), ToUtcTicks(endExclusive), value);

    /// <summary>Restores the initial value over the entire current range, retaining any expansions.</summary>
    public void Clear() => Source.Clear();

    /// <inheritdoc/>
    public IEnumerable<NodaTimeSeriesPoint<T>> GetPoints() => NodaTimeSeries<T>.GetPoints(Source.Storage);

    /// <inheritdoc/>
    public IEnumerable<ZonedTimeSeriesPoint<T>> GetZonedPoints() => NodaTimeSeries<T>.GetZonedPoints(Source.Storage);

    /// <inheritdoc/>
    public IEnumerable<T> GetValues() => Source.Storage.GetValues();

    /// <summary>Enumerates maximal constant runs.</summary>
    public IEnumerable<NodaTimeSeriesRun<T>> GetRuns() => new NodaTimeSeries<T>(Source.Storage).GetRuns();

    /// <inheritdoc/>
    public IEnumerable<NodaTimeSeriesPoint<T>> GetChangePoints()
    {
        foreach (var point in Source.GetUtcChangePoints())
            yield return new(ToInstant(point.Timestamp), point.Value);
    }

    /// <inheritdoc/>
    public IEnumerator<NodaTimeSeriesPoint<T>> GetEnumerator() => GetPoints().GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
