using System.Collections;
using System.Numerics;

namespace Chrono.TimeSeries;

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

    private TimeSeries(Granularity period, TimeSeriesProfile profile, AlignMode alignment, int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        if (!Enum.IsDefined(profile))
            throw new ArgumentOutOfRangeException(nameof(profile));
        if (!Enum.IsDefined(alignment))
            throw new ArgumentOutOfRangeException(nameof(alignment));

        Profile = profile;
        if (period == Granularity.NonStandard)
        {
            if (alignment != AlignMode.Strict)
                throw new ArgumentException("Irregular timestamps have no grid to truncate to.", nameof(alignment));
            _sorted = new(capacity);
            return;
        }

        _grid = new(period, alignment);
        if (profile == TimeSeriesProfile.Performance)
            _window = new(capacity);
        else
            _adaptive = new(capacity, profile == TimeSeriesProfile.MemoryEfficient);
    }

    private TimeSeries(Granularity period, SlotWindow<T> window)
    {
        _grid = new(period, AlignMode.Strict);
        _window = window;
    }

    private TimeSeries(Granularity period, TimeSeriesProfile profile, AdaptiveWindow<T> adaptive)
    {
        _grid = new(period, AlignMode.Strict);
        Profile = profile;
        _adaptive = adaptive;
        if (profile == TimeSeriesProfile.MemoryEfficient)
            adaptive.EnableEagerCompaction();
    }

    /// <summary>Creates a series with strict alignment. NonStandard selects irregular storage.</summary>
    public static TimeSeries<T> Create(Granularity period, TimeSeriesProfile profile = TimeSeriesProfile.Performance,
        int capacity = 0) => new(period, profile, AlignMode.Strict, capacity);

    /// <summary>Creates an empty series using the supplied alignment, profile and capacity hint.</summary>
    public static TimeSeries<T> Create(Granularity period, TimeSeriesOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new(period, options.Profile, options.AlignMode, options.Capacity);
    }

    /// <summary>Stores exact UTC instants in sorted order, including off-grid timestamps.</summary>
    public static TimeSeries<T> CreateIrregular(int capacity = 0) => Create(Granularity.NonStandard, capacity: capacity);

    /// <inheritdoc/>
    public Granularity Period => _grid.Period;
    /// <summary>How point and segment boundaries are aligned to the UTC grid.</summary>
    public AlignMode AlignMode => _grid.AlignMode;
    /// <summary>The requested profile. Irregular timestamps always use sorted arrays.</summary>
    public TimeSeriesProfile Profile { get; }
    /// <inheritdoc/>
    public int Count => _window?.Count ?? _adaptive?.Count ?? _sorted!.Count;
    /// <inheritdoc/>
    public DateTimeOffset MinDate => _sorted?.MinDate ??
        PeriodGeometry.FromSlot(_window?.FirstPresentSlot() ?? _adaptive!.Boundary(first: true), Period);
    /// <inheritdoc/>
    public DateTimeOffset MaxDate => _sorted?.MaxDate ??
        PeriodGeometry.FromSlot(_window?.LastPresentSlot() ?? _adaptive!.Boundary(first: false), Period);

    /// <inheritdoc/>
    public T this[DateTimeOffset timestamp]
    {
        get => TryGetValue(timestamp, out var value) ? value : throw new KeyNotFoundException($"No entry for {timestamp:O}");
        set => Set(timestamp, value);
    }

    /// <inheritdoc/>
    public bool TryGetValue(DateTimeOffset timestamp, out T value)
    {
        if (_sorted is not null)
            return TryGetSortedValue(timestamp, out value);
        var slot = _grid.ToSlot(timestamp);
        return _window is not null ? _window.TryGetValue(slot, out value) : _adaptive!.TryGetValue(slot, out value);
    }

    /// <summary>Inserts or replaces exactly one observation.</summary>
    public void Set(DateTimeOffset timestamp, T value)
    {
        if (_sorted is not null)
        {
            SetSortedValue(timestamp, value);
            return;
        }
        var slot = _grid.ToSlot(timestamp);
        if (_window is not null)
            _window.Set(slot, value);
        else
            _adaptive!.Set(slot, value);
    }

    // Keep calendar validation out of the regular grid dispatch so the JIT
    // can inline point reads and writes into loops over fixed slots.
    private bool TryGetSortedValue(DateTimeOffset timestamp, out T value)
    {
        if (_sorted!.TryGetValue(timestamp, out value))
            return true;
        Calendar?.Validate(timestamp, Period);
        return false;
    }

    private void SetSortedValue(DateTimeOffset timestamp, T value)
    {
        Calendar?.Validate(timestamp, Period);
        _sorted!.Set(timestamp, value);
    }

    /// <summary>Assigns every grid slot in the half-open interval.</summary>
    public void SetSegment(DateTimeOffset startInclusive, DateTimeOffset endExclusive, T value)
    {
        if (_sorted is not null)
        {
            if (Calendar is null)
                throw new NotSupportedException("Segment assignment requires a regular grid.");
            SetCalendarSegment(startInclusive, endExclusive, value);
            return;
        }
        var (start, end) = SegmentBounds(startInclusive, endExclusive);
        if (_window is not null)
            _window.SetSegment(start, end, value);
        else
            _adaptive!.SetSegment(start, end, value);
    }

    /// <summary>Deletes a single observation and returns whether it existed.</summary>
    public bool Remove(DateTimeOffset timestamp)
    {
        if (_sorted is not null)
        {
            Calendar?.Validate(timestamp, Period);
            return _sorted.Remove(timestamp);
        }
        var slot = _grid.ToSlot(timestamp);
        return _window?.Remove(slot) ?? _adaptive!.Remove(slot);
    }

    /// <summary>Deletes observations in the half-open interval without creating new slots.</summary>
    public void RemoveSegment(DateTimeOffset startInclusive, DateTimeOffset endExclusive)
    {
        if (_sorted is not null)
        {
            if (endExclusive <= startInclusive)
                throw new ArgumentOutOfRangeException(nameof(endExclusive));
            Calendar?.Validate(startInclusive, Period);
            Calendar?.Validate(endExclusive, Period);
            _sorted.RemoveSegment(startInclusive, endExclusive);
            return;
        }

        var (start, end) = SegmentBounds(startInclusive, endExclusive);
        if (_window is not null)
            _window.RemoveSegment(start, end);
        else
            _adaptive!.RemoveSegment(start, end);
    }

    private (long Start, long End) SegmentBounds(DateTimeOffset startInclusive, DateTimeOffset endExclusive)
    {
        var start = _grid.ToSlot(startInclusive);
        var end = _grid.ToSlot(endExclusive);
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
    public IEnumerable<TimeSeriesPoint<T>> GetPoints() => _sorted?.GetPoints() ?? GridPoints();

    private IEnumerable<TimeSeriesPoint<T>> GridPoints()
    {
        foreach (var (slot, value) in _window?.GetPoints() ?? _adaptive!.GetPoints())
            yield return new(PeriodGeometry.FromSlot(slot, Period), value);
    }

    /// <summary>Enumerates observations in ascending UTC order.</summary>
    public IEnumerator<TimeSeriesPoint<T>> GetEnumerator() => GetPoints().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Enumerates maximal constant runs on a regular grid. A gap always ends a run.</summary>
    public IEnumerable<TimeSeriesRun<T>> GetRuns() => _sorted is null
        ? GridRuns()
        : Calendar is not null ? CalendarRuns()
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
                        yield return new(PeriodGeometry.FromSlot(start, Period), PeriodGeometry.FromSlot(end, Period), current);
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
            var last = new PeriodGeometry.SlotGrid(Period, AlignMode.Truncate).ToSlot(DateTimeOffset.MaxValue);
            yield return new(PeriodGeometry.FromSlot(start, Period),
                end > last ? null : PeriodGeometry.FromSlot(end, Period), current);
        }
    }

    private IEnumerable<(long Number, AdaptiveBlock<T> Block)> Blocks() =>
        _adaptive?.GetBlocks() ?? _window!.GetBlocks();

    internal TimeSeries<T> Combine<TOp>(TimeSeries<T> other, MissingValuePolicy policy, TOp op)
        where TOp : struct, INumericOperator<T>
    {
        if (Period != other.Period)
            throw new InvalidOperationException("Periods must match.");
        if (!SeriesCalendar.Compatible(Calendar, other.Calendar))
            throw new InvalidOperationException("Calendar rules must match.");
        if (!Enum.IsDefined(policy))
            throw new ArgumentOutOfRangeException(nameof(policy));

        var profile = Profile > other.Profile ? Profile : other.Profile;
        if (_sorted is not null)
            return new(Period, profile, SortedArrayMath.Combine(_sorted, other._sorted!, policy, op), Calendar);
        TimeSeries<T> result = _window is not null && other._window is not null
            ? new(Period, _window.Combine(other._window, policy, op))
            : new(Period, profile, AdaptiveWindow<T>.Combine(Blocks(), other.Blocks(), policy, op));
        result.Calendar = Calendar;
        result.IsUtcRollup = IsUtcRollup || other.IsUtcRollup;
        return result;
    }

    internal TimeSeries<T> Transform<TOp>(T scalar, TOp op) where TOp : struct, INumericOperator<T>
    {
        if (_sorted is not null)
            return new(Period, Profile, SortedArrayMath.Transform(_sorted, scalar, op), Calendar);
        TimeSeries<T> result = _window is not null
            ? new(Period, _window.Transform(scalar, op))
            : new(Period, Profile, _adaptive!.Transform(scalar, op));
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
            throw new NotSupportedException("Aggregation requires a regular target period.");
        if (_adaptive is not null)
            return new(target, Profile, _adaptive.Aggregate<TOut, TAggregator>(Period, target, aggregator));
        if (_window is not null && PeriodGeometry.TryGetSlotGrouping(Period, target, out int factor, out long origin))
            return new(target, _window.Aggregate<TOut, TAggregator>(factor, origin, aggregator));

        // Irregular observations can be centuries apart. Keep wide results paged.
        var result = TimeSeries<TOut>.Create(target, _sorted is null ? Profile : TimeSeriesProfile.Balanced);
        var grid = new PeriodGeometry.SlotGrid(target, AlignMode.Truncate);
        long bucket = 0;
        int count = 0;
        foreach (var point in GetPoints())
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
