using System.Collections;
using System.Numerics;

namespace Chrono.TimeSeries;

public class SortedArrayTimeSeries<T> : ISparseTimeSeries<T>, IEnumerable<TimeSeriesPoint<T>>
    where T : struct, INumber<T>
{
    private long[] _keys;
    private T[] _values;
    private int _count;

    private const int DefaultCapacity = 16;

    public SortedArrayTimeSeries(Period period, int capacity = DefaultCapacity)
    {
        Period = period;
        _keys = new long[Math.Max(0, capacity)];
        _values = new T[Math.Max(0, capacity)];
    }

    // Takes ownership of fresh, sorted result buffers. Callers must not reuse them.
    internal SortedArrayTimeSeries(Period period, long[] keys, T[] values, int count)
    {
        if (keys.Length != values.Length)
            throw new ArgumentException("keys and values length mismatch");
        Period = period;
        _keys = keys;
        _values = values;
        SetCount(count, trim: true);
    }

    public Period Period { get; }

    public int ExplicitPointCount => _count;

    public DateTimeOffset MinDate =>
        _count == 0
            ? throw new InvalidOperationException("Series is empty")
            : new DateTimeOffset(_keys[0], TimeSpan.Zero);

    public DateTimeOffset MaxDate =>
        _count == 0
            ? throw new InvalidOperationException("Series is empty")
            : new DateTimeOffset(_keys[_count - 1], TimeSpan.Zero);

    internal ReadOnlySpan<long> TickKeys => _keys.AsSpan(0, _count);

    internal ReadOnlySpan<T> Values => _values.AsSpan(0, _count);

    public T this[DateTimeOffset timestamp]
    {
        get
        {
            ValidateTimestamp(timestamp);
            var ticks = timestamp.UtcTicks;
            var index = Array.BinarySearch(_keys, 0, _count, ticks);
            if (index < 0)
                throw new KeyNotFoundException($"No entry for {timestamp:O}");

            return _values[index];
        }
        set => Set(timestamp, value);
    }

    public bool TryGetValue(DateTimeOffset timestamp, out T value)
    {
        ValidateTimestamp(timestamp);
        var index = Array.BinarySearch(_keys, 0, _count, timestamp.UtcTicks);
        if (index >= 0)
        {
            value = _values[index];
            return true;
        }

        value = T.Zero;
        return false;
    }

    public void Set(DateTimeOffset timestamp, T value)
    {
        ValidateTimestamp(timestamp);
        var ticks = timestamp.UtcTicks;
        if (_count == 0 || ticks > _keys[_count - 1])
        {
            InsertAt(_count, ticks, value);
            return;
        }

        var index = Array.BinarySearch(_keys, 0, _count, ticks);
        if (index >= 0)
        {
            _values[index] = value;
            return;
        }

        InsertAt(~index, ticks, value);
    }

    public void SetSegment(DateTimeOffset startInclusive, DateTimeOffset endExclusive, T value) =>
        SparseSegmentWriter.SetSegment(Period, startInclusive, endExclusive, value, Set);

    public bool Remove(DateTimeOffset timestamp)
    {
        ValidateTimestamp(timestamp);
        var index = Array.BinarySearch(_keys, 0, _count, timestamp.UtcTicks);
        if (index < 0)
            return false;

        var moveCount = _count - index - 1;
        if (moveCount > 0)
        {
            Array.Copy(_keys, index + 1, _keys, index, moveCount);
            Array.Copy(_values, index + 1, _values, index, moveCount);
        }

        _count--;
        return true;
    }

    public void Clear()
    {
        _count = 0;
    }

    public IEnumerable<TimeSeriesPoint<T>> GetPoints()
    {
        for (var i = 0; i < _count; i++)
            yield return new TimeSeriesPoint<T>(new DateTimeOffset(_keys[i], TimeSpan.Zero), _values[i]);
    }

    public IEnumerator<TimeSeriesPoint<T>> GetEnumerator() => GetPoints().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Returns the sum at timestamps where both series have a value.</summary>
    public static SortedArrayTimeSeries<T> operator +(SortedArrayTimeSeries<T> left, SortedArrayTimeSeries<T> right)
        => TimeSeriesMath.Add(left, right);

    /// <summary>Returns the difference at timestamps where both series have a value.</summary>
    public static SortedArrayTimeSeries<T> operator -(SortedArrayTimeSeries<T> left, SortedArrayTimeSeries<T> right)
        => TimeSeriesMath.Subtract(left, right);

    /// <summary>Returns the product at timestamps where both series have a value.</summary>
    public static SortedArrayTimeSeries<T> operator *(SortedArrayTimeSeries<T> left, SortedArrayTimeSeries<T> right)
        => TimeSeriesMath.Multiply(left, right);

    /// <summary>Returns the quotient at timestamps where both series have a value.</summary>
    public static SortedArrayTimeSeries<T> operator /(SortedArrayTimeSeries<T> left, SortedArrayTimeSeries<T> right)
        => TimeSeriesMath.Divide(left, right);

    /// <summary>Returns the sum at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator +(SortedArrayTimeSeries<T> left, SlotTimeSeries<T> right)
        => TimeSeriesMath.Add(left, right);

    /// <summary>Returns the difference at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator -(SortedArrayTimeSeries<T> left, SlotTimeSeries<T> right)
        => TimeSeriesMath.Subtract(left, right);

    /// <summary>Returns the product at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator *(SortedArrayTimeSeries<T> left, SlotTimeSeries<T> right)
        => TimeSeriesMath.Multiply(left, right);

    /// <summary>Returns the quotient at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator /(SortedArrayTimeSeries<T> left, SlotTimeSeries<T> right)
        => TimeSeriesMath.Divide(left, right);

    /// <summary>Returns the sum at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator +(SortedArrayTimeSeries<T> left, StepwiseTimeSeries<T> right)
        => TimeSeriesMath.Add(left, right);

    /// <summary>Returns the difference at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator -(SortedArrayTimeSeries<T> left, StepwiseTimeSeries<T> right)
        => TimeSeriesMath.Subtract(left, right);

    /// <summary>Returns the product at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator *(SortedArrayTimeSeries<T> left, StepwiseTimeSeries<T> right)
        => TimeSeriesMath.Multiply(left, right);

    /// <summary>Returns the quotient at timestamps where both series have a value.</summary>
    public static IReadOnlySparseTimeSeries<T> operator /(SortedArrayTimeSeries<T> left, StepwiseTimeSeries<T> right)
        => TimeSeriesMath.Divide(left, right);

    /// <summary>Adds the scalar to each value.</summary>
    public static SortedArrayTimeSeries<T> operator +(SortedArrayTimeSeries<T> source, T scalar)
        => TimeSeriesMath.Add(source, scalar);

    /// <summary>Subtracts the scalar from each value.</summary>
    public static SortedArrayTimeSeries<T> operator -(SortedArrayTimeSeries<T> source, T scalar)
        => TimeSeriesMath.Subtract(source, scalar);

    /// <summary>Multiplies each value by the scalar.</summary>
    public static SortedArrayTimeSeries<T> operator *(SortedArrayTimeSeries<T> source, T scalar)
        => TimeSeriesMath.Multiply(source, scalar);

    /// <summary>Divides each value by the scalar.</summary>
    public static SortedArrayTimeSeries<T> operator /(SortedArrayTimeSeries<T> source, T scalar)
        => TimeSeriesMath.Divide(source, scalar);

    // Sparse arithmetic can reuse a scratch series once its previous result is consumed.
    internal void PrepareOutput(SortedArrayTimeSeries<T> left, SortedArrayTimeSeries<T>? right,
        int capacity, out Span<long> keys, out Span<T> values)
    {
        if (this == left || this == right || Period != left.Period)
            throw new ArgumentException("Expected a distinct destination with the same period.");
        _count = 0;
        if (_keys.Length < capacity)
        {
            _keys = new long[capacity];
            _values = new T[capacity];
        }
        keys = _keys.AsSpan(0, capacity);
        values = _values.AsSpan(0, capacity);
    }

    internal void SetCount(int count, bool trim = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, _keys.Length);
        _count = count;
        // Keep at most a doubling step of spare capacity on published results.
        if (trim && count < _keys.Length - count)
        {
            Array.Resize(ref _keys, count);
            Array.Resize(ref _values, count);
        }
    }

    private void ValidateTimestamp(DateTimeOffset timestamp)
    {
        PeriodGeometry.ValidateAligned(timestamp, Period, nameof(timestamp));
    }

    private void InsertAt(int index, long ticks, T value)
    {
        if (_count == _keys.Length)
            Grow();

        if (index < _count)
        {
            Array.Copy(_keys, index, _keys, index + 1, _count - index);
            Array.Copy(_values, index, _values, index + 1, _count - index);
        }

        _keys[index] = ticks;
        _values[index] = value;
        _count++;
    }

    private void Grow()
    {
        var newCapacity = _keys.Length == 0 ? DefaultCapacity : _keys.Length * 2;
        Array.Resize(ref _keys, newCapacity);
        Array.Resize(ref _values, newCapacity);
    }
}
