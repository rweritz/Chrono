using System.Numerics;
using System.Runtime.CompilerServices;

namespace Chrono.TimeSeries;

/// <summary>
/// Owns the storage lifecycle for a contiguous window of period slots.
/// </summary>
internal sealed class SlotWindow<T>
    where T : struct, INumber<T>
{
    private long _startSlot;
    private int _length;
    private int _count;
    private T[] _values;
    private ulong[] _presentBits;

    public SlotWindow(int capacity = 0)
    {
        _values = capacity == 0 ? Array.Empty<T>() : GC.AllocateUninitializedArray<T>(capacity);
        _presentBits = capacity == 0 ? Array.Empty<ulong>() : new ulong[(capacity + 63) >> 6];
    }

    public int Count => _count;

    internal long StartSlot => _startSlot;
    internal ReadOnlySpan<T> Values => _values;

    public bool IsDense => _count == _length;

    public SlotWindow<T> Copy()
    {
        if (_count == 0)
            return new();
        var copy = CreateInitialized(_startSlot, _length);
        Array.Copy(_values, copy._values, _length);
        Array.Copy(_presentBits, copy._presentBits, copy._presentBits.Length);
        copy._count = _count;
        return copy;
    }

    public TimeSeriesStatistics GetStatistics() =>
        new(_presentBits.Length, 0, 0, 0, 0, _presentBits.Length,
            _values.LongLength * Unsafe.SizeOf<T>() + _presentBits.LongLength * sizeof(ulong));

    // Mixed-layout arithmetic consumes the current block before requesting the
    // next one. Reuse a single aligned scratch buffer even for a long series.
    public IEnumerable<(long Number, AdaptiveBlock<T> Block)> GetBlocks()
    {
        if (_count == 0)
            yield break;

        var buffer = new T[64];
        var end = _startSlot + _length;
        for (long number = _startSlot >> 6; (number << 6) < end; number++)
        {
            var slot = number << 6;
            var mask = ReadMask(slot);
            if (mask == 0)
                continue;

            var source = Math.Max(slot, _startSlot);
            var length = (int)(Math.Min(slot + 64, end) - source);
            Array.Copy(_values, (int)(source - _startSlot), buffer, (int)(source - slot), length);
            yield return (number, AdaptiveBlock<T>.FromDense(mask, buffer));
        }
    }

    public void Set(long slot, T value)
    {
        var index = EnsureSlot(slot);
        _values[index] = value;

        if (!IsPresent(index))
        {
            MarkPresent(index);
            _count++;
        }
    }

    public void SetSegment(long start, long endExclusive, T value)
    {
        EnsureSlot(start);
        EnsureSlot(endExclusive - 1);
        var index = (int)(start - _startSlot);
        Array.Fill(_values, value, index, (int)(endExclusive - start));
        SetPresence(index, (int)(endExclusive - _startSlot), true);
    }

    public void RemoveSegment(long start, long endExclusive)
    {
        long left = Math.Max(start, _startSlot);
        long right = Math.Min(endExclusive, _startSlot + _length);
        if (left >= right)
            return;
        var index = (int)(left - _startSlot);
        Array.Clear(_values, index, (int)(right - left));
        SetPresence(index, (int)(right - _startSlot), false);
    }

    private void SetPresence(int index, int end, bool present)
    {
        for (int word = index >> 6; word <= (end - 1) >> 6; word++)
        {
            int offset = word << 6;
            ulong mask = (ulong.MaxValue << Math.Max(0, index - offset)) &
                         (ulong.MaxValue >> Math.Max(0, offset + 64 - end));
            ulong before = _presentBits[word];
            ulong after = present ? before | mask : before & ~mask;
            _presentBits[word] = after;
            _count += BitOperations.PopCount(after) - BitOperations.PopCount(before);
        }
    }

    public bool Remove(long slot)
    {
        var index64 = slot - _startSlot;
        if ((ulong)index64 >= (ulong)_length)
            return false;

        var index = (int)index64;
        if (!IsPresent(index))
            return false;

        _values[index] = T.Zero;
        ClearPresent(index);
        _count--;
        return true;
    }

    public void Clear()
    {
        Array.Clear(_values, 0, _length);
        Array.Clear(_presentBits, 0, _presentBits.Length);
        _count = 0;
        _length = 0;
    }

    public bool TryGetValue(long slot, out T value)
    {
        var index64 = slot - _startSlot;
        if ((ulong)index64 >= (ulong)_length)
        {
            value = T.Zero;
            return false;
        }

        var index = (int)index64;
        if (!IsPresent(index))
        {
            value = T.Zero;
            return false;
        }

        value = _values[index];
        return true;
    }

    public IEnumerable<(long Slot, T Value)> GetPoints()
    {
        for (var word = 0; word < ((_length + 63) >> 6); word++)
        {
            var bits = _presentBits[word];
            while (bits != 0)
            {
                var index = (word << 6) + BitOperations.TrailingZeroCount(bits);
                yield return (_startSlot + index, _values[index]);
                bits &= bits - 1;
            }
        }
    }

    public long FirstPresentSlot()
    {
        for (var i = 0; i < _length; i++)
            if (IsPresent(i))
                return _startSlot + i;

        throw new InvalidOperationException("Series is empty.");
    }

    public long LastPresentSlot()
    {
        for (var i = _length - 1; i >= 0; i--)
            if (IsPresent(i))
                return _startSlot + i;

        throw new InvalidOperationException("Series is empty.");
    }

    public SlotWindow<TOut> Aggregate<TOut, TAggregator>(int factor, long targetOrigin, TAggregator aggregator)
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<T, TOut>
    {
        if (factor <= 0)
            throw new ArgumentOutOfRangeException(nameof(factor));

        if (_length == 0)
            return new SlotWindow<TOut>();

        var relativeStart = _startSlot - targetOrigin;
        var firstBucket = Math.DivRem(relativeStart, factor, out var firstRemainder);
        if (firstRemainder < 0)
            firstBucket--;

        var lastSourceSlot = relativeStart + _length - 1;
        var lastBucket = Math.DivRem(lastSourceSlot, factor, out var lastRemainder);
        if (lastRemainder < 0)
            lastBucket--;

        var bucketCount = checked((int)(lastBucket - firstBucket + 1));
        var result = new SlotWindow<TOut>(bucketCount);

        for (var bucket = firstBucket; bucket <= lastBucket; bucket++)
        {
            aggregator.Reset();
            var count = 0;
            var bucketStart = bucket * factor;
            var bucketEndExclusive = bucketStart + factor;
            var localStart = (int)Math.Max(0, bucketStart - relativeStart);
            var localEnd = (int)Math.Min(_length, bucketEndExclusive - relativeStart);

            for (var i = localStart; i < localEnd; i++)
            {
                if (!IsPresent(i))
                    continue;

                aggregator.Add(_values[i]);
                count++;
            }

            if (count > 0)
                result.Set(bucket, aggregator.Complete(count));
        }

        return result;
    }

    public SlotWindow<T> Combine<TOp>(SlotWindow<T> other, MissingValuePolicy policy, TOp op)
        where TOp : struct, INumericOperator<T>
    {
        if (_count == 0 || other._count == 0)
        {
            if (policy == MissingValuePolicy.Throw && _count != other._count)
                throw new InvalidOperationException("Missing value in empty series.");
            if (policy != MissingValuePolicy.UnionWithZero || _count == other._count)
                return new SlotWindow<T>();
        }

        var intersection = policy == MissingValuePolicy.Intersection;
        var start = intersection ? Math.Max(_startSlot, other._startSlot) : Math.Min(_startSlot, other._startSlot);
        var end = intersection
            ? Math.Min(_startSlot + _length, other._startSlot + other._length)
            : Math.Max(_startSlot + _length, other._startSlot + other._length);

        // An empty window has no meaningful origin. Do not extend a union back to the epoch.
        if (_count == 0 || other._count == 0)
        {
            var populated = _count == 0 ? other : this;
            start = populated._startSlot;
            end = start + populated._length;
        }

        if (end <= start)
            return new SlotWindow<T>();

        var result = CreateInitialized(start, checked((int)(end - start)));
        if (IsDense && other.IsDense && (intersection || (_startSlot == other._startSlot && _length == other._length)))
        {
            var left = _values.AsSpan((int)(start - _startSlot), result._length);
            var right = other._values.AsSpan((int)(start - other._startSlot), result._length);
            NumericSpanOperations<T>.Combine(left, right, result._values, op);
            result.MarkAllPresent();
            return result;
        }

        for (var word = 0; word < result._presentBits.Length; word++)
        {
            var slot = start + (word << 6);
            var leftMask = ReadMask(slot);
            var rightMask = other.ReadMask(slot);
            var bits = intersection ? leftMask & rightMask : leftMask | rightMask;
            result._presentBits[word] = bits;
            result._count += BitOperations.PopCount(bits);

            while (bits != 0)
            {
                var offset = BitOperations.TrailingZeroCount(bits);
                var bit = 1UL << offset;
                if (policy == MissingValuePolicy.Throw && ((leftMask ^ rightMask) & bit) != 0)
                    throw new InvalidOperationException($"Missing value at slot {slot + offset}.");

                var left = (leftMask & bit) != 0 ? _values[(int)(slot + offset - _startSlot)] : T.Zero;
                var right = (rightMask & bit) != 0 ? other._values[(int)(slot + offset - other._startSlot)] : T.Zero;
                result._values[(word << 6) + offset] = op.Apply(left, right);
                bits &= bits - 1;
            }
        }

        return result;
    }

    // Align up to two source words with the result window. Padding bits are always clear.
    private ulong ReadMask(long slot)
    {
        var index = slot - _startSlot;
        if (index <= -64 || index >= _length || _length == 0)
            return 0;
        if (index < 0)
            return _presentBits[0] << (int)-index;

        var word = (int)index >> 6;
        var shift = (int)index & 63;
        var mask = _presentBits[word] >> shift;
        if (shift != 0 && word + 1 < _presentBits.Length)
            mask |= _presentBits[word + 1] << (64 - shift);
        return mask;
    }

    public SlotWindow<T> Transform<TOp>(T operand, TOp op)
        where TOp : struct, INumericOperator<T>
    {
        if (_count == 0)
            return new SlotWindow<T>();

        var result = CreateInitialized(_startSlot, _length);
        if (IsDense)
        {
            NumericSpanOperations<T>.Transform(_values.AsSpan(0, _length), operand, result._values, op);
            result.MarkAllPresent();
            return result;
        }

        for (var word = 0; word < result._presentBits.Length; word++)
        {
            var bits = _presentBits[word];
            result._presentBits[word] = bits;
            while (bits != 0)
            {
                var index = (word << 6) + BitOperations.TrailingZeroCount(bits);
                result._values[index] = op.Apply(_values[index], operand);
                bits &= bits - 1;
            }
        }
        result._count = _count;
        return result;
    }

    private static SlotWindow<T> CreateInitialized(long startSlot, int length)
    {
        var result = new SlotWindow<T>(length)
        {
            _startSlot = startSlot,
            _length = length
        };

        return result;
    }

    private void MarkAllPresent()
    {
        Array.Fill(_presentBits, ulong.MaxValue);
        if ((_length & 63) != 0)
            _presentBits[^1] = (1UL << (_length & 63)) - 1;

        _count = _length;
    }

    private int EnsureSlot(long slot)
    {
        if (_length == 0)
        {
            EnsureCapacity(1);
            _startSlot = slot;
            _length = 1;
            return 0;
        }

        if (slot < _startSlot)
            GrowLeft(checked((int)(_startSlot - slot)));
        else if (slot >= _startSlot + _length)
            GrowRight(checked((int)(slot - (_startSlot + _length) + 1)));

        return checked((int)(slot - _startSlot));
    }

    private void EnsureCapacity(int min)
    {
        if (_values.Length >= min)
            return;

        var newCapacity = Math.Max(min, Math.Max(4, _values.Length * 2));
        Array.Resize(ref _values, newCapacity);
        Array.Resize(ref _presentBits, (newCapacity + 63) >> 6);
    }

    private void GrowRight(int extra)
    {
        var newLength = checked(_length + extra);
        EnsureCapacity(newLength);
        _length = newLength;
    }

    private void GrowLeft(int extra)
    {
        var newLength = checked(_length + extra);
        EnsureCapacity(newLength);

        Array.Copy(_values, 0, _values, extra, _length);

        var oldBits = _presentBits;
        _presentBits = new ulong[(_values.Length + 63) >> 6];
        for (var i = 0; i < _length; i++)
        {
            if (((oldBits[i >> 6] >> (i & 63)) & 1UL) != 0)
                _presentBits[(i + extra) >> 6] |= 1UL << ((i + extra) & 63);
        }

        _startSlot -= extra;
        _length = newLength;
    }

    private bool IsPresent(int index) =>
        ((_presentBits[index >> 6] >> (index & 63)) & 1UL) != 0;

    private void MarkPresent(int index) =>
        _presentBits[index >> 6] |= 1UL << (index & 63);

    private void ClearPresent(int index) =>
        _presentBits[index >> 6] &= ~(1UL << (index & 63));
}
