using System.Collections;
using System.Numerics;

namespace Chrono.TimeSeries;

/// <summary>
/// Stores explicit observations on a contiguous UTC grid, including calendar periods.
/// Missing slots remain absent. Storage grows with the span of the data.
/// </summary>
public sealed class SlotTimeSeries<T> : ISparseTimeSeries<T>, IEnumerable<TimeSeriesPoint<T>>
    where T : struct, INumber<T>
{
    private readonly SlotWindow<T> _window;
    private readonly PeriodGeometry.SlotGrid _grid;

    /// <summary>Creates a series that rejects timestamps outside the period grid.</summary>
    public SlotTimeSeries(Period period, int capacity = 0)
        : this(period, AlignMode.Strict, capacity) { }

    /// <summary>Creates a series with strict alignment or truncation to the enclosing UTC bucket.</summary>
    public SlotTimeSeries(Period period, AlignMode alignMode, int capacity = 0)
    {
        _grid = new(period, alignMode);
        _window = new SlotWindow<T>(capacity);
    }

    internal SlotTimeSeries(Period period, AlignMode alignMode, SlotWindow<T> window)
    {
        _grid = new(period, alignMode);
        _window = window;
    }

    public Period Period => _grid.Period;

    public AlignMode AlignMode => _grid.AlignMode;

    public int ExplicitPointCount => _window.Count;

    public DateTimeOffset MinDate
    {
        get
        {
            return PeriodGeometry.FromSlot(_window.FirstPresentSlot(), Period);
        }
    }

    public DateTimeOffset MaxDate
    {
        get
        {
            return PeriodGeometry.FromSlot(_window.LastPresentSlot(), Period);
        }
    }

    public T this[DateTimeOffset timestamp]
    {
        get
        {
            if (!TryGetValue(timestamp, out var value))
                throw new KeyNotFoundException($"No value exists at {timestamp:O}");

            return value;
        }
        set => Set(timestamp, value);
    }

    public void Set(DateTimeOffset timestamp, T value)
    {
        var slot = _grid.ToSlot(timestamp);
        _window.Set(slot, value);
    }

    public void SetSegment(DateTimeOffset startInclusive, DateTimeOffset endExclusive, T value)
    {
        SparseSegmentWriter.SetSegment(
            Period,
            Normalize(startInclusive),
            Normalize(endExclusive),
            value,
            Set);
    }

    public bool Remove(DateTimeOffset timestamp)
    {
        var slot = _grid.ToSlot(timestamp);
        return _window.Remove(slot);
    }

    public void Clear()
    {
        _window.Clear();
    }

    public bool TryGetValue(DateTimeOffset timestamp, out T value)
    {
        var slot = _grid.ToSlot(timestamp);
        return _window.TryGetValue(slot, out value);
    }

    public IEnumerable<TimeSeriesPoint<T>> GetPoints()
    {
        foreach (var point in _window.GetPoints())
            yield return new TimeSeriesPoint<T>(PeriodGeometry.FromSlot(point.Slot, Period), point.Value);
    }

    public IEnumerator<TimeSeriesPoint<T>> GetEnumerator() => GetPoints().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Returns the sum at timestamps where both series have a value.</summary>
    public static SlotTimeSeries<T> operator +(SlotTimeSeries<T> left, SlotTimeSeries<T> right)
        => TimeSeriesMath.Add(left, right);

    /// <summary>Returns the difference at timestamps where both series have a value.</summary>
    public static SlotTimeSeries<T> operator -(SlotTimeSeries<T> left, SlotTimeSeries<T> right)
        => TimeSeriesMath.Subtract(left, right);

    /// <summary>Returns the product at timestamps where both series have a value.</summary>
    public static SlotTimeSeries<T> operator *(SlotTimeSeries<T> left, SlotTimeSeries<T> right)
        => TimeSeriesMath.Multiply(left, right);

    /// <summary>Returns the quotient at timestamps where both series have a value.</summary>
    public static SlotTimeSeries<T> operator /(SlotTimeSeries<T> left, SlotTimeSeries<T> right)
        => TimeSeriesMath.Divide(left, right);

    /// <summary>Returns the sum at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator +(SlotTimeSeries<T> left, SortedArrayTimeSeries<T> right)
        => TimeSeriesMath.Add(left, right);

    /// <summary>Returns the difference at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator -(SlotTimeSeries<T> left, SortedArrayTimeSeries<T> right)
        => TimeSeriesMath.Subtract(left, right);

    /// <summary>Returns the product at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator *(SlotTimeSeries<T> left, SortedArrayTimeSeries<T> right)
        => TimeSeriesMath.Multiply(left, right);

    /// <summary>Returns the quotient at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator /(SlotTimeSeries<T> left, SortedArrayTimeSeries<T> right)
        => TimeSeriesMath.Divide(left, right);

    /// <summary>Returns the sum at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator +(SlotTimeSeries<T> left, StepwiseTimeSeries<T> right)
        => TimeSeriesMath.Add(left, right);

    /// <summary>Returns the difference at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator -(SlotTimeSeries<T> left, StepwiseTimeSeries<T> right)
        => TimeSeriesMath.Subtract(left, right);

    /// <summary>Returns the product at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator *(SlotTimeSeries<T> left, StepwiseTimeSeries<T> right)
        => TimeSeriesMath.Multiply(left, right);

    /// <summary>Returns the quotient at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator /(SlotTimeSeries<T> left, StepwiseTimeSeries<T> right)
        => TimeSeriesMath.Divide(left, right);

    /// <summary>Adds the scalar to each value.</summary>
    public static SlotTimeSeries<T> operator +(SlotTimeSeries<T> source, T scalar)
        => TimeSeriesMath.Add(source, scalar);

    /// <summary>Subtracts the scalar from each value.</summary>
    public static SlotTimeSeries<T> operator -(SlotTimeSeries<T> source, T scalar)
        => TimeSeriesMath.Subtract(source, scalar);

    /// <summary>Multiplies each value by the scalar.</summary>
    public static SlotTimeSeries<T> operator *(SlotTimeSeries<T> source, T scalar)
        => TimeSeriesMath.Multiply(source, scalar);

    /// <summary>Divides each value by the scalar.</summary>
    public static SlotTimeSeries<T> operator /(SlotTimeSeries<T> source, T scalar)
        => TimeSeriesMath.Divide(source, scalar);

    internal SlotTimeSeries<TOut> AggregateSlots<TOut, TAggregator>(
        Period targetPeriod,
        int factor,
        long targetOrigin,
        TAggregator aggregator)
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<T, TOut>
        => new(targetPeriod, AlignMode.Strict, _window.Aggregate<TOut, TAggregator>(factor, targetOrigin, aggregator));

    internal SortedArrayTimeSeries<T>? CombineAlignedAsSorted<TOp>(SlotTimeSeries<T> other, TOp op)
        where TOp : struct, INumericOperator<T>
        => _window.CombineAlignedAsSorted(other._window, Period, op);

    internal SlotWindow<T> CombineSlots<TOp>(SlotTimeSeries<T> other, MissingValuePolicy policy, TOp op)
        where TOp : struct, INumericOperator<T>
        => _window.Combine(other._window, policy, op);

    internal SlotTimeSeries<T> Transform<TOp>(T scalar, TOp op)
        where TOp : struct, INumericOperator<T>
        => new(Period, AlignMode.Strict, _window.Transform(scalar, op));

    private DateTimeOffset Normalize(DateTimeOffset timestamp) =>
        AlignMode == AlignMode.Truncate
            ? PeriodGeometry.FloorToBucket(timestamp, Period)
            : timestamp;
}
