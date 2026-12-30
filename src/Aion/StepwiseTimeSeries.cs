using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Aion;

/// <summary>A nonempty inclusive range with a value at every aligned slot.</summary>
public interface IReadOnlyStepwiseTimeSeries<T> : IReadOnlyTimeSeries<T> where T : struct, INumber<T>
{
    /// <summary>First covered slot, inclusive, with the series offset at that instant.</summary>
    /// <exception cref="ArgumentException">The local timestamp cannot be represented exactly.</exception>
    DateTimeOffset LogicalRangeStart { get; }
    /// <summary>Last covered slot, inclusive, with the series offset at that instant.</summary>
    /// <exception cref="ArgumentException">The local timestamp cannot be represented exactly.</exception>
    DateTimeOffset LogicalRangeEnd { get; }
    /// <summary>Number of covered slots, equal to Count.</summary>
    int LogicalSlotCount { get; }
    /// <summary>Number of run starts plus the end marker if it is not already a run start.</summary>
    int ChangePointCount { get; }
    /// <summary>Enumerates changes in instant order with each local offset, including both endpoints.</summary>
    /// <exception cref="ArgumentException">A local change-point cannot be represented exactly.</exception>
    IEnumerable<TimeSeriesPoint<T>> GetChangePoints();
}

/// <summary>
/// A contiguous series backed by the same compressed slots as a regular series.
/// Only writes that overlap or touch the current range are allowed. There is no removal operation.
/// </summary>
public sealed partial class StepwiseTimeSeries<T> : IReadOnlyStepwiseTimeSeries<T>, IEnumerable<TimeSeriesPoint<T>>
    where T : struct, INumber<T>
{
    internal TimeSeries<T> Storage { get; }
    private readonly T _initialValue;

    /// <summary>Fills the inclusive logical range with the initial value on the specified UTC grid.</summary>
    public StepwiseTimeSeries(Granularity granularity, DateTimeOffset logicalRangeStart, DateTimeOffset logicalRangeEnd,
        T initialValue, AlignMode alignMode = AlignMode.Strict)
        : this(granularity, logicalRangeStart.UtcTicks, logicalRangeEnd.UtcTicks, initialValue, alignMode) { }

    /// <summary>Fills the inclusive range using elapsed UTC slots through the hour and strict local boundaries thereafter.</summary>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public StepwiseTimeSeries(Granularity granularity, DateTimeOffset logicalRangeStart, DateTimeOffset logicalRangeEnd,
        T initialValue, AlignMode alignMode = AlignMode.Strict, TimeZoneInfo? timeZone = null)
        : this(granularity, logicalRangeStart.UtcTicks, logicalRangeEnd.UtcTicks, initialValue, alignMode,
            NativeCalendar.For(timeZone)) { }

    internal StepwiseTimeSeries(Granularity granularity, long logicalRangeStart, long logicalRangeEnd,
        T initialValue, AlignMode alignMode, SeriesCalendar? calendar = null)
    {
        if (granularity == Granularity.NonStandard)
            throw new NotSupportedException("Bounded coverage requires a regular grid.");

        Storage = new(granularity, TimeSeriesProfile.MemoryEfficient, alignMode, 0, calendar);
        var first = Storage.KeyFromTicks(logicalRangeStart);
        var last = Storage.KeyFromTicks(logicalRangeEnd);
        if (last < first)
            throw new ArgumentOutOfRangeException(nameof(logicalRangeEnd));
        _initialValue = initialValue;
        Fill(first, last);
    }

    private StepwiseTimeSeries(TimeSeries<T> storage, T initialValue)
    {
        Storage = storage;
        _initialValue = initialValue;
    }

    internal StepwiseTimeSeries<T> Snapshot() => new(Storage.Snapshot(), _initialValue);

    // Take ownership only of a fresh result. Sharing a sparse mutable series would allow hole-producing removes.
    internal static StepwiseTimeSeries<T> FromResult(TimeSeries<T> result, AggregationPlan? plan = null) =>
        IsContiguous(result, plan) ? new(result, result.GetValues().First())
            : throw new InvalidOperationException("The result cannot represent a nonempty contiguous range.");

    private static bool IsContiguous(TimeSeries<T> series, AggregationPlan? plan = null)
    {
        if (series.Count == 0 || series.Granularity == Granularity.NonStandard)
            return false;
        if (series.CalendarId is null || series.Granularity <= Granularity.Hour)
            return series.LastKey - series.FirstKey == series.Count - 1L;

        // A planned roll-up is contiguous iff no covered bucket was empty.
        // Avoid resolving all the boundaries again on every invocation.
        if (plan is not null)
            return series.Count == plan.Buckets.Length;

        // Calendar grids can skip dates. Compare real boundaries instead of assuming a fixed stride.
        DateTimeOffset? next = new DateTimeOffset(series.MinUtcTicks, TimeSpan.Zero);
        foreach (var run in series.GetUtcRuns())
        {
            if (next != run.StartInclusive)
                return false;
            next = run.EndExclusive;
        }
        return true;
    }

    /// <summary>Copies a regular, nonempty series without gaps into an independent bounded series.</summary>
    public static bool TryCreate(TimeSeries<T> source, [NotNullWhen(true)] out StepwiseTimeSeries<T>? result)
    {
        ArgumentNullException.ThrowIfNull(source);
        result = IsContiguous(source) ? new(source.Snapshot(), source.GetAtTicks(source.MinUtcTicks)) : null;
        return result is not null;
    }

    /// <inheritdoc/>
    public Granularity Granularity => Storage.Granularity;
    /// <summary>Alignment of reads and writes.</summary>
    public AlignMode AlignMode => Storage.AlignMode;
    /// <summary>Storage strategy of the covered grid.</summary>
    public TimeSeriesProfile Profile => Storage.Profile;
    /// <inheritdoc/>
    public TimeZoneInfo? TimeZone => Storage.TimeZone;
    /// <inheritdoc/>
    public string? CalendarId => Storage.CalendarId;
    /// <summary>Version of the calendar rules, if available.</summary>
    public string? CalendarVersion => Storage.CalendarVersion;
    /// <inheritdoc/>
    public int Count => Storage.Count;
    /// <inheritdoc/>
    public DateTimeOffset MinDate => Storage.MinDate;
    /// <inheritdoc/>
    public DateTimeOffset MaxDate => Storage.MaxDate;
    /// <inheritdoc/>
    public DateTimeOffset LogicalRangeStart => MinDate;
    /// <inheritdoc/>
    public DateTimeOffset LogicalRangeEnd => MaxDate;
    /// <inheritdoc/>
    public int LogicalSlotCount => Count;
    /// <inheritdoc/>
    public int ChangePointCount => GetUtcChangePoints().Count();
    /// <inheritdoc/>
    public T this[DateTimeOffset timestamp]
    {
        get => Storage[timestamp];
        set => Set(timestamp, value);
    }

    /// <inheritdoc/>
    public bool TryGetValue(DateTimeOffset timestamp, out T value) => Storage.TryGetValue(timestamp, out value);

    /// <summary>Assigns a single slot, allowing contiguous expansion on either side.</summary>
    public void Set(DateTimeOffset timestamp, T value) => SetAtTicks(timestamp.UtcTicks, value);

    internal void SetAtTicks(long timestamp, T value)
    {
        var key = Storage.KeyFromTicks(timestamp);
        var first = Storage.FirstKey;
        var last = Storage.LastKey;
        if ((key < first && Storage.NextKey(key) != first) || (key > last && Storage.NextKey(last) != key))
            throw new ArgumentOutOfRangeException(nameof(timestamp), "A write cannot introduce a gap.");
        Storage.SetKey(key, value);
    }

    /// <summary>Assigns a half-open interval, allowing contiguous expansion on either side.</summary>
    public void SetSegment(DateTimeOffset startInclusive, DateTimeOffset endExclusive, T value) =>
        SetSegmentAtTicks(startInclusive.UtcTicks, endExclusive.UtcTicks, value);

    internal void SetSegmentAtTicks(long startInclusive, long endExclusive, T value)
    {
        var (start, end) = Storage.SegmentBounds(startInclusive, endExclusive);
        var last = Storage.LastKey;
        if (end < Storage.FirstKey || (start > last && Storage.NextKey(last) != start))
            throw new ArgumentOutOfRangeException(nameof(startInclusive), "A write cannot introduce a gap.");
        Storage.SetKeyRange(start, end, value);
    }

    /// <summary>Restores the initial value over the entire current range, retaining any expansions.</summary>
    public void Clear() => Fill(Storage.FirstKey, Storage.LastKey);

    private void Fill(long first, long last)
    {
        // The successor of the final representable slot need not be representable.
        if (first < last)
            Storage.SetKeyRange(first, last, _initialValue);
        Storage.SetKey(last, _initialValue);
    }

    /// <inheritdoc/>
    public IEnumerable<TimeSeriesPoint<T>> GetPoints() => Storage.GetPoints();
    /// <inheritdoc/>
    public IEnumerable<TimeSeriesPoint<T>> GetUtcPoints() => Storage.GetUtcPoints();
    /// <inheritdoc/>
    public IEnumerable<T> GetValues() => Storage.GetValues();

    /// <summary>Enumerates maximal constant runs with the series offset at each endpoint.</summary>
    /// <exception cref="ArgumentException">A local endpoint cannot be represented exactly.</exception>
    public IEnumerable<TimeSeriesRun<T>> GetRuns() => Storage.GetRuns();

    /// <inheritdoc/>
    public IEnumerable<TimeSeriesPoint<T>> GetChangePoints()
    {
        foreach (var point in GetUtcChangePoints())
            yield return new(Storage.Project(point.Timestamp), point.Value);
    }

    internal IEnumerable<TimeSeriesPoint<T>> GetUtcChangePoints()
    {
        TimeSeriesRun<T> last = default;
        foreach (var run in Storage.GetUtcRuns())
        {
            yield return new(run.StartInclusive, run.Value);
            last = run;
        }
        var end = new DateTimeOffset(Storage.MaxUtcTicks, TimeSpan.Zero);
        if (last.StartInclusive != end)
            yield return new(end, last.Value);
    }

    /// <inheritdoc/>
    public IEnumerator<TimeSeriesPoint<T>> GetEnumerator() => Storage.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
