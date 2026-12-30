using System.Collections;
using System.Numerics;

namespace Aion;

/// <summary>Numeric observations on a UTC grid, calendar boundaries or arbitrary instants.
/// An individual write sets exactly one observation. Missing values stay missing.</summary>
public sealed partial class TimeSeries<T> : IReadOnlyTimeSeries<T>, IEnumerable<TimeSeriesPoint<T>>
    where T : struct, INumber<T>
{
    // Exactly one store is active. Bulk operations dispatch once per series.
    private readonly SlotWindow<T>? _window;
    private readonly AdaptiveWindow<T>? _adaptive;
    private readonly SortedArrayStorage<T>? _sorted;
    private readonly PeriodGeometry.SlotGrid _grid;

    internal TimeSeries(Granularity granularity, TimeSeriesProfile profile, AlignMode alignment, int capacity,
        SeriesCalendar? calendar = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        if (!Enum.IsDefined(profile))
            throw new ArgumentOutOfRangeException(nameof(profile));
        if (!Enum.IsDefined(alignment))
            throw new ArgumentOutOfRangeException(nameof(alignment));

        Profile = profile;
        Calendar = calendar;
        if (granularity == Granularity.NonStandard)
        {
            if (alignment != AlignMode.Strict)
                throw new ArgumentException("Irregular timestamps have no grid to truncate to.", nameof(alignment));
            _sorted = new(capacity);
            return;
        }

        _grid = new(granularity, alignment);
        if (UsesCalendarGrid)
        {
            if (alignment != AlignMode.Strict)
                throw new ArgumentException("Local calendar grids require strict alignment.", nameof(alignment));
            _sorted = new(capacity);
        }
        else if (profile == TimeSeriesProfile.Performance)
            _window = new(capacity);
        else
            _adaptive = new(capacity, profile == TimeSeriesProfile.MemoryEfficient);
    }

    private TimeSeries(Granularity granularity, SlotWindow<T> window)
    {
        _grid = new(granularity, AlignMode.Strict);
        _window = window;
    }

    private TimeSeries(Granularity granularity, TimeSeriesProfile profile, AdaptiveWindow<T> adaptive)
    {
        _grid = new(granularity, AlignMode.Strict);
        Profile = profile;
        _adaptive = adaptive;
        if (profile == TimeSeriesProfile.MemoryEfficient)
            adaptive.EnableEagerCompaction();
    }

    /// <summary>Creates a series with strict alignment. NonStandard selects irregular storage.</summary>
    public static TimeSeries<T> Create(Granularity granularity, TimeSeriesProfile profile = TimeSeriesProfile.Performance,
        int capacity = 0) => new(granularity, profile, AlignMode.Strict, capacity);

    /// <summary>Uses elapsed UTC slots through the hour and strict local boundaries from half-days onward.
    /// The zone also determines the offset of each native timestamp.</summary>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public static TimeSeries<T> Create(Granularity granularity, TimeSeriesProfile profile = TimeSeriesProfile.Performance,
        int capacity = 0, TimeZoneInfo? timeZone = null) =>
        new(granularity, profile, AlignMode.Strict, capacity, NativeCalendar.For(timeZone));

    /// <summary>Creates an empty series using the supplied alignment, profile and capacity hint.</summary>
    public static TimeSeries<T> Create(Granularity granularity, TimeSeriesOptions options) =>
        Create(granularity, options, timeZone: null);

    /// <summary>Creates a series with the supplied zone and options. Local calendar grids require strict alignment.</summary>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public static TimeSeries<T> Create(Granularity granularity, TimeSeriesOptions options, TimeZoneInfo? timeZone) =>
        CreateWithCalendar(granularity, options, NativeCalendar.For(timeZone));

    internal static TimeSeries<T> CreateWithCalendar(Granularity granularity, TimeSeriesOptions options, SeriesCalendar? calendar)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new(granularity, options.Profile, options.AlignMode, options.Capacity, calendar);
    }

    /// <summary>Stores exact UTC instants in sorted order, including off-grid timestamps.</summary>
    public static TimeSeries<T> CreateIrregular(int capacity = 0) => Create(Granularity.NonStandard, capacity: capacity);

    /// <summary>Stores exact instants and uses the selected zone for timestamps and aggregation.</summary>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public static TimeSeries<T> CreateIrregular(int capacity = 0, TimeZoneInfo? timeZone = null) =>
        Create(Granularity.NonStandard, capacity: capacity, timeZone: timeZone);

    /// <inheritdoc/>
    public Granularity Granularity => _grid.Granularity;
    /// <summary>How point and segment inputs align to the grid. Local calendar boundaries require strict alignment.</summary>
    public AlignMode AlignMode => _grid.AlignMode;
    /// <summary>The requested profile. Irregular timestamps always use sorted arrays.</summary>
    public TimeSeriesProfile Profile { get; }
    /// <inheritdoc/>
    public int Count => _window?.Count ?? _adaptive?.Count ?? _sorted!.Count;
    /// <inheritdoc/>
    public DateTimeOffset MinDate => Project(new(MinUtcTicks, TimeSpan.Zero));
    /// <inheritdoc/>
    public DateTimeOffset MaxDate => Project(new(MaxUtcTicks, TimeSpan.Zero));

    // Grid stores use slot numbers. Irregular and zoned calendar stores use
    // UTC ticks. Bounded series compare these keys before extending coverage.
    internal long FirstKey => _sorted?.MinUtcTicks ?? _window?.FirstPresentSlot() ?? _adaptive!.Boundary(first: true);
    internal long LastKey => _sorted?.MaxUtcTicks ?? _window?.LastPresentSlot() ?? _adaptive!.Boundary(first: false);
    internal long MinUtcTicks => TicksFromKey(FirstKey);
    internal long MaxUtcTicks => TicksFromKey(LastKey);
    private long TicksFromKey(long key) => _sorted is null ? _grid.UtcTicksFromSlot(key) : key;
    internal long KeyFromTicks(long utcTicks) => _sorted is null ? _grid.ToSlot(utcTicks) : utcTicks;

    /// <inheritdoc/>
    public T this[DateTimeOffset timestamp]
    {
        get => TryGetAtTicks(timestamp.UtcTicks, out var value) ? value : throw MissingValue(timestamp);
        set => Set(timestamp, value);
    }

    /// <inheritdoc/>
    public bool TryGetValue(DateTimeOffset timestamp, out T value) =>
        TryGetAtTicks(timestamp.UtcTicks, out value);

    internal T GetAtTicks(long timestamp) =>
        TryGetAtTicks(timestamp, out var value) ? value : throw MissingValue(timestamp);

    private static KeyNotFoundException MissingValue(long timestamp) =>
        MissingValue(new DateTimeOffset(timestamp, TimeSpan.Zero));

    private static KeyNotFoundException MissingValue(DateTimeOffset timestamp) =>
        new($"No entry for {timestamp:O}");

    internal bool TryGetAtTicks(long timestamp, out T value)
    {
        if (_sorted is not null)
            return TryGetSortedValue(timestamp, out value);
        var slot = _grid.ToSlot(timestamp);
        return _window is not null ? _window.TryGetValue(slot, out value) : _adaptive!.TryGetValue(slot, out value);
    }

    /// <summary>Inserts or replaces exactly one observation.</summary>
    public void Set(DateTimeOffset timestamp, T value) =>
        SetAtTicks(timestamp.UtcTicks, value);

    internal void SetAtTicks(long timestamp, T value) => SetKey(KeyFromTicks(timestamp), value);

    internal void SetKey(long key, T value)
    {
        if (_sorted is not null)
            SetSortedValue(key, value);
        else if (_window is not null)
            _window.Set(key, value);
        else
            _adaptive!.Set(key, value);
    }

    // Keep calendar validation out of the regular grid dispatch so the JIT
    // can inline point reads and writes into loops over fixed slots.
    private bool TryGetSortedValue(long timestamp, out T value)
    {
        if (_sorted!.TryGetValue(timestamp, out value))
            return true;
        ValidateCalendarBoundary(timestamp);
        return false;
    }

    private void SetSortedValue(long timestamp, T value)
    {
        ValidateCalendarBoundary(timestamp);
        _sorted!.Set(timestamp, value);
    }

    /// <summary>Assigns every grid slot in the half-open interval.</summary>
    public void SetSegment(DateTimeOffset startInclusive, DateTimeOffset endExclusive, T value) =>
        SetSegmentAtTicks(startInclusive.UtcTicks, endExclusive.UtcTicks, value);

    internal void SetSegmentAtTicks(long startInclusive, long endExclusive, T value)
    {
        if (Granularity == Granularity.NonStandard)
            throw new NotSupportedException("Segment assignment requires a regular grid.");
        var (start, end) = SegmentBounds(startInclusive, endExclusive);
        SetKeyRange(start, end, value);
    }

    internal void SetKeyRange(long start, long end, T value)
    {
        if (_sorted is not null)
            SetCalendarSegment(new(start, TimeSpan.Zero), new(end, TimeSpan.Zero), value);
        else if (_window is not null)
            _window.SetSegment(start, end, value);
        else
            _adaptive!.SetSegment(start, end, value);
    }

    /// <summary>Deletes a single observation and returns whether it existed.</summary>
    public bool Remove(DateTimeOffset timestamp) =>
        RemoveAtTicks(timestamp.UtcTicks);

    internal bool RemoveAtTicks(long timestamp)
    {
        if (_sorted is not null)
        {
            ValidateCalendarBoundary(timestamp);
            return _sorted.Remove(timestamp);
        }
        var slot = _grid.ToSlot(timestamp);
        return _window?.Remove(slot) ?? _adaptive!.Remove(slot);
    }

    /// <summary>Deletes observations in the half-open interval without creating new slots.</summary>
    public void RemoveSegment(DateTimeOffset startInclusive, DateTimeOffset endExclusive) =>
        RemoveSegmentAtTicks(startInclusive.UtcTicks, endExclusive.UtcTicks);

    internal void RemoveSegmentAtTicks(long startInclusive, long endExclusive)
    {
        var (start, end) = SegmentBounds(startInclusive, endExclusive);
        if (_sorted is not null)
        {
            ValidateCalendarBoundary(start);
            ValidateCalendarBoundary(end);
            _sorted.RemoveSegment(start, end);
        }
        else if (_window is not null)
            _window.RemoveSegment(start, end);
        else
            _adaptive!.RemoveSegment(start, end);
    }

    internal (long Start, long End) SegmentBounds(long startInclusive, long endExclusive)
    {
        var start = KeyFromTicks(startInclusive);
        var end = KeyFromTicks(endExclusive);
        if (end <= start)
            throw new ArgumentOutOfRangeException(nameof(endExclusive), "Segment end must follow the start.");
        return (start, end);
    }

    /// <summary>Removes all observations, leaving the series ready for reuse.</summary>
    public void Clear()
    {
        _window?.Clear();
        _adaptive?.Clear();
        _sorted?.Clear();
        IsUtcRollup = false;
    }

    /// <summary>Repacks adaptive blocks or trims unused capacity in irregular storage.</summary>
    public void Optimize()
    {
        _adaptive?.Optimize();
        _sorted?.Optimize();
    }

    /// <summary>Reports physical buffer usage and block encodings without changing the series.</summary>
    public TimeSeriesStatistics GetStatistics() =>
        _window?.GetStatistics() ?? _adaptive?.GetStatistics() ?? _sorted!.GetStatistics();

    /// <inheritdoc/>
    public IEnumerable<TimeSeriesPoint<T>> GetPoints() =>
        Calendar is null ? GetUtcPoints() : ProjectPoints<TimeSeriesPoint<T>, LocalProjection>(new(Calendar));

    private struct LocalProjection(SeriesCalendar calendar) : IPointProjection<TimeSeriesPoint<T>>
    {
        private SeriesCalendar.OffsetReader _offsets = new(calendar);

        public TimeSeriesPoint<T> Project(long ticks, T value)
        {
            var offset = _offsets.Read(ticks);
            return new(new DateTimeOffset(ticks + offset.Ticks, offset), value);
        }
    }

    /// <inheritdoc/>
    public IEnumerable<TimeSeriesPoint<T>> GetUtcPoints() =>
        _sorted?.GetPoints() ?? ProjectPoints<TimeSeriesPoint<T>, UtcProjection>(default);

    /// <inheritdoc/>
    public IEnumerable<T> GetValues()
    {
        if (_window is { IsDense: true })
        {
            for (int i = 0; i < _window.Count; i++)
                yield return _window.Values[i];
            yield break;
        }
        if (_sorted is not null)
        {
            for (int i = 0; i < _sorted.Count; i++)
                yield return _sorted.Values[i];
            yield break;
        }
        foreach (var (_, value) in _window?.GetPoints() ?? _adaptive!.GetPoints())
            yield return value;
    }

    internal interface IPointProjection<TResult>
    {
        TResult Project(long ticks, T value);
    }

    // Specialize the iterator for each timestamp type. A struct projection
    // gives every enumerator its own provider state without boxing.
    internal IEnumerable<TResult> ProjectPoints<TResult, TProjection>(TProjection projection)
        where TProjection : struct, IPointProjection<TResult>
    {
        if (_sorted is not null)
        {
            for (int i = 0; i < _sorted.Count; i++)
                yield return projection.Project(_sorted.TickKeys[i], _sorted.Values[i]);
        }
        else if (_window is { IsDense: true })
        {
            for (int i = 0; i < _window.Count; i++)
                yield return projection.Project(_grid.UtcTicksFromSlot(_window.StartSlot + i), _window.Values[i]);
        }
        else if (_window is not null)
        {
            foreach (var (slot, value) in _window.GetPoints())
                yield return projection.Project(_grid.UtcTicksFromSlot(slot), value);
        }
        else
        {
            foreach (var (number, block) in _adaptive!.GetBlocks())
            {
                for (var mask = block.Present; mask != 0; mask &= mask - 1)
                {
                    int index = BitOperations.TrailingZeroCount(mask);
                    long ticks = _grid.UtcTicksFromSlot((number << 6) + index);
                    yield return projection.Project(ticks, block.Read(index));
                }
            }
        }
    }

    private readonly struct UtcProjection : IPointProjection<TimeSeriesPoint<T>>
    {
        public TimeSeriesPoint<T> Project(long ticks, T value) => new(new DateTimeOffset(ticks, TimeSpan.Zero), value);
    }

    /// <summary>Enumerates observations in instant order with the series offset at each instant.</summary>
    /// <exception cref="ArgumentException">A local timestamp cannot be represented exactly.</exception>
    public IEnumerator<TimeSeriesPoint<T>> GetEnumerator() => GetPoints().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Enumerates maximal constant runs, applying the series offset at each endpoint.
    /// A gap always ends a run.</summary>
    /// <exception cref="ArgumentException">A local endpoint cannot be represented exactly.</exception>
    public IEnumerable<TimeSeriesRun<T>> GetRuns() =>
        Calendar is null ? GetUtcRuns() : LocalRuns(GetUtcRuns());

    private IEnumerable<TimeSeriesRun<T>> LocalRuns(IEnumerable<TimeSeriesRun<T>> runs)
    {
        foreach (var run in runs)
            yield return new(Project(run.StartInclusive), run.EndExclusive is { } end ? Project(end) : null, run.Value);
    }

    internal IEnumerable<TimeSeriesRun<T>> GetUtcRuns() => _sorted is null
        ? GridRuns()
        : UsesCalendarGrid ? CalendarRuns()
        : throw new NotSupportedException("Run boundaries require a regular grid.");

    private IEnumerable<TimeSeriesRun<T>> GridRuns()
    {
        long start = 0, end = 0;
        T current = default;
        bool active = false;
        foreach (var (number, block) in Blocks())
        {
            for (ulong bits = block.Present; bits != 0;)
            {
                int offset = BitOperations.TrailingZeroCount(bits);
                long slot = (number << 6) + offset;
                var value = block.Read(offset);
                int length = block.RunLengthAt(offset);
                if (!active || slot != end || !AdaptiveBlock<T>.SameValue(current, value))
                {
                    if (active)
                        yield return new(PeriodGeometry.FromSlot(start, Granularity), PeriodGeometry.FromSlot(end, Granularity), current);
                    start = slot;
                    current = value;
                    active = true;
                }
                end = slot + length;
                bits = offset + length == 64 ? 0 : bits & (ulong.MaxValue << (offset + length));
            }
        }
        if (active)
        {
            var last = new PeriodGeometry.SlotGrid(Granularity, AlignMode.Truncate).ToSlot(DateTimeOffset.MaxValue);
            yield return new(PeriodGeometry.FromSlot(start, Granularity),
                end > last ? null : PeriodGeometry.FromSlot(end, Granularity), current);
        }
    }

    private IEnumerable<(long Number, AdaptiveBlock<T> Block)> Blocks() =>
        _adaptive?.GetBlocks() ?? _window!.GetBlocks();

    internal TimeSeries<T> Combine<TOp>(TimeSeries<T> other, MissingValuePolicy policy, TOp op)
        where TOp : struct, INumericOperator<T>
    {
        if (Granularity != other.Granularity)
            throw new InvalidOperationException("Granularities must match.");
        if (!SeriesCalendar.Compatible(Calendar, other.Calendar))
            throw new InvalidOperationException("Calendar rules must match.");
        if (!Enum.IsDefined(policy))
            throw new ArgumentOutOfRangeException(nameof(policy));

        var profile = Profile > other.Profile ? Profile : other.Profile;
        if (_sorted is not null)
            return new(Granularity, profile, SortedArrayMath.Combine(_sorted, other._sorted!, policy, op), Calendar);
        TimeSeries<T> result = _window is not null && other._window is not null
            ? new(Granularity, _window.Combine(other._window, policy, op))
            : new(Granularity, profile, AdaptiveWindow<T>.Combine(Blocks(), other.Blocks(), policy, op));
        result.Calendar = Calendar;
        result.IsUtcRollup = IsUtcRollup || other.IsUtcRollup;
        return result;
    }

    internal TimeSeries<T> Transform<TOp>(T scalar, TOp op) where TOp : struct, INumericOperator<T>
    {
        if (_sorted is not null)
            return new(Granularity, Profile, SortedArrayMath.Transform(_sorted, scalar, op), Calendar);
        TimeSeries<T> result = _window is not null
            ? new(Granularity, _window.Transform(scalar, op))
            : new(Granularity, Profile, _adaptive!.Transform(scalar, op));
        result.Calendar = Calendar;
        result.IsUtcRollup = IsUtcRollup;
        return result;
    }

    internal TimeSeries<TOut> Aggregate<TOut, TAggregator>(Granularity target, TAggregator aggregator)
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<T, TOut> =>
        Calendar is null ? AggregateUtc<TOut, TAggregator>(target, aggregator)
            : Execute<TOut, TAggregator>(AggregationPlan.Create(this, target, Calendar), aggregator);

    private TimeSeries<TOut> AggregateUtc<TOut, TAggregator>(Granularity target, TAggregator aggregator)
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<T, TOut>
    {
        var result = AggregateUtcPoints<TOut, TAggregator>(target, aggregator);
        result.IsUtcRollup = target >= Granularity.HalfDay;
        return result;
    }

    private TimeSeries<TOut> AggregateUtcPoints<TOut, TAggregator>(Granularity target, TAggregator aggregator)
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<T, TOut>
    {
        if (target == Granularity.NonStandard)
            throw new NotSupportedException("Aggregation requires a regular target granularity.");
        if (_adaptive is not null)
            return new(target, Profile, _adaptive.Aggregate<TOut, TAggregator>(Granularity, target, aggregator));
        if (_window is not null && PeriodGeometry.TryGetSlotGrouping(Granularity, target, out int factor, out long origin))
            return new(target, _window.Aggregate<TOut, TAggregator>(factor, origin, aggregator));

        // Irregular observations can be centuries apart. Keep wide results paged.
        var result = TimeSeries<TOut>.Create(target, _sorted is null ? Profile : TimeSeriesProfile.Balanced);
        var grid = new PeriodGeometry.SlotGrid(target, AlignMode.Truncate);
        long bucket = 0;
        int count = 0;
        foreach (var point in GetUtcPoints())
        {
            long next = grid.ToSlot(point.Timestamp);
            if (count == 0 || bucket != next)
            {
                if (count != 0)
                    result.Set(PeriodGeometry.FromSlot(bucket, target), aggregator.Complete(count));
                bucket = next;
                count = 0;
                aggregator.Reset();
            }
            aggregator.Add(point.Value);
            count++;
        }
        if (count != 0)
            result.Set(PeriodGeometry.FromSlot(bucket, target), aggregator.Complete(count));
        return result;
    }

    /// <summary>Adds corresponding values on the intersection of the two series.</summary>
    public static TimeSeries<T> operator +(TimeSeries<T> left, TimeSeries<T> right) =>
        TimeSeriesMath.Add(left, right);

    /// <summary>Adds a scalar to each observation, preserving gaps.</summary>
    public static TimeSeries<T> operator +(TimeSeries<T> source, T scalar) =>
        TimeSeriesMath.Add(source, scalar);

    /// <summary>Subtracts corresponding values on the intersection of the two series.</summary>
    public static TimeSeries<T> operator -(TimeSeries<T> left, TimeSeries<T> right) =>
        TimeSeriesMath.Subtract(left, right);

    /// <summary>Subtracts a scalar from each observation, preserving gaps.</summary>
    public static TimeSeries<T> operator -(TimeSeries<T> source, T scalar) =>
        TimeSeriesMath.Subtract(source, scalar);

    /// <summary>Multiplies corresponding values on the intersection of the two series.</summary>
    public static TimeSeries<T> operator *(TimeSeries<T> left, TimeSeries<T> right) =>
        TimeSeriesMath.Multiply(left, right);

    /// <summary>Multiplies each observation by a scalar, preserving gaps.</summary>
    public static TimeSeries<T> operator *(TimeSeries<T> source, T scalar) =>
        TimeSeriesMath.Multiply(source, scalar);

    /// <summary>Divides corresponding values on the intersection of the two series.</summary>
    public static TimeSeries<T> operator /(TimeSeries<T> left, TimeSeries<T> right) =>
        TimeSeriesMath.Divide(left, right);

    /// <summary>Divides each observation by a scalar, preserving gaps.</summary>
    public static TimeSeries<T> operator /(TimeSeries<T> source, T scalar) =>
        TimeSeriesMath.Divide(source, scalar);
}
