using System.Runtime.CompilerServices;
using System.Numerics;

namespace Chrono.TimeSeries;

internal sealed class SortedArrayStorage<T>
    where T : struct, INumber<T>
{
    private long[] _keys;
    private T[] _values;
    private int _count;

    private const int DefaultCapacity = 16;

    public SortedArrayStorage(int capacity = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        _keys = new long[capacity];
        _values = new T[capacity];
    }

    public int Count => _count;

    internal SortedArrayStorage<T> Copy() => new()
    {
        _keys = _keys[.._count],
        _values = _values[.._count],
        _count = _count
    };

    public TimeSeriesStatistics GetStatistics() =>
        new(0, 0, 0, 0, 0, 0, _keys.LongLength * (sizeof(long) + Unsafe.SizeOf<T>()));

    public void Optimize()
    {
        Array.Resize(ref _keys, _count);
        Array.Resize(ref _values, _count);
    }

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

    public bool TryGetValue(DateTimeOffset timestamp, out T value)
    {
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

    public bool Remove(DateTimeOffset timestamp)
    {
        var index = Array.BinarySearch(_keys, 0, _count, timestamp.UtcTicks);
        if (index < 0)
            return false;
        RemoveRange(index, index + 1);
        return true;
    }

    public void RemoveSegment(DateTimeOffset start, DateTimeOffset end) =>
        RemoveRange(LowerBound(start.UtcTicks), LowerBound(end.UtcTicks));

    private int LowerBound(long ticks)
    {
        var index = Array.BinarySearch(_keys, 0, _count, ticks);
        return index < 0 ? ~index : index;
    }

    private void RemoveRange(int start, int end)
    {
        if (start == end)
            return;
        Array.Copy(_keys, end, _keys, start, _count - end);
        Array.Copy(_values, end, _values, start, _count - end);
        _count -= end - start;
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            Array.Clear(_values, _count, end - start);
    }

    public void Clear()
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            Array.Clear(_values, 0, _count);
        _count = 0;
    }

    public IEnumerable<TimeSeriesPoint<T>> GetPoints()
    {
        for (var i = 0; i < _count; i++)
            yield return new TimeSeriesPoint<T>(new DateTimeOffset(_keys[i], TimeSpan.Zero), _values[i]);
    }

    // Sparse arithmetic can reuse a scratch series once its previous result is consumed.
    internal void PrepareOutput(SortedArrayStorage<T> left, SortedArrayStorage<T>? right,
        int capacity, out Span<long> keys, out Span<T> values)
    {
        if (this == left || this == right)
            throw new ArgumentException("Expected a distinct destination.");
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
